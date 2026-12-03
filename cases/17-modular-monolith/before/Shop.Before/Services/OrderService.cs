using Npgsql;

namespace Shop.Before.Services;

public record Order(long Id, string Customer, string Status, decimal Total, string Invoice, List<OrderLine> Lines);
public record OrderLine(string Sku, string Name, int Quantity, decimal UnitPrice);

public sealed class OrderService(NpgsqlDataSource db)
{
    /// <summary>One transaction over the tables of three areas: customers, products, orders, invoices.</summary>
    public async Task<Order> PlaceAsync(NewOrder order)
    {
        if (order.Lines is not { Count: > 0 }) throw new Refused(422, "no_lines");

        long id;
        await using (var connection = await db.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            // The row lock makes two orders of the same customer wait for each other at the credit check.
            var limit = await connection.ScalarAsync("SELECT credit_limit FROM shop.customers WHERE id = $1 FOR UPDATE", order.Customer);
            if (limit == null) throw new Refused(422, "unknown_customer");

            id = (long)(await connection.ScalarAsync("INSERT INTO shop.orders (customer_id, status, total) VALUES ($1, 'placed', 0) RETURNING id", order.Customer))!;

            var total = 0m;
            for (var i = 0; i < order.Lines.Count; i++)
            {
                var line = order.Lines[i];
                if (line.Quantity <= 0) throw new Refused(422, "bad_quantity");
                var price = await connection.ScalarAsync(
                    "UPDATE shop.products SET stock = stock - $2 WHERE sku = $1 AND stock >= $2 RETURNING price", line.Sku, line.Quantity);
                if (price == null)
                {
                    var known = await connection.ScalarAsync("SELECT 1 FROM shop.products WHERE sku = $1", line.Sku) != null;
                    throw known ? new Refused(409, "insufficient_stock") : new Refused(422, "unknown_product");
                }
                await connection.ExecuteAsync("INSERT INTO shop.order_lines (order_id, line, sku, quantity, unit_price) VALUES ($1, $2, $3, $4, $5)",
                    id, i + 1, line.Sku, line.Quantity, (decimal)price);
                total += (decimal)price * line.Quantity;
            }

            var open = (decimal)(await connection.ScalarAsync(
                "SELECT COALESCE(SUM(amount), 0) FROM shop.invoices WHERE customer_id = $1 AND status = 'open'", order.Customer))!;
            if (open + total > (decimal)limit) throw new Refused(409, "credit_limit_exceeded");

            await connection.ExecuteAsync(
                "INSERT INTO shop.invoices (number, order_id, customer_id, amount, status) " +
                "VALUES ('INV-' || lpad(nextval('shop.invoice_numbers')::text, 6, '0'), $1, $2, $3, 'open')", id, order.Customer, total);
            await connection.ExecuteAsync("UPDATE shop.orders SET total = $2 WHERE id = $1", id, total);
            await transaction.CommitAsync();
        }
        return await GetAsync(id);
    }

    public async Task<Order> GetAsync(long id)
    {
        var found = await ReadAsync("o.id = $1", id);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_order");
    }

    public Task<List<Order>> ListAsync(string customer) => ReadAsync("o.customer_id = $1", customer);

    /// <summary>Orders with their lines, product names and invoice numbers: one query, four tables.</summary>
    private async Task<List<Order>> ReadAsync(string where, object arg)
    {
        await using var connection = await db.OpenConnectionAsync();
        var orders = new List<Order>();
        await connection.QueryAsync(
            "SELECT o.id, o.customer_id, o.status, o.total, i.number, l.sku, p.name, l.quantity, l.unit_price " +
            "FROM shop.orders o " +
            "JOIN shop.invoices i ON i.order_id = o.id " +
            "JOIN shop.order_lines l ON l.order_id = o.id " +
            "JOIN shop.products p ON p.sku = l.sku " +
            $"WHERE {where} ORDER BY o.id DESC, l.line",
            row =>
            {
                if (orders.Count == 0 || orders[^1].Id != row.GetInt64(0))
                    orders.Add(new Order(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetDecimal(3), row.GetString(4), []));
                orders[^1].Lines.Add(new OrderLine(row.GetString(5), row.GetString(6), row.GetInt32(7), row.GetDecimal(8)));
                return 0;
            }, arg);
        return orders;
    }

    public async Task<Order> CancelAsync(long id)
    {
        await using (var connection = await db.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            var status = (string?)await connection.ScalarAsync("SELECT status FROM shop.orders WHERE id = $1 FOR UPDATE", id);
            if (status == null) throw new Refused(404, "unknown_order");
            if (status != "placed") throw new Refused(409, "order_" + status);

            await connection.ExecuteAsync(
                "UPDATE shop.products p SET stock = p.stock + l.quantity FROM shop.order_lines l WHERE l.order_id = $1 AND l.sku = p.sku", id);
            await connection.ExecuteAsync("UPDATE shop.invoices SET status = 'void' WHERE order_id = $1", id);
            await connection.ExecuteAsync("UPDATE shop.orders SET status = 'cancelled' WHERE id = $1", id);
            await transaction.CommitAsync();
        }
        return await GetAsync(id);
    }
}
