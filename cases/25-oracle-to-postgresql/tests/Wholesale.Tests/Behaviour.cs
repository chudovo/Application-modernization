using System.Globalization;

namespace Wholesale.Tests;

/// <summary>
/// What the order desk does with its data, as named checks against <see cref="IOrderDesk"/>. Oracle defines the
/// expected results: this is what users have seen for years. Every check runs on a fresh copy of the data.
/// </summary>
public static class Behaviour
{
    private static readonly DateTime Afternoon = new(2027, 3, 4, 15, 30, 0);
    private static readonly NewProduct[] PriceList =
    [
        new("NUT-M8", null, "Hex nut M8", 0.12m, 100),
        new("BOLT-M8", "A2", "Hex bolt M8, stainless", 0.72m, 50),
        new("WASHER-8", "", "Washer 8 mm", 0.05m, 200),
        new("BOLT-M8", "A4", "Hex bolt M8, acid-proof", 0.95m, 50),
    ];

    public static readonly (string Name, Func<IOrderDesk, Task> Check)[] Checks =
    [
        ("a customer without a title has a display name", async store =>
        {
            Equal("Anna Berg", await store.DisplayNameAsync(1));
            Equal("Dr. Jan de Vries", await store.DisplayNameAsync(2));
        }),
        ("the masked IBAN shows the last four characters and no more", async store =>
        {
            Equal("**** 3000", await store.MaskedIbanAsync(1));
            Equal("**** ", await store.MaskedIbanAsync(3));   // no IBAN on file
        }),
        ("customers are listed in the order the users know", async store =>
        {
            Equal("Berg, Zimmer, de Vries, von Stein, Österle", string.Join(", ", await store.CustomerLastNamesAsync()));
        }),
        ("the customers with the largest open orders come first", async store =>
        {
            Equal("Österle, de Vries", string.Join(", ", await store.LargestOpenCustomersAsync(2)));
        }),
        ("an order total is summed to the cent", async store =>
        {
            Equal("47.68", Money((await store.OrderAsync(1))!.Total));
            Equal("141.30", Money((await store.OrderAsync(2))!.Total));
        }),
        ("an order keeps the time of day it was placed", async store =>
        {
            Equal("2027-02-28 16:40:00", Moment((await store.OrderAsync(2))!.PlacedAt));
            var id = await store.PlaceOrderAsync(1, Afternoon, "Second floor", new OrderLine(5, 1));
            Equal("2027-03-04 15:30:00", Moment((await store.OrderAsync(id))!.PlacedAt));
        }),
        ("an order saved with an empty note counts as an order without a note", async store =>
        {
            var id = await store.PlaceOrderAsync(1, Afternoon, "", new OrderLine(5, 1));
            Equal(null, (await store.OrderAsync(id))!.Note);
            Equal($"2, 3, {id}", string.Join(", ", await store.OrdersWithoutNoteAsync()));
        }),
        ("payment is due a month later, and at the end of the month for an order of the last day", async store =>
        {
            Equal("2027-03-31 00:00:00", Moment((await store.OrderAsync(2))!.PaymentDue));   // placed on 28 February
            Equal("2027-03-27 00:00:00", Moment((await store.OrderAsync(3))!.PaymentDue));   // placed on 27 February
        }),
        ("an order that has not shipped is shown as open", async store =>
        {
            Equal("shipped", (await store.OrderAsync(1))!.Status);
            Equal("open", (await store.OrderAsync(2))!.Status);
        }),
        ("packs to pick are rounded up", async store =>
        {
            // Order 1: 2 tool cases in packs of 1 and 7 wall anchors in packs of 2: 2 + 4.
            Equal("6", (await store.PacksToPickAsync(1)).ToString());
            // Order 2: 3 drills in packs of 1 and 120 bolts in packs of 50: 3 + 3.
            Equal("6", (await store.PacksToPickAsync(2)).ToString());
        }),
        ("an order that reaches the credit limit exactly is accepted", async store =>
        {
            // Zimmer has a limit of 300.00. 6 x 0.35 + 9 x 33.10 = 300.00.
            var id = await store.PlaceOrderAsync(3, Afternoon, null, new OrderLine(1, 6), new OrderLine(4, 9));
            Equal("300.00", Money((await store.OrderAsync(id))!.Total));
        }),
        ("an order above the credit limit is refused and not saved", async store =>
        {
            var before = await store.OrderCountAsync();
            await Throws<CreditLimitException>(() => store.PlaceOrderAsync(3, Afternoon, null, new OrderLine(4, 10)));
            Equal(before.ToString(), (await store.OrderCountAsync()).ToString());
        }),
        ("a refused order leaves an entry in the audit log", async store =>
        {
            await Throws<CreditLimitException>(() => store.PlaceOrderAsync(3, Afternoon, null, new OrderLine(4, 10)));
            Equal("order refused, credit limit, customer 3", string.Join(" | ", await store.AuditLogAsync()));
        }),
        ("a known discount code reduces the total", async store =>
        {
            await store.ApplyDiscountAsync(2, "SPRING10");
            Equal("127.17", Money((await store.OrderAsync(2))!.Total));
        }),
        ("an unknown discount code is refused", async store =>
        {
            await Throws<UnknownDiscountCodeException>(() => store.ApplyDiscountAsync(2, "SPRNG10"));
            Equal("141.30", Money((await store.OrderAsync(2))!.Total));
        }),
        ("a second product with the same SKU and no variant is refused", async store =>
        {
            await store.AddProductAsync(new("BOLT-M8", "A4", "Hex bolt M8, acid-proof", 0.95m, 50));
            await Throws<DuplicateProductException>(() => store.AddProductAsync(new("BOLT-M8", null, "Hex bolt M8 (new supplier)", 0.33m, 50)));
        }),
        ("a price list import adds the new products and skips the known ones", async store =>
        {
            Equal("3", (await store.ImportPriceListAsync(PriceList)).ToString());
            // The same list again: nothing is new, not even the washer that came with an empty variant.
            Equal("0", (await store.ImportPriceListAsync(PriceList)).ToString());
        }),
        ("a product without a confirmed restock date has no delivery date", async store =>
        {
            Equal("2027-04-12 00:00:00", Moment((await store.AvailableFromAsync(5))!.Value));
            Equal(null, (await store.AvailableFromAsync(4))?.ToString("yyyy-MM-dd"));
        }),
    ];

    /// <summary>Runs every check on its own fresh databases and returns the ones that failed, with the reason.</summary>
    public static async Task<List<string>> FailuresAsync(Engine engine)
    {
        var failures = new List<string>();
        foreach (var (name, check) in Checks)
        {
            await using var databases = await TestDatabases.CreateAsync(engine);
            try { await check(databases.Store); }
            catch (Exception e) { failures.Add($"{name}: {e.Message.ReplaceLineEndings(" ")}"); }
        }
        return failures;
    }

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Moment(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static void Equal(string? expected, string? actual)
    {
        if (expected != actual) throw new InvalidOperationException($"expected '{expected ?? "(null)"}', got '{actual ?? "(null)"}'");
    }

    private static async Task Throws<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"expected {typeof(T).Name}, and the call succeeded");
    }
}
