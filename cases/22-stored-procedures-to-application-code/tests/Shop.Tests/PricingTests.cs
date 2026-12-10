using Xunit;

namespace Shop.Tests;

/// <summary>
/// The rules, tested without a database. This is what the migration buys: these tests need no server, no
/// schema and no test data, and they run in the time it takes to open one connection.
/// </summary>
public sealed class PricingTests
{
    private static readonly ProductTerms Tea = new(1, "TEA", 1.50m, 19m);
    private static readonly ProductTerms Book = new(2, "BOOK", 20.00m, 7m);
    private static CustomerTerms Customer(string country = "DE", decimal? discount = null) => new(country, "active", 1000m, discount);

    [Theory(DisplayName = "Volume discount and the customer's own discount")]
    [InlineData(null, 1, 0)]
    [InlineData(null, 9, 0)]
    [InlineData(null, 10, 5)]
    [InlineData(null, 49, 5)]
    [InlineData(null, 50, 10)]
    [InlineData(7.5, 1, 7.5)]
    [InlineData(7.5, 10, 7.5)]
    [InlineData(7.5, 50, 10)]
    [InlineData(5.0, 10, 5)]
    [InlineData(0.0, 10, 5)]
    public void Discount(double? own, int quantity, double expected) =>
        Assert.Equal((decimal)expected, Pricing.Discount(own is null ? null : (decimal)own.Value, quantity));

    [Theory(DisplayName = "Half a cent goes away from zero, as ROUND() in T-SQL does")]
    [InlineData(0.285, 0.29)]
    [InlineData(0.275, 0.28)]
    [InlineData(4.085, 4.09)]
    [InlineData(4.0849, 4.08)]
    [InlineData(-0.285, -0.29)]
    [InlineData(2.5, 2.5)]
    public void Money(double value, double expected) => Assert.Equal((decimal)expected, Pricing.Money((decimal)value));

    [Theory(DisplayName = "Domestic is 'DE' in any case and with trailing spaces, as under the collation of the database")]
    [InlineData("DE", true)]
    [InlineData("de", true)]
    [InlineData("De", true)]
    [InlineData("DE ", true)]
    [InlineData("FR", false)]
    [InlineData("", false)]
    public void Domestic(string country, bool expected) => Assert.Equal(expected, Pricing.IsDomestic(country));

    [Fact(DisplayName = "An order is the sum of its lines, each line rounded on its own")]
    public void Order_is_sum_of_rounded_lines()
    {
        var order = Pricing.Price(Customer(), [(1, Tea), (1, Tea), (3, Book)]);
        Assert.Equal([0.29m, 0.29m, 4.20m], order.Lines.Select(l => l.Tax));
        Assert.Equal((63.00m, 4.78m, 67.78m), (order.Net, order.Tax, order.Total));   // tax on the sum would be 4.77
    }

    [Fact(DisplayName = "Export has no tax, and the discount applies before tax")]
    public void Export_and_discount()
    {
        Assert.Equal(0m, Pricing.Price(Customer("FR"), [(10, Book)]).Tax);
        var order = Pricing.Price(Customer(discount: 12.5m), [(10, Book)]);
        Assert.Equal((175.00m, 12.25m), (order.Net, order.Tax));
    }

    [Theory(DisplayName = "Credit limit: reached is fine, passed is not, and no open orders means no check")]
    [InlineData(400.0, 600, false)]
    [InlineData(400.0, 600.01, true)]
    [InlineData(0.0, 1000.01, true)]
    [InlineData(null, 5000, false)]
    public void Credit_limit(double? open, double order, bool exceeded) =>
        Assert.Equal(exceeded, Pricing.ExceedsCreditLimit(open is null ? null : (decimal)open.Value, (decimal)order, 1000m));

    [Theory(DisplayName = "A reference is cut to 20 characters")]
    [InlineData(null, null)]
    [InlineData("PO 1", "PO 1")]
    [InlineData("12345678901234567890", "12345678901234567890")]
    [InlineData("123456789012345678901", "12345678901234567890")]
    public void Reference(string? given, string? stored) => Assert.Equal(stored, Pricing.Reference(given));
}
