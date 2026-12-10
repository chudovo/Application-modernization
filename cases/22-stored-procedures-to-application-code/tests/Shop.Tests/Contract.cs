using System.Text.RegularExpressions;
using Xunit;

namespace Shop.Tests;

public sealed class Contract_Procedures() : Contract(Version.Procedures);

[Trait("Category", "FirstPort")]
public sealed class Contract_FirstPort() : Contract(Version.FirstPort);

public sealed class Contract_Code() : Contract(Version.Code);

/// <summary>
/// What ordering does, seen from the application. The scenarios were written against the stored procedures
/// first and do not know where the logic lives. Several of them describe behaviour that nobody decided on:
/// it follows from how T-SQL rounds, compares and treats NULL.
/// </summary>
public abstract class Contract(Version version) : IAsyncLifetime
{
    private TestDatabase _db = null!;
    private IOrderDesk _desk = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.ForAsync(version);
        _desk = _db.Desk(version);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static LineRequest[] Lines(params (string Sku, int Quantity)[] lines) => lines.Select(l => new LineRequest(l.Sku, l.Quantity)).ToArray();

    private async Task<Order> PlacedAsync(int customer, params (string Sku, int Quantity)[] lines)
    {
        var result = await _desk.PlaceAsync(customer, null, Lines(lines));
        Assert.Equal(Codes.Ok, result.Code);
        return (await _desk.GetAsync(result.OrderId))!;
    }

    // ---- prices ----

    [Fact(DisplayName = "01 An order is priced line by line: net, tax, total")]
    public async Task Order_is_priced()
    {
        var customer = await _db.NewCustomerAsync();
        var a = await _db.NewProductAsync(19.99m, 19m, stock: 10);
        var b = await _db.NewProductAsync(4.50m, 7m, stock: 10);

        var placed = await _desk.PlaceAsync(customer, "PO 4711", Lines((a, 3), (b, 2)));
        Assert.Equal(Codes.Ok, placed.Code);
        var order = (await _desk.GetAsync(placed.OrderId))!;

        Assert.Equal((customer, "PO 4711", "open"), (order.CustomerId, order.Reference, order.Status));
        Assert.Equal([new OrderLine(1, a, 3, 19.99m, 0m, 59.97m, 11.39m), new OrderLine(2, b, 2, 4.50m, 0m, 9.00m, 0.63m)], order.Lines);
        Assert.Equal((68.97m, 12.02m, 80.99m), (order.Net, order.Tax, order.Total));
        Assert.Equal((7, 8), (await _db.StockAsync(a), await _db.StockAsync(b)));
    }

    [Fact(DisplayName = "02 Order numbers are SO-year-six digits and continue the counter")]
    public async Task Order_numbers_continue()
    {
        var customer = await _db.NewCustomerAsync();
        var product = await _db.NewProductAsync(10m);
        var first = await PlacedAsync(customer, (product, 1));
        var second = await PlacedAsync(customer, (product, 1));

        var year = await _db.ScalarAsync<int>("SELECT YEAR(GETDATE())");
        Assert.Matches($@"^SO-{year}-\d{{6}}$", first.Number);
        Assert.Equal(int.Parse(first.Number[^6..]) + 1, int.Parse(second.Number[^6..]));
    }

    [Fact(DisplayName = "03 Volume discount from 10 and from 50 pieces; the customer's own discount wins if it is larger")]
    public async Task Discounts()
    {
        var product = await _db.NewProductAsync(10m);
        var plain = await _db.NewCustomerAsync();
        var regular = await _db.NewCustomerAsync(discount: 7.5m);

        var order = await PlacedAsync(plain, (product, 9));
        Assert.Equal((0m, 90.00m), (order.Lines[0].DiscountPercent, order.Lines[0].Net));
        order = await PlacedAsync(plain, (product, 10));
        Assert.Equal((5m, 95.00m), (order.Lines[0].DiscountPercent, order.Lines[0].Net));
        order = await PlacedAsync(plain, (product, 50));
        Assert.Equal((10m, 450.00m), (order.Lines[0].DiscountPercent, order.Lines[0].Net));

        order = await PlacedAsync(regular, (product, 1));
        Assert.Equal((7.5m, 9.25m), (order.Lines[0].DiscountPercent, order.Lines[0].Net));
        order = await PlacedAsync(regular, (product, 10));
        Assert.Equal((7.5m, 92.50m), (order.Lines[0].DiscountPercent, order.Lines[0].Net));
        order = await PlacedAsync(regular, (product, 50));
        Assert.Equal((10m, 450.00m), (order.Lines[0].DiscountPercent, order.Lines[0].Net));
    }

