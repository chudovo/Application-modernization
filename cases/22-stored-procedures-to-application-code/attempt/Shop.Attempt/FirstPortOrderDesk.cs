using Microsoft.EntityFrameworkCore;

namespace Shop.Attempt;

/// <summary>
/// The first port: usp_PlaceOrder and the other procedures read line by line and written again in C# with
/// EF Core. Every statement of the procedure has its counterpart here, and a review of the two side by side
/// finds nothing missing. It passes 13 of the 22 scenarios. The README explains each of the other nine.
/// </summary>
public sealed class FirstPortOrderDesk : IOrderDesk
{
    private readonly DbContextOptions<ShopContext> _options;
    private readonly RoundTripCounter _counter = new();

    public FirstPortOrderDesk(string connectionString) =>
        _options = new DbContextOptionsBuilder<ShopContext>().UseSqlServer(connectionString).AddInterceptors(_counter).Options;

    public long RoundTrips => _counter.Count;

    public async Task<PlaceResult> PlaceAsync(int customerId, string? reference, IReadOnlyList<LineRequest> lines)
    {
        if (lines.Count == 0) return new PlaceResult(Codes.NoLines, 0);

        await using var db = new ShopContext(_options);
        var customer = await db.Customers.FindAsync(customerId);
        if (customer == null) return new PlaceResult(Codes.NotFound, 0);
        if (customer.Status == "blocked") return new PlaceResult(Codes.CustomerBlocked, 0);

        var now = DateTime.UtcNow;
        var order = new OrderRow { CustomerId = customerId, Reference = reference, Status = "open", CreatedAt = now };

        foreach (var line in lines)
        {
            var product = await db.Products.FirstOrDefaultAsync(p => p.Sku == line.Sku);
            if (product == null) return new PlaceResult(Codes.UnknownProduct, 0);
            if (product.Stock < line.Quantity) return new PlaceResult(Codes.NotEnoughStock, 0);

            var volume = line.Quantity >= 50 ? 10m : line.Quantity >= 10 ? 5m : 0m;
            var discount = customer.DiscountPercent > volume ? customer.DiscountPercent.Value : volume;
            var net = Math.Round(line.Quantity * product.UnitPrice * (100 - discount) / 100, 2);
            var tax = customer.Country == "DE" ? Math.Round(net * product.TaxPercent / 100, 2) : 0m;

            product.Stock -= line.Quantity;
            order.Lines.Add(new OrderLineRow
            {
                LineNumber = order.Lines.Count + 1, ProductId = product.Id, Quantity = line.Quantity,
                UnitPrice = product.UnitPrice, DiscountPercent = discount, Net = net, Tax = tax,
            });
        }

        order.Net = order.Lines.Sum(l => l.Net);
        order.Tax = order.Lines.Sum(l => l.Tax);
        order.Total = order.Net + order.Tax;

        var open = await db.Orders.Where(o => o.CustomerId == customerId && o.Status == "open").SumAsync(o => o.Total);
        if (open + order.Total > customer.CreditLimit) return new PlaceResult(Codes.CreditLimit, 0);

        var counter = await db.OrderNumbers.FindAsync(now.Year);
        if (counter == null) db.OrderNumbers.Add(counter = new OrderNumberRow { Year = now.Year });
        counter.LastNumber += 1;
        order.Number = $"SO-{now.Year}-{counter.LastNumber:000000}";

        db.Orders.Add(order);
        await db.SaveChangesAsync();          // one transaction: the order, its lines, the stock and the counter
        return new PlaceResult(Codes.Ok, order.Id);
    }

    public async Task<Order?> GetAsync(int orderId)
    {
        await using var db = new ShopContext(_options);
        var order = await db.Orders.Include(o => o.Lines).ThenInclude(l => l.Product).FirstOrDefaultAsync(o => o.Id == orderId);
        if (order == null) return null;
        return new Order(order.Id, order.Number, order.CustomerId, order.Reference, order.Status, order.Net, order.Tax, order.Total, order.CreatedAt,
            order.Lines.OrderBy(l => l.LineNumber)
                 .Select(l => new OrderLine(l.LineNumber, l.Product.Sku, l.Quantity, l.UnitPrice, l.DiscountPercent, l.Net, l.Tax)).ToList());
    }

    public async Task<int> CancelAsync(int orderId)
    {
        await using var db = new ShopContext(_options);
        var order = await db.Orders.Include(o => o.Lines).ThenInclude(l => l.Product).FirstOrDefaultAsync(o => o.Id == orderId);
        if (order == null) return Codes.NotFound;
        if (order.Status != "open") return Codes.AlreadyCancelled;

        order.Status = "cancelled";
        foreach (var line in order.Lines) line.Product.Stock += line.Quantity;
        await db.SaveChangesAsync();
        return Codes.Ok;
    }

    public async Task<int> CancelStaleAsync(int days)
    {
        await using var db = new ShopContext(_options);
        var limit = DateTime.UtcNow.AddDays(-days);
        var stale = await db.Orders.Where(o => o.Status == "open" && o.CreatedAt < limit).Select(o => o.Id).ToListAsync();
        var cancelled = 0;
        foreach (var id in stale)
            if (await CancelAsync(id) == Codes.Ok) cancelled++;
        return cancelled;
    }

    public async Task<IReadOnlyList<SalesDay>> SalesByDayAsync(DateOnly from, DateOnly to)
    {
        await using var db = new ShopContext(_options);
        var start = from.ToDateTime(TimeOnly.MinValue);
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var orders = await db.Orders.Include(o => o.Lines)
            .Where(o => o.Status != "cancelled" && o.CreatedAt >= start && o.CreatedAt < end).ToListAsync();
        return orders.GroupBy(o => DateOnly.FromDateTime(o.CreatedAt)).OrderBy(g => g.Key)
            .Select(g => new SalesDay(g.Key, g.Count(), g.Sum(o => o.Total), (decimal)g.Average(o => o.Lines.Sum(l => l.Quantity))))
            .ToList();
    }
}
