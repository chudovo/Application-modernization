using Microsoft.Data.SqlClient;
using Shop.Before;
using Xunit;
using Xunit.Abstractions;

namespace Shop.Tests;

/// <summary>
/// The way from the first state to the last: rights, the time in which procedure and code run side by side,
/// finding the callers nobody knew about, and dropping the procedures.
/// </summary>
public sealed class Transition(ITestOutputHelper output)
{
    private static readonly LineRequest[] NoLines = [];
    private static LineRequest[] One(string sku) => [new LineRequest(sku, 1)];

    [Fact(DisplayName = "T1 The login of the application cannot run the new code until the rights on tables are granted")]
    public async Task New_code_needs_table_rights()
    {
        var db = await TestDatabase.CreateAsync("Shop_transition_1", "schema.sql", "procedures.sql");
        var customer = await db.NewCustomerAsync();
        var product = await db.NewProductAsync(10m);

        var denied = await Assert.ThrowsAsync<SqlException>(() => db.Desk(Version.Code).PlaceAsync(customer, null, One(product)));
        Assert.Equal(229, denied.Number);                       // The SELECT permission was denied on the object 'Customers'
        output.WriteLine($"RESULT before the grants: error {denied.Number}, {denied.Message}");

        await db.RunScriptAsync("migration/01-grant-table-rights.sql");
        Assert.Equal(Codes.Ok, (await db.Desk(Version.Code).PlaceAsync(customer, null, One(product))).Code);
        Assert.Equal(Codes.Ok, (await db.Desk(Version.Procedures).PlaceAsync(customer, null, One(product))).Code);
    }

    [Fact(DisplayName = "T2 After the grants the login still cannot delete an order or change a price")]
    public async Task Rights_stay_narrow()
    {
        var db = await TestDatabase.CreateAsync("Shop_transition_2", "schema.sql", "procedures.sql", "migration/01-grant-table-rights.sql");
        var product = await db.NewProductAsync(10m);

        async Task<int> AsApplicationAsync(string sql)
        {
            try { await TestDatabase.ScalarOnAsync<object>(db.App, sql); return 0; }
            catch (SqlException e) { return e.Number; }
        }

        Assert.Equal(229, await AsApplicationAsync("DELETE FROM dbo.Orders"));
        Assert.Equal(229, await AsApplicationAsync("DELETE FROM dbo.OrderLines"));
        Assert.Equal(230, await AsApplicationAsync("UPDATE dbo.Products SET UnitPrice = 0.01"));
        Assert.Equal(230, await AsApplicationAsync("UPDATE dbo.Orders SET Total = 0"));
        Assert.Equal(229, await AsApplicationAsync("UPDATE dbo.Customers SET CreditLimit = 1000000"));
        Assert.Equal(0, await AsApplicationAsync($"UPDATE dbo.Products SET Stock = Stock WHERE Sku = '{product}'"));
    }