    [Fact(DisplayName = "04 Half a cent is rounded up: tax on 1.50 is 0.29, and 10 pieces at 0.43 less 5 % are 4.09")]
    public async Task Half_cents_round_away_from_zero()
    {
        var customer = await _db.NewCustomerAsync();
        var tea = await _db.NewProductAsync(1.50m, 19m);
        var screw = await _db.NewProductAsync(0.43m, 0m);

        var order = await PlacedAsync(customer, (tea, 1), (screw, 10));
        Assert.Equal((1.50m, 0.29m), (order.Lines[0].Net, order.Lines[0].Tax));     // 1.50 * 19 % = 0.285
        Assert.Equal(4.09m, order.Lines[1].Net);                                     // 4.30 * 95 % = 4.085
        Assert.Equal((5.59m, 0.29m, 5.88m), (order.Net, order.Tax, order.Total));
    }

    [Fact(DisplayName = "05 A customer stored with country 'de' pays tax like one stored with 'DE'")]
    public async Task Country_is_compared_without_case()
    {
        var product = await _db.NewProductAsync(100m, 19m);
        var upper = await PlacedAsync(await _db.NewCustomerAsync("DE"), (product, 1));
        var lower = await PlacedAsync(await _db.NewCustomerAsync("de"), (product, 1));

        Assert.Equal(19.00m, upper.Tax);
        Assert.Equal(19.00m, lower.Tax);
    }

    [Fact(DisplayName = "06 Export is tax free")]
    public async Task Export_is_tax_free()
    {
        var product = await _db.NewProductAsync(100m, 19m);
        var order = await PlacedAsync(await _db.NewCustomerAsync("FR"), (product, 2));
        Assert.Equal((200.00m, 0m, 200.00m), (order.Net, order.Tax, order.Total));
    }

    // ---- refusals ----

    [Fact(DisplayName = "07 Unknown customer is code 1, blocked customer is code 2, and nothing is written")]
    public async Task Unknown_and_blocked_customers()
    {
        var product = await _db.NewProductAsync(10m, stock: 5);
        var blocked = await _db.NewCustomerAsync(status: "blocked");

        Assert.Equal(new PlaceResult(Codes.NotFound, 0), await _desk.PlaceAsync(999_999, null, Lines((product, 1))));
        Assert.Equal(new PlaceResult(Codes.CustomerBlocked, 0), await _desk.PlaceAsync(blocked, null, Lines((product, 1))));
        Assert.Equal((5, 0), (await _db.StockAsync(product), await _db.OrderCountAsync(blocked)));
    }

    [Fact(DisplayName = "08 Unknown product in the second line is code 3, and the first line is not booked")]
    public async Task Unknown_product()
    {
        var customer = await _db.NewCustomerAsync();
        var product = await _db.NewProductAsync(10m, stock: 5);

        Assert.Equal(new PlaceResult(Codes.UnknownProduct, 0), await _desk.PlaceAsync(customer, null, Lines((product, 1), ("NO-SUCH-SKU", 1))));
        Assert.Equal((5, 0), (await _db.StockAsync(product), await _db.OrderCountAsync(customer)));
    }

