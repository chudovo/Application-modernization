using Npgsql;
using Shop.Common;

namespace Orders.Before;

public record Order(long Id, long CustomerId, string Customer, string Reference, decimal Total, string Status);
public record NewOrder(long CustomerId, string Reference, decimal Total);
public record OrderPage(int Total, List<Order> Items);
public record TopCustomer(long CustomerId, string Customer, int Orders, decimal Revenue);

/// <summary>The order application. It owns the table "orders" and reads "customers" in almost every request.</summary>
public static class OrdersApp
{
    private const string Select = "SELECT o.id, o.customer_id, c.name, o.reference, o.total, o.status FROM orders o JOIN customers c ON c.id = o.customer_id";
    private static Order Read(NpgsqlDataReader row) => new(row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetString(3), row.GetDecimal(4), row.GetString(5));

    public static WebApplication Build(string connectionString, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        configure?.Invoke(builder);
        var db = NpgsqlDataSource.Create(connectionString);
        var app = builder.Build();
        app.Lifetime.ApplicationStopped.Register(db.Dispose);
        var api = app.MapGroup("").AddEndpointFilter(Refused.Filter);

        api.MapPost("/orders", async (NewOrder order) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            // The row of the customer is locked until the order is stored. Two orders of one customer wait for
            // each other here, and that is the only thing that makes the credit limit hold.
            var customer = (await connection.QueryAsync("SELECT status, credit_limit FROM customers WHERE id = $1 FOR UPDATE",
                row => (Status: row.GetString(0), CreditLimit: row.GetDecimal(1)), order.CustomerId)).SingleOrDefault();
            if (customer == default) throw new Refused(422, "unknown_customer");
            if (customer.Status != "active") throw new Refused(422, "customer_blocked");

            var open = (decimal)(await connection.ScalarAsync(
                "SELECT coalesce(sum(total), 0) FROM orders WHERE customer_id = $1 AND status IN ('open', 'on_hold')", order.CustomerId))!;
            if (open + order.Total > customer.CreditLimit) throw new Refused(422, "credit_limit_exceeded");

            var id = (long)(await connection.ScalarAsync(
                "INSERT INTO orders (customer_id, reference, total) VALUES ($1, $2, $3) RETURNING id", order.CustomerId, order.Reference, order.Total))!;
            var placed = (await connection.QueryAsync($"{Select} WHERE o.id = $1", Read, id)).Single();
            await transaction.CommitAsync();
            return Results.Created($"/orders/{id}", placed);
        });

        api.MapGet("/orders/{id:long}", async (long id) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return (await connection.QueryAsync($"{Select} WHERE o.id = $1", Read, id)).SingleOrDefault() ?? throw new Refused(404, "unknown_order");
        });

        api.MapPost("/orders/{id:long}/cancel", (long id) => FinishAsync(db, id, "cancelled"));
        api.MapPost("/orders/{id:long}/deliver", (long id) => FinishAsync(db, id, "delivered"));

        // The list of the back office: search by the name of the customer, sort by it, page through the result.
        api.MapGet("/orders", async (string? customer, string? sort, int? page, int? pageSize) =>
        {
            var size = Math.Clamp(pageSize ?? 20, 1, 100);
            var order = sort == "customer" ? "c.name, o.id" : "o.id DESC";
            const string where = "WHERE ($1::text IS NULL OR c.name ILIKE '%' || $1 || '%')";
            await using var connection = await db.OpenConnectionAsync();
            var total = (long)(await connection.ScalarAsync($"SELECT count(*) FROM orders o JOIN customers c ON c.id = o.customer_id {where}", customer))!;
            var items = await connection.QueryAsync($"{Select} {where} ORDER BY {order} LIMIT $2 OFFSET $3", Read,
                customer, size, (Math.Max(page ?? 1, 1) - 1) * size);
            return new OrderPage((int)total, items);
        });

        api.MapGet("/reports/top-customers", async (int? limit) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return await connection.QueryAsync(
                """
                SELECT c.id, c.name, count(*)::int, sum(o.total)
                FROM orders o JOIN customers c ON c.id = o.customer_id
                WHERE o.status <> 'cancelled'
                GROUP BY c.id, c.name ORDER BY sum(o.total) DESC, c.id LIMIT $1
                """,
                row => new TopCustomer(row.GetInt64(0), row.GetString(1), row.GetInt32(2), row.GetDecimal(3)), limit ?? 10);
        });
        return app;
    }

    private static async Task<Order> FinishAsync(NpgsqlDataSource db, long id, string status)
    {
        await using var connection = await db.OpenConnectionAsync();
        if (await connection.ExecuteAsync("UPDATE orders SET status = $2 WHERE id = $1 AND status IN ('open', 'on_hold')", id, status) == 0)
        {
            var exists = await connection.ScalarAsync("SELECT 1 FROM orders WHERE id = $1", id) != null;
            throw exists ? new Refused(409, "order_is_finished") : new Refused(404, "unknown_order");
        }
        return (await connection.QueryAsync($"{Select} WHERE o.id = $1", Read, id)).Single();
    }
}
