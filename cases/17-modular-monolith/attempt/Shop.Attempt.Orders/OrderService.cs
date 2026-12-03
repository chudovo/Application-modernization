using Shop.Attempt.Billing.Contracts;
using Shop.Attempt.Catalog.Contracts;
using Shop.Attempt.Platform;

namespace Shop.Attempt.Orders;

internal sealed class OrdersDb(string connectionString) : ModuleDb(connectionString, "orders_module");

internal record NewOrder(string Customer, List<NewOrderLine> Lines);
internal record NewOrderLine(string Sku, int Quantity);
internal record Order(long Id, string Customer, string Status, decimal Total, string Invoice, List<OrderLine> Lines);
internal record OrderLine(string Sku, string Name, int Quantity, decimal UnitPrice);

internal sealed class OrderService(OrdersDb db, ICatalog catalog, IBilling billing) : IEventHandler<InvoicePaid>
{
    /// <summary>
    /// The same steps as in the monolith, each module with its own transaction. The catalog has committed the
    /// reservation before billing is asked; when billing refuses, only the order is rolled back.
    /// </summary>
    public async Task<Order> PlaceAsync(NewOrder order)
    {
        if (order.Lines is not { Count: > 0 }) throw new Refused(422, "no_lines");

        var reserved = await catalog.ReserveAsync(order.Lines.Select(l => new Quantity(l.Sku, l.Quantity)).ToList());
        var total = reserved.Sum(l => l.UnitPrice * l.Units);

        await using var work = await db.BeginAsync();
        var id = (long)(await work.ScalarAsync(
            "INSERT INTO orders.orders (customer_id, status, total) VALUES ($1, 'placed', $2) RETURNING id", order.Customer, total))!;
        await work.ExecuteAsync(
            "INSERT INTO orders.order_lines (order_id, line, sku, quantity, unit_price) " +
            "SELECT $1, l.line, l.sku, l.quantity, l.unit_price FROM unnest($2::text[], $3::int[], $4::numeric[]) WITH ORDINALITY AS l(sku, quantity, unit_price, line)",
            id, reserved.Select(l => l.Sku).ToArray(), reserved.Select(l => l.Units).ToArray(), reserved.Select(l => l.UnitPrice).ToArray());

        var invoice = await billing.InvoiceAsync(id, order.Customer, total);
        await work.ExecuteAsync("UPDATE orders.orders SET invoice = $2 WHERE id = $1", id, invoice);
        await work.CommitAsync();

        return new Order(id, order.Customer, "placed", total, invoice,
            reserved.Select(l => new OrderLine(l.Sku, l.Name, l.Units, l.UnitPrice)).ToList());
    }

    public async Task<Order> GetAsync(long id)
    {
        var found = await ReadAsync("o.id = $1", id);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_order");
    }

    public Task<List<Order>> ListAsync(string customer) => ReadAsync("o.customer_id = $1", customer);

    /// <summary>The join with the products table became a call to the catalog: one call for every order line.</summary>
    private async Task<List<Order>> ReadAsync(string where, object arg)
    {
        var rows = await db.QueryAsync(
            "SELECT o.id, o.customer_id, o.status, o.total, o.invoice, l.sku, l.quantity, l.unit_price " +
            $"FROM orders.orders o JOIN orders.order_lines l ON l.order_id = o.id WHERE {where} ORDER BY o.id DESC, l.line",
            row => (Id: row.GetInt64(0), Customer: row.GetString(1), Status: row.GetString(2), Total: row.GetDecimal(3),
                    Invoice: row.GetString(4), Sku: row.GetString(5), Quantity: row.GetInt32(6), UnitPrice: row.GetDecimal(7)), arg);

        var orders = new List<Order>();
        foreach (var row in rows)
        {
            if (orders.Count == 0 || orders[^1].Id != row.Id) orders.Add(new Order(row.Id, row.Customer, row.Status, row.Total, row.Invoice, []));
            var product = await catalog.FindAsync(row.Sku);
            orders[^1].Lines.Add(new OrderLine(row.Sku, product?.Name ?? "(deleted product)", row.Quantity, row.UnitPrice));
        }
        return orders;
    }

    public async Task<Order> CancelAsync(long id)
    {
        await using (var work = await db.BeginAsync())
        {
            var status = (string?)await work.ScalarAsync("SELECT status FROM orders.orders WHERE id = $1 FOR UPDATE", id);
            if (status == null) throw new Refused(404, "unknown_order");
            if (status != "placed") throw new Refused(409, "order_" + status);

            var lines = await work.QueryAsync("SELECT sku, quantity FROM orders.order_lines WHERE order_id = $1",
                row => new Quantity(row.GetString(0), row.GetInt32(1)), id);
            await catalog.ReleaseAsync(lines);
            await billing.VoidAsync(id);
            await work.ExecuteAsync("UPDATE orders.orders SET status = 'cancelled' WHERE id = $1", id);
            await work.CommitAsync();
        }
        return await GetAsync(id);
    }

    public async Task HandleAsync(InvoicePaid paid)
    {
        await using var work = await db.BeginAsync();
        await work.ExecuteAsync("UPDATE orders.orders SET status = 'paid' WHERE id = $1", paid.OrderId);
        await work.CommitAsync();
    }
}