    [Fact(DisplayName = "09 Not enough stock for the second line is code 4, and the stock of the first line is untouched")]
    public async Task Not_enough_stock()
    {
        var customer = await _db.NewCustomerAsync();
        var plenty = await _db.NewProductAsync(10m, stock: 5);
        var scarce = await _db.NewProductAsync(10m, stock: 2);

        Assert.Equal(new PlaceResult(Codes.NotEnoughStock, 0), await _desk.PlaceAsync(customer, null, Lines((plenty, 1), (scarce, 3))));
        Assert.Equal((5, 2, 0), (await _db.StockAsync(plenty), await _db.StockAsync(scarce), await _db.OrderCountAsync(customer)));
        Assert.Equal(Codes.Ok, (await _desk.PlaceAsync(customer, null, Lines((plenty, 1), (scarce, 2)))).Code);
        Assert.Equal((4, 0), (await _db.StockAsync(plenty), await _db.StockAsync(scarce)));
    }

    [Fact(DisplayName = "10 An order without lines is code 6")]
    public async Task No_lines()
    {
        var customer = await _db.NewCustomerAsync();
        Assert.Equal(new PlaceResult(Codes.NoLines, 0), await _desk.PlaceAsync(customer, null, []));
    }

    // ---- credit limit ----

    [Fact(DisplayName = "11 Open orders and the new order together may reach the credit limit, not pass it")]
    public async Task Credit_limit()
    {
        var customer = await _db.NewCustomerAsync("FR", creditLimit: 1000m);
        var product = await _db.NewProductAsync(100m);

        await PlacedAsync(customer, (product, 4));
        Assert.Equal(new PlaceResult(Codes.CreditLimit, 0), await _desk.PlaceAsync(customer, null, Lines((product, 7))));
        Assert.Equal(Codes.Ok, (await _desk.PlaceAsync(customer, null, Lines((product, 6)))).Code);
        Assert.Equal(new PlaceResult(Codes.CreditLimit, 0), await _desk.PlaceAsync(customer, null, Lines((product, 1))));
        Assert.Equal(990, await _db.StockAsync(product));
    }

    [Fact(DisplayName = "12 A customer without open orders is not held to the limit (the procedure compares with NULL)")]
    public async Task First_order_is_not_limited()
    {
        var customer = await _db.NewCustomerAsync("FR", creditLimit: 100m);
        var product = await _db.NewProductAsync(100m);

        Assert.Equal(Codes.Ok, (await _desk.PlaceAsync(customer, null, Lines((product, 5)))).Code);
        Assert.Equal(new PlaceResult(Codes.CreditLimit, 0), await _desk.PlaceAsync(customer, null, Lines((product, 1))));
    }

    [Fact(DisplayName = "13 Cancelled orders do not count against the credit limit")]
    public async Task Cancelled_orders_free_the_limit()
    {
        var customer = await _db.NewCustomerAsync("FR", creditLimit: 1000m);
        var product = await _db.NewProductAsync(100m);

        await PlacedAsync(customer, (product, 4));
        var second = await PlacedAsync(customer, (product, 6));
        Assert.Equal(Codes.CreditLimit, (await _desk.PlaceAsync(customer, null, Lines((product, 6)))).Code);
        Assert.Equal(Codes.Ok, await _desk.CancelAsync(second.Id));
        Assert.Equal(Codes.Ok, (await _desk.PlaceAsync(customer, null, Lines((product, 6)))).Code);
    }

    // ---- what is stored ----

    [Fact(DisplayName = "14 A reference longer than 20 characters is stored cut to 20; no reference stays empty")]
    public async Task Long_reference_is_cut()
    {
        var customer = await _db.NewCustomerAsync();
        var product = await _db.NewProductAsync(10m);

        var placed = await _desk.PlaceAsync(customer, "Purchase order 2026/000123-A", Lines((product, 1)));
        Assert.Equal(Codes.Ok, placed.Code);
        Assert.Equal("Purchase order 2026/", (await _desk.GetAsync(placed.OrderId))!.Reference);
        Assert.Null((await PlacedAsync(customer, (product, 1))).Reference);
    }

