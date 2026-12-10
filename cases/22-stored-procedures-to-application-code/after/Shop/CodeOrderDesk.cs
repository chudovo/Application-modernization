using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace Shop;

/// <summary>
/// The finished version. The rules are in Pricing. What is left here is the conversation with the database:
/// which rows are read under which lock, and which statements have to stay single statements because the
/// database is the only place where "check and change" is one step.
/// </summary>
public sealed class CodeOrderDesk(string connectionString) : IOrderDesk
{
    private long _roundTrips;
    public long RoundTrips => Interlocked.Read(ref _roundTrips);

    public async Task<PlaceResult> PlaceAsync(int customerId, string? reference, IReadOnlyList<LineRequest> lines)
    {
        if (lines.Count == 0) return new PlaceResult(Codes.NoLines, 0);
        var requested = JsonSerializer.Serialize(lines.Select((l, i) => new { LineNumber = i + 1, l.Sku, l.Quantity }));

        await using var connection = await OpenAsync();
        await using var transaction = await BeginAsync(connection);

        // Round trip 1: everything the rules need. The customer row is locked the way the procedure locked it,
        // so two orders of one customer still pass the credit check one after the other, and an order placed
        // through the old procedure during the transition waits in the same queue.
        CustomerTerms? customer = null;
        decimal? open = null;
        var products = new Dictionary<int, ProductTerms>();
        await using (var read = Command(connection, transaction, """
            SELECT Country, Status, CreditLimit, DiscountPercent
            FROM dbo.Customers WITH (UPDLOCK, HOLDLOCK) WHERE Id = @customer;

            SELECT SUM(Total) FROM dbo.Orders WHERE CustomerId = @customer AND Status = 'open';

            SELECT l.LineNumber, p.Id, p.Sku, p.UnitPrice, p.TaxPercent
            FROM OPENJSON(@lines) WITH (LineNumber int, Sku varchar(20)) l
            JOIN dbo.Products p ON p.Sku = l.Sku;
            """, ("@customer", customerId), ("@lines", requested)))
        await using (var reader = await read.ExecuteReaderAsync())
        {
            if (await reader.ReadAsync())
                customer = new CustomerTerms(reader.GetString(0), reader.GetString(1), reader.GetDecimal(2), reader.IsDBNull(3) ? null : reader.GetDecimal(3));
            await reader.NextResultAsync();
            if (await reader.ReadAsync() && !reader.IsDBNull(0)) open = reader.GetDecimal(0);
            await reader.NextResultAsync();
            while (await reader.ReadAsync())
                products[reader.GetInt32(0)] = new ProductTerms(reader.GetInt32(1), reader.GetString(2), reader.GetDecimal(3), reader.GetDecimal(4));
        }

        if (customer == null) return await RefuseAsync(transaction, Codes.NotFound);
        if (customer.Status == "blocked") return await RefuseAsync(transaction, Codes.CustomerBlocked);
        if (products.Count != lines.Count) return await RefuseAsync(transaction, Codes.UnknownProduct);

        var order = Pricing.Price(customer, lines.Select((l, i) => (l.Quantity, products[i + 1])).ToList());
        if (Pricing.ExceedsCreditLimit(open, order.Total, customer.CreditLimit)) return await RefuseAsync(transaction, Codes.CreditLimit);

        // Round trip 2: the writes. The stock is checked and reduced by one UPDATE, as in the procedure: reading
        // the stock, comparing in C# and writing the new value back would sell the same piece twice under load.
        // The order number comes from the same counter row, and the time from the clock of the database server,
        // because every existing row has that clock and the application servers have other ones.
        await using var write = Command(connection, transaction, """
            UPDATE p SET Stock = p.Stock - l.Quantity
            FROM dbo.Products p
            JOIN OPENJSON(@priced) WITH (ProductId int, Quantity int) l ON l.ProductId = p.Id
            WHERE p.Stock >= l.Quantity;
            IF @@ROWCOUNT <> @lineCount BEGIN SELECT 0 AS OrderId; RETURN; END

            DECLARE @now datetime = GETDATE(), @number int;
            UPDATE dbo.OrderNumbers SET @number = LastNumber = LastNumber + 1 WHERE Year = YEAR(@now);
            IF @@ROWCOUNT = 0
            BEGIN
                INSERT INTO dbo.OrderNumbers (Year, LastNumber) VALUES (YEAR(@now), 1);
                SET @number = 1;
            END

            INSERT INTO dbo.Orders (Number, CustomerId, Reference, Status, Net, Tax, Total, CreatedAt)
            VALUES (CONCAT('SO-', YEAR(@now), '-', FORMAT(@number, '000000')), @customer, @reference, 'open', @net, @tax, @total, @now);
            DECLARE @order int = SCOPE_IDENTITY();

            INSERT INTO dbo.OrderLines (OrderId, LineNumber, ProductId, Quantity, UnitPrice, DiscountPercent, Net, Tax)
            SELECT @order, LineNumber, ProductId, Quantity, UnitPrice, DiscountPercent, Net, Tax
            FROM OPENJSON(@priced) WITH (LineNumber int, ProductId int, Quantity int, UnitPrice decimal(12, 2),
                                         DiscountPercent decimal(5, 2), Net decimal(12, 2), Tax decimal(12, 2));
            SELECT @order AS OrderId;
            """,
            ("@priced", JsonSerializer.Serialize(order.Lines)), ("@lineCount", lines.Count), ("@customer", customerId),
            ("@reference", Pricing.Reference(reference)), ("@net", order.Net), ("@tax", order.Tax), ("@total", order.Total));
        var orderId = (int)(await write.ExecuteScalarAsync())!;
        if (orderId == 0) return await RefuseAsync(transaction, Codes.NotEnoughStock);

        Interlocked.Increment(ref _roundTrips);
        await transaction.CommitAsync();
        return new PlaceResult(Codes.Ok, orderId);
    }

