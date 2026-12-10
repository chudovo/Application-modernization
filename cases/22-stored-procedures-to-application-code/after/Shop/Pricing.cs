namespace Shop;

public sealed record CustomerTerms(string Country, string Status, decimal CreditLimit, decimal? DiscountPercent);
public sealed record ProductTerms(int ProductId, string Sku, decimal UnitPrice, decimal TaxPercent);
public sealed record PricedLine(int LineNumber, int ProductId, int Quantity, decimal UnitPrice, decimal DiscountPercent, decimal Net, decimal Tax);
public sealed record PricedOrder(IReadOnlyList<PricedLine> Lines, decimal Net, decimal Tax)
{
    public decimal Total => Net + Tax;
}

/// <summary>
/// The rules that used to be in usp_PlaceOrder. No database, no clock, no I/O: the tests in PricingTests call
/// these functions directly. Each rule states where T-SQL and C# disagree by default, and which side it takes.
/// </summary>
public static class Pricing
{
    public static PricedOrder Price(CustomerTerms customer, IReadOnlyList<(int Quantity, ProductTerms Product)> lines)
    {
        var domestic = IsDomestic(customer.Country);
        var priced = new List<PricedLine>(lines.Count);
        foreach (var (quantity, product) in lines)
        {
            var discount = Discount(customer.DiscountPercent, quantity);
            var net = Money(quantity * product.UnitPrice * (100 - discount) / 100);
            var tax = domestic ? Money(net * product.TaxPercent / 100) : 0m;
            priced.Add(new PricedLine(priced.Count + 1, product.ProductId, quantity, product.UnitPrice, discount, net, tax));
        }
        return new PricedOrder(priced, priced.Sum(l => l.Net), priced.Sum(l => l.Tax));
    }

    /// <summary>5 % from 10 pieces, 10 % from 50. The customer's own discount wins if it is larger; no discount is NULL in the table.</summary>
    public static decimal Discount(decimal? customerPercent, int quantity)
    {
        var volume = quantity >= 50 ? 10m : quantity >= 10 ? 5m : 0m;
        return customerPercent is { } own && own > volume ? own : volume;
    }

    /// <summary>
    /// ROUND() in T-SQL rounds a half away from zero: 0.285 becomes 0.29. Math.Round without a mode rounds it
    /// to the even neighbour: 0.28. Every invoice ever written by the procedure used the first rule.
    /// </summary>
    public static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// In the procedure this was IF @Country = 'DE', compared under the collation of the database: without regard
    /// to case, and trailing spaces do not count. The table has rows with 'de'.
    /// </summary>
    public static bool IsDomestic(string country) => string.Equals(country.TrimEnd(), "DE", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The procedure computed SUM(Total) of the open orders and compared @Open + @Total with the limit. For a
    /// customer without open orders the sum is NULL, the comparison is not true, and the order is accepted
    /// whatever its size. That is most likely a bug of many years ago, and by now it is how the shop works:
    /// the first order of a customer is not held to the limit. This port keeps it and says so. Changing it is a
    /// decision for the people who own the credit rules, to be taken on its own and not inside a migration.
    /// </summary>
    public static bool ExceedsCreditLimit(decimal? openTotal, decimal orderTotal, decimal limit) =>
        openTotal is { } open && open + orderTotal > limit;

    /// <summary>
    /// The parameter of the procedure was varchar(20), and SQL Server cuts a longer argument to that length
    /// without a word. An INSERT from code with the longer value fails with error 2628 instead.
    /// </summary>
    public static string? Reference(string? reference) => reference is { Length: > 20 } ? reference[..20] : reference;
}