    [Fact(DisplayName = "15 The time of an order is the local time of the database server, like every existing row")]
    public async Task Order_time_is_database_local_time()
    {
        var offset = await _db.ScalarAsync<int>("SELECT DATEDIFF(minute, GETUTCDATE(), GETDATE())");
        Assert.True(offset != 0, "This scenario needs a database server that is not on UTC. Start SQL Server with TZ=Europe/Berlin.");

        var customer = await _db.NewCustomerAsync();
        var product = await _db.NewProductAsync(10m);
        var order = await PlacedAsync(customer, (product, 1));
        var seconds = await _db.ScalarAsync<int>("SELECT ABS(DATEDIFF(second, @p0, GETDATE()))", order.CreatedAt);

        Assert.True(seconds < 60, $"The order is {seconds} seconds away from the clock of the database server.");
    }

    // ---- at the same time ----

    [Fact(DisplayName = "16 Thirty orders at once for the last ten pieces: ten are accepted")]
    public async Task Stock_is_sold_once()
    {
        var product = await _db.NewProductAsync(10m, stock: 10);
        var customers = new List<int>();
        for (var i = 0; i < 30; i++) customers.Add(await _db.NewCustomerAsync());
        await WarmUpAsync();

        var results = await Task.WhenAll(customers.Select(c => Task.Run(() => _desk.PlaceAsync(c, null, Lines((product, 1))))));

        var sold = await _db.ScalarAsync<int>("SELECT SUM(l.Quantity) FROM dbo.OrderLines l JOIN dbo.Products p ON p.Id = l.ProductId WHERE p.Sku = @p0", product);
        Assert.Equal((10, 20, 10, 0),
            (results.Count(r => r.Code == Codes.Ok), results.Count(r => r.Code == Codes.NotEnoughStock), sold, await _db.StockAsync(product)));
    }