    public async Task<Order?> GetAsync(int orderId)
    {
        await using var connection = await OpenAsync();
        await using var command = Command(connection, null, """
            SELECT Id, Number, CustomerId, Reference, Status, Net, Tax, Total, CreatedAt FROM dbo.Orders WHERE Id = @order;
            SELECT l.LineNumber, p.Sku, l.Quantity, l.UnitPrice, l.DiscountPercent, l.Net, l.Tax
            FROM dbo.OrderLines l JOIN dbo.Products p ON p.Id = l.ProductId
            WHERE l.OrderId = @order ORDER BY l.LineNumber;
            """, ("@order", orderId));
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        var head = (Id: reader.GetInt32(0), Number: reader.GetString(1), CustomerId: reader.GetInt32(2),
                    Reference: reader.IsDBNull(3) ? null : reader.GetString(3), Status: reader.GetString(4),
                    Net: reader.GetDecimal(5), Tax: reader.GetDecimal(6), Total: reader.GetDecimal(7), CreatedAt: reader.GetDateTime(8));
        await reader.NextResultAsync();
        var lines = new List<OrderLine>();
        while (await reader.ReadAsync())
            lines.Add(new OrderLine(reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2), reader.GetDecimal(3),
                                    reader.GetDecimal(4), reader.GetDecimal(5), reader.GetDecimal(6)));
        return new Order(head.Id, head.Number, head.CustomerId, head.Reference, head.Status, head.Net, head.Tax, head.Total, head.CreatedAt, lines);
    }

    public async Task<int> CancelAsync(int orderId)
    {
        await using var connection = await OpenAsync();
        await using var transaction = await BeginAsync(connection);

        // "Is it open?" and "now it is cancelled" are one statement. Two cancellations of the same order at the
        // same moment then return the stock once.
        await using var command = Command(connection, transaction, """
            UPDATE dbo.Orders SET Status = 'cancelled' WHERE Id = @order AND Status = 'open';
            IF @@ROWCOUNT = 0
            BEGIN
                SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Orders WHERE Id = @order) THEN 2 ELSE 1 END;
                RETURN;
            END
            UPDATE p SET Stock = p.Stock + l.Quantity
            FROM dbo.Products p JOIN dbo.OrderLines l ON l.ProductId = p.Id
            WHERE l.OrderId = @order;
            SELECT 0;
            """, ("@order", orderId));
        var code = (int)(await command.ExecuteScalarAsync())!;

        Interlocked.Increment(ref _roundTrips);
        if (code == Codes.Ok) await transaction.CommitAsync(); else await transaction.RollbackAsync();
        return code;
    }

    /// <summary>
    /// Was usp_CancelStaleOrders, started by a SQL Server Agent job. Now a method that a scheduler of the
    /// application calls. "Older than" is still decided by the clock of the database.
    /// </summary>
    public async Task<int> CancelStaleAsync(int days)
    {
        var stale = new List<int>();
        await using (var connection = await OpenAsync())
        await using (var command = Command(connection, null,
            "SELECT Id FROM dbo.Orders WHERE Status = 'open' AND CreatedAt < DATEADD(day, -@days, GETDATE());", ("@days", days)))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync()) stale.Add(reader.GetInt32(0));

        var cancelled = 0;
        foreach (var id in stale)
            if (await CancelAsync(id) == Codes.Ok) cancelled++;
        return cancelled;
    }

    /// <summary>
    /// The report stays a query. Moving logic out of a procedure does not mean moving rows into the application:
    /// the database groups a year of orders faster than any loop over them. The query is the body of
    /// usp_SalesByDay, AVG over an int column included, which cuts 2.5 pieces to 2 as it always did.
    /// </summary>
    public async Task<IReadOnlyList<SalesDay>> SalesByDayAsync(DateOnly from, DateOnly to)
    {
        await using var connection = await OpenAsync();
        await using var command = Command(connection, null, """
            SELECT CAST(o.CreatedAt AS date) AS Day, COUNT(*) AS Orders, SUM(o.Total) AS Total, AVG(q.Pieces) AS AveragePieces
            FROM dbo.Orders o
            JOIN (SELECT OrderId, SUM(Quantity) AS Pieces FROM dbo.OrderLines GROUP BY OrderId) q ON q.OrderId = o.Id
            WHERE o.Status <> 'cancelled' AND o.CreatedAt >= @from AND o.CreatedAt < DATEADD(day, 1, @to)
            GROUP BY CAST(o.CreatedAt AS date)
            ORDER BY Day;
            """, ("@from", from.ToDateTime(TimeOnly.MinValue)), ("@to", to.ToDateTime(TimeOnly.MinValue)));
        await using var reader = await command.ExecuteReaderAsync();
        var days = new List<SalesDay>();
        while (await reader.ReadAsync())
            days.Add(new SalesDay(DateOnly.FromDateTime(reader.GetDateTime(0)), reader.GetInt32(1), reader.GetDecimal(2), reader.GetInt32(3)));
        return days;
    }

    private async Task<PlaceResult> RefuseAsync(SqlTransaction transaction, int code)
    {
        Interlocked.Increment(ref _roundTrips);
        await transaction.RollbackAsync();
        return new PlaceResult(code, 0);
    }

    private async Task<SqlConnection> OpenAsync()
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private async Task<SqlTransaction> BeginAsync(SqlConnection connection)
    {
        Interlocked.Increment(ref _roundTrips);
        return (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
    }

    private SqlCommand Command(SqlConnection connection, SqlTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        Interlocked.Increment(ref _roundTrips);
        var command = new SqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            // Strings get a fixed size, so that the plan cache holds one plan per statement and not one per length.
            if (value is string text) command.Parameters.Add(name, SqlDbType.NVarChar, text.Length > 4000 ? -1 : 4000).Value = text;
            else command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        return command;
    }
}
