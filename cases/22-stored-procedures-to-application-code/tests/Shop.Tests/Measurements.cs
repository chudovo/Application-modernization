using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace Shop.Tests;

/// <summary>Numbers for the README. They are printed as RESULT lines; the assertions only fix what must not change.</summary>
public sealed class Measurements(ITestOutputHelper output)
{
    private static readonly Version[] Versions = [Version.Procedures, Version.FirstPort, Version.Code];

    [Fact(DisplayName = "M1 Round trips to the database for one order with five lines")]
    public async Task Round_trips()
    {
        var db = await TestDatabase.CreateAsync("Shop_measure_1", "schema.sql", "procedures.sql", "migration/01-grant-table-rights.sql");
        var customer = await db.NewCustomerAsync();
        var lines = new List<LineRequest>();
        for (var i = 0; i < 5; i++) lines.Add(new LineRequest(await db.NewProductAsync(10m + i), 2));

        output.WriteLine("RESULT server: " + (await db.ScalarAsync<string>("SELECT @@VERSION")).Split('\n')[0].Trim()
                         + ", collation " + await db.ScalarAsync<string>("SELECT CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS nvarchar(100))")
                         + ", local time is UTC" + await db.ScalarAsync<string>("SELECT FORMAT(DATEDIFF(minute, GETUTCDATE(), GETDATE()) / 60.0, '+0.#;-0.#')"));
        var trips = new Dictionary<Version, long>();
        foreach (var version in Versions)
        {
            var desk = db.Desk(version);
            Assert.Equal(Codes.Ok, (await desk.PlaceAsync(customer, null, lines)).Code);
            trips[version] = desk.RoundTrips;
        }
        output.WriteLine($"RESULT round trips for an order with 5 lines: procedure {trips[Version.Procedures]}, first port {trips[Version.FirstPort]}, code {trips[Version.Code]}");
        Assert.Equal((1, 4), (trips[Version.Procedures], trips[Version.Code]));
        Assert.True(trips[Version.FirstPort] > trips[Version.Code]);
    }

    [Fact(DisplayName = "M2 Time for 300 orders with five lines, one after the other")]
    public async Task Time_per_order()
    {
        var db = await TestDatabase.CreateAsync("Shop_measure_2", "schema.sql", "procedures.sql", "migration/01-grant-table-rights.sql");
        var customer = await db.NewCustomerAsync();
        var lines = new List<LineRequest>();
        for (var i = 0; i < 5; i++) lines.Add(new LineRequest(await db.NewProductAsync(10m + i, stock: 1_000_000), 2));

        foreach (var version in Versions)
        {
            var desk = db.Desk(version);
            for (var i = 0; i < 20; i++) await desk.PlaceAsync(customer, null, lines);      // warm up: pool, plans, JIT
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < 300; i++) Assert.Equal(Codes.Ok, (await desk.PlaceAsync(customer, null, lines)).Code);
            output.WriteLine($"RESULT 300 orders, {version}: {watch.ElapsedMilliseconds} ms, {watch.Elapsed.TotalMilliseconds / 300:F2} ms per order");
        }
    }

    [Fact(DisplayName = "M3 The report over a year of orders: where the rows are grouped")]
    public async Task Report()
    {
        var db = await TestDatabase.CreateAsync("Shop_measure_3", "schema.sql", "procedures.sql", "migration/01-grant-table-rights.sql");
        var customer = await db.NewCustomerAsync("FR");
        await db.NewProductAsync(10m);
        await db.NewProductAsync(5m);

        // 40,000 orders with two lines each, spread over the days of 2021.
        await db.ExecuteAsync("""
            WITH n AS (SELECT TOP (40000) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS i FROM sys.all_columns a CROSS JOIN sys.all_columns b)
            INSERT INTO dbo.Orders (Number, CustomerId, Status, Net, Tax, Total, CreatedAt)
            SELECT CONCAT('SO-2021-', FORMAT(i, '000000')), @p0, CASE WHEN i % 20 = 0 THEN 'cancelled' ELSE 'open' END,
                   25, 0, 25, DATEADD(minute, i * 13, '2021-01-01')
            FROM n;
            INSERT INTO dbo.OrderLines (OrderId, LineNumber, ProductId, Quantity, UnitPrice, DiscountPercent, Net, Tax)
            SELECT o.Id, p.Id, p.Id, 1 + (o.Id + p.Id) % 4, p.UnitPrice, 0, p.UnitPrice, 0
            FROM dbo.Orders o CROSS JOIN dbo.Products p;
            """, customer);

        DateOnly from = new(2021, 1, 1), to = new(2021, 12, 31);
        var reports = new Dictionary<Version, IReadOnlyList<SalesDay>>();
        foreach (var version in Versions)
        {
            var desk = db.Desk(version);
            await desk.SalesByDayAsync(from, to);
            var times = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                var watch = Stopwatch.StartNew();
                reports[version] = await desk.SalesByDayAsync(from, to);
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            output.WriteLine($"RESULT report over 40,000 orders, {version}: median {times[2]:F0} ms, {reports[version].Count} rows returned to the caller");
        }

        Assert.Equal(reports[Version.Procedures], reports[Version.Code]);
        var different = reports[Version.Procedures].Zip(reports[Version.FirstPort]).Count(pair => pair.First != pair.Second);
        output.WriteLine($"RESULT report, first port: {different} of {reports[Version.Procedures].Count} days differ from the procedure; it read 40,000 orders and 80,000 lines into memory");
    }
}