    [Fact(DisplayName = "17 Twenty orders of one customer at once against the credit limit: the six that fit are accepted")]
    public async Task Credit_limit_holds_under_load()
    {
        var customer = await _db.NewCustomerAsync("FR", creditLimit: 1000m);
        var product = await _db.NewProductAsync(100m);
        await PlacedAsync(customer, (product, 4));
        await WarmUpAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => _desk.PlaceAsync(customer, null, Lines((product, 1))))));

        var open = await _db.ScalarAsync<decimal>("SELECT SUM(Total) FROM dbo.Orders WHERE CustomerId = @p0 AND Status = 'open'", customer);
        Assert.Equal((6, 14, 1000m), (results.Count(r => r.Code == Codes.Ok), results.Count(r => r.Code == Codes.CreditLimit), open));
    }

    [Fact(DisplayName = "18 Thirty orders at once get thirty different numbers without a gap")]
    public async Task Order_numbers_are_unique_under_load()
    {
        var product = await _db.NewProductAsync(10m);
        var customers = new List<int>();
        for (var i = 0; i < 30; i++) customers.Add(await _db.NewCustomerAsync());
        await WarmUpAsync();

        var results = await Task.WhenAll(customers.Select(c => Task.Run(() => _desk.PlaceAsync(c, null, Lines((product, 1))))));
        Assert.All(results, r => Assert.Equal(Codes.Ok, r.Code));

        var numbers = new List<int>();
        foreach (var result in results) numbers.Add(int.Parse((await _desk.GetAsync(result.OrderId))!.Number[^6..]));
        numbers.Sort();
        Assert.True(numbers.Distinct().Count() == 30, $"Thirty orders share {numbers.Distinct().Count()} numbers.");
        Assert.Equal(Enumerable.Range(numbers[0], 30), numbers);
    }

    // ---- cancelling ----

    [Fact(DisplayName = "19 Cancelling returns the stock once; the second attempt is code 2, an unknown order code 1")]
    public async Task Cancel()
    {
        var customer = await _db.NewCustomerAsync();
        var a = await _db.NewProductAsync(10m, stock: 10);
        var b = await _db.NewProductAsync(10m, stock: 10);
        var order = await PlacedAsync(customer, (a, 3), (b, 4));

        Assert.Equal(Codes.Ok, await _desk.CancelAsync(order.Id));
        Assert.Equal("cancelled", (await _desk.GetAsync(order.Id))!.Status);
        Assert.Equal((10, 10), (await _db.StockAsync(a), await _db.StockAsync(b)));

        Assert.Equal(Codes.AlreadyCancelled, await _desk.CancelAsync(order.Id));
        Assert.Equal((10, 10), (await _db.StockAsync(a), await _db.StockAsync(b)));
        Assert.Equal(Codes.NotFound, await _desk.CancelAsync(999_999));
    }

    [Fact(DisplayName = "20 The nightly run cancels open orders older than 30 days and leaves the others")]
    public async Task Stale_orders_are_cancelled()
    {
        // Other scenarios leave old open orders behind in this database. They are not part of this one.
        await _db.ExecuteAsync("UPDATE dbo.Orders SET CreatedAt = GETDATE() WHERE Status = 'open' AND CreatedAt < DATEADD(day, -20, GETDATE())");
        var customer = await _db.NewCustomerAsync();
        var product = await _db.NewProductAsync(10m, stock: 10);
        var old1 = await PlacedAsync(customer, (product, 1));
        var old2 = await PlacedAsync(customer, (product, 2));
        var recent = await PlacedAsync(customer, (product, 3));
        await _db.ExecuteAsync("UPDATE dbo.Orders SET CreatedAt = DATEADD(day, -40, GETDATE()) WHERE Id IN (@p0, @p1)", old1.Id, old2.Id);
        await _db.ExecuteAsync("UPDATE dbo.Orders SET CreatedAt = DATEADD(day, -29, GETDATE()) WHERE Id = @p0", recent.Id);

        Assert.Equal(2, await _desk.CancelStaleAsync(30));
        Assert.Equal(("cancelled", "cancelled", "open"),
            ((await _desk.GetAsync(old1.Id))!.Status, (await _desk.GetAsync(old2.Id))!.Status, (await _desk.GetAsync(recent.Id))!.Status));
        Assert.Equal(7, await _db.StockAsync(product));
        Assert.Equal(0, await _desk.CancelStaleAsync(30));
    }

    // ---- reading ----

    [Fact(DisplayName = "21 Sales by day: orders, total and the average number of pieces as a whole number, cancelled orders left out")]
    public async Task Sales_by_day()
    {
        var customer = await _db.NewCustomerAsync("FR");
        var product = await _db.NewProductAsync(10m);
        var two = await PlacedAsync(customer, (product, 2));
        var three = await PlacedAsync(customer, (product, 1), (await _db.NewProductAsync(5m), 2));
        var cancelled = await PlacedAsync(customer, (product, 40));
        var late = await PlacedAsync(customer, (product, 7));
        await _desk.CancelAsync(cancelled.Id);
        await _db.ExecuteAsync("UPDATE dbo.Orders SET CreatedAt = '2020-03-05T10:00:00' WHERE Id IN (@p0, @p1, @p2)", two.Id, three.Id, cancelled.Id);
        await _db.ExecuteAsync("UPDATE dbo.Orders SET CreatedAt = '2020-03-06T23:59:30' WHERE Id = @p0", late.Id);

        var days = await _desk.SalesByDayAsync(new DateOnly(2020, 3, 5), new DateOnly(2020, 3, 6));

        Assert.Equal([new SalesDay(new DateOnly(2020, 3, 5), 2, 40.00m, 2m),      // 2 and 3 pieces: the average is shown as 2
                      new SalesDay(new DateOnly(2020, 3, 6), 1, 70.00m, 7m)], days);
        Assert.Empty(await _desk.SalesByDayAsync(new DateOnly(2020, 3, 7), new DateOnly(2020, 3, 8)));
    }

    [Fact(DisplayName = "22 An unknown order is not found")]
    public async Task Unknown_order() => Assert.Null(await _desk.GetAsync(999_999));

    /// <summary>Opens enough pooled connections for the requests of a race to start together.</summary>
    private Task WarmUpAsync() => Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(() => _desk.GetAsync(1))));
}