    [Fact(DisplayName = "T3 Procedure and code side by side: forty orders at once for ten pieces, twenty through each, ten accepted")]
    public async Task Old_and_new_side_by_side()
    {
        var db = await TestDatabase.CreateAsync("Shop_transition_3", "schema.sql", "procedures.sql", "migration/01-grant-table-rights.sql");
        IOrderDesk old = db.Desk(Version.Procedures), @new = db.Desk(Version.Code);
        var product = await db.NewProductAsync(10m, stock: 10);
        var customers = new List<int>();
        for (var i = 0; i < 40; i++) customers.Add(await db.NewCustomerAsync());
        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(() => (i % 2 == 0 ? old : @new).GetAsync(1))));

        var results = await Task.WhenAll(customers.Select((c, i) => Task.Run(() => (i % 2 == 0 ? old : @new).PlaceAsync(c, null, One(product)))));

        Assert.Equal((10, 30, 0), (results.Count(r => r.Code == Codes.Ok), results.Count(r => r.Code == Codes.NotEnoughStock), await db.StockAsync(product)));
        Assert.Equal(10, await db.ScalarAsync<int>("SELECT COUNT(DISTINCT Number) FROM dbo.Orders"));
        var byOld = results.Where((r, i) => i % 2 == 0).Count(r => r.Code == Codes.Ok);
        output.WriteLine($"RESULT side by side, stock: 10 accepted of 40, {byOld} through the procedure and {10 - byOld} through the code");

        // The same for the credit limit: one customer, 400 open, limit 1000, twenty orders of 100.
        var customer = await db.NewCustomerAsync("FR", creditLimit: 1000m);
        var goods = await db.NewProductAsync(100m);
        Assert.Equal(Codes.Ok, (await old.PlaceAsync(customer, null, [new LineRequest(goods, 4)])).Code);
        var credit = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => (i % 2 == 0 ? old : @new).PlaceAsync(customer, null, One(goods)))));
        Assert.Equal((6, 14), (credit.Count(r => r.Code == Codes.Ok), credit.Count(r => r.Code == Codes.CreditLimit)));
        Assert.Equal(1000m, await db.ScalarAsync<decimal>("SELECT SUM(Total) FROM dbo.Orders WHERE CustomerId = @p0", customer));
    }

    [Fact(DisplayName = "T4 The first port next to the procedure: in ten rounds of forty orders for ten pieces, the guarantee of the procedure breaks too")]
    public async Task First_port_next_to_the_procedure()
    {
        var db = await TestDatabase.CreateAsync("Shop_transition_4", "schema.sql", "procedures.sql", "migration/01-grant-table-rights.sql");
        IOrderDesk old = db.Desk(Version.Procedures), port = db.Desk(Version.FirstPort);
        var customers = new List<int>();
        for (var i = 0; i < 40; i++) customers.Add(await db.NewCustomerAsync());
        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(() => (i % 2 == 0 ? old : port).GetAsync(1))));

        // A request may also end as the victim of a deadlock (error 1205): the port writes the same rows as the
        // procedure in another order. The code is null then.
        async Task<int?> TryAsync(IOrderDesk desk, int customer, string product)
        {
            try { return (await desk.PlaceAsync(customer, null, One(product))).Code; }
            catch (Exception e) when (Deadlock(e)) { return null; }
        }

        static bool Deadlock(Exception? e) => e is SqlException { Number: 1205 } || (e != null && Deadlock(e.InnerException));

        int oversold = 0, worst = 10, deadlocks = 0, deadlocksOld = 0, duplicates = 0;
        for (var round = 0; round < 10; round++)
        {
            var product = await db.NewProductAsync(10m, stock: 10);
            var results = await Task.WhenAll(customers.Select((c, i) => Task.Run(() => TryAsync(i % 2 == 0 ? old : port, c, product))));
            var accepted = results.Count(r => r == Codes.Ok);
            if (accepted > 10) oversold++;
            worst = Math.Max(worst, accepted);
            deadlocks += results.Count(r => r == null);
            deadlocksOld += results.Where((r, i) => i % 2 == 0 && r == null).Count();
        }
        duplicates = await db.ScalarAsync<int>("SELECT COUNT(*) - COUNT(DISTINCT Number) FROM dbo.Orders");

        output.WriteLine($"RESULT first port side by side: more than 10 orders accepted for 10 pieces in {oversold} of 10 rounds, {worst} in the worst round; " +
                         $"{duplicates} orders with a number that another order has; {deadlocks} of 400 requests ended as deadlock victims, {deadlocksOld} of them calls of the procedure");
        Assert.True(oversold > 0 || duplicates > 0 || deadlocks > 0, "With the first port in the mix pieces are sold twice, numbers repeat or requests deadlock.");
    }

    [Fact(DisplayName = "T5 The calls are counted: the old layer shows up in the statistics of the server, the new one does not")]
    public async Task Who_still_calls()
    {
        var db = await TestDatabase.CreateAsync("Shop_transition_5", "schema.sql", "procedures.sql", "other-callers.sql", "migration/01-grant-table-rights.sql");
        var customer = await db.NewCustomerAsync();
        var product = await db.NewProductAsync(10m);
        var script = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "database", "migration", "02-who-still-calls.sql"))).Replace("\nGO", "");
        var queries = script.Split("-- b)");

        async Task<int> CallsAsync(string procedure) =>
            (await db.RowsAsync(queries[0])).Where(r => (string)r[0]! == procedure).Select(r => (int)(long)r[1]!).SingleOrDefault();

        for (var i = 0; i < 3; i++) await db.Desk(Version.Procedures).PlaceAsync(customer, null, One(product));
        Assert.Equal(3, await CallsAsync("usp_PlaceOrder"));

        for (var i = 0; i < 5; i++) await db.Desk(Version.Code).PlaceAsync(customer, null, One(product));
        Assert.Equal(3, await CallsAsync("usp_PlaceOrder"));

        // The second query finds the caller inside the database that the application team did not know.
        var callers = (await db.RowsAsync("-- b)" + queries[1])).Select(r => $"{r[0]} -> {r[1]}").ToList();
        Assert.Equal(["usp_WarehouseReturn -> usp_CancelOrder"], callers);
        output.WriteLine($"RESULT callers found in the database: {string.Join(", ", callers)}");
    }

    [Fact(DisplayName = "T6 DROP PROCEDURE does not ask who calls it: the caller fails when it runs, with error 2812")]
    public async Task Drop_does_not_check_callers()
    {
        var db = await TestDatabase.CreateAsync("Shop_transition_6", "schema.sql", "procedures.sql", "other-callers.sql");
        await db.ExecuteAsync("DROP PROCEDURE dbo.usp_CancelStaleOrders; DROP PROCEDURE dbo.usp_CancelOrder;");

        var failed = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("EXEC dbo.usp_WarehouseReturn 1"));
        Assert.Equal(2812, failed.Number);
        output.WriteLine($"RESULT after a plain drop: error {failed.Number}, {failed.Message}");
    }

    [Fact(DisplayName = "T7 The drop script refuses while a caller is left, and afterwards the code runs on a database without procedures")]
    public async Task Drop_script_checks_first()
    {
        var db = await TestDatabase.CreateAsync("Shop_transition_7", "schema.sql", "procedures.sql", "other-callers.sql", "migration/01-grant-table-rights.sql");
        var customer = await db.NewCustomerAsync();
        var product = await db.NewProductAsync(10m, stock: 5);

        var refused = await Assert.ThrowsAsync<SqlException>(() => db.RunScriptAsync("migration/03-drop-procedures.sql"));
        Assert.Equal(50001, refused.Number);
        Assert.Equal(6, await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.procedures"));

        // The warehouse system gets its own release: it calls the application instead of the procedure.
        await db.ExecuteAsync("DROP PROCEDURE dbo.usp_WarehouseReturn");
        await db.RunScriptAsync("migration/03-drop-procedures.sql");
        Assert.Equal(0, await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.procedures"));
        Assert.Equal(0, await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.table_types"));

        var placed = await db.Desk(Version.Code).PlaceAsync(customer, null, One(product));
        Assert.Equal(Codes.Ok, placed.Code);
        Assert.Equal(Codes.Ok, await db.Desk(Version.Code).CancelAsync(placed.OrderId));
        Assert.Equal(5, await db.StockAsync(product));

        // An instance of the old release that was forgotten somewhere now gets an error, not a wrong result.
        var old = await Assert.ThrowsAsync<SqlException>(() => new ProcedureOrderDesk(db.App).PlaceAsync(customer, null, One(product)));
        Assert.Equal(2812, old.Number);
    }
}
