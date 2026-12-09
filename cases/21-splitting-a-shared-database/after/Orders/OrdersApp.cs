using Npgsql;
using Shop.Common;

namespace Orders;

public record Order(long Id, long CustomerId, string Customer, string Reference, decimal Total, string Status);
public record NewOrder(long CustomerId, string Reference, decimal Total);
public record OrderPage(int Total, List<Order> Items);
public record TopCustomer(long CustomerId, string Customer, int Orders, decimal Revenue);
public record OrdersOptions(string ConnectionString, string CustomersUrl, int PollMilliseconds = 100);

/// <summary>
/// The order service. It owns the orders table and a copy of what it needs to know about customers. No
/// request of a user waits for the customer service, except the first order of a customer it has not heard of.
/// </summary>
public static class OrdersApp
{
    private const string Select = "SELECT o.id, o.customer_id, c.name, o.reference, o.total, o.status FROM orders o JOIN order_customers c ON c.id = o.customer_id";
    private static Order Read(NpgsqlDataReader row) => new(row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetString(3), row.GetDecimal(4), row.GetString(5));

    public static WebApplication Build(OrdersOptions options, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        configure?.Invoke(builder);
        var db = NpgsqlDataSource.Create(options.ConnectionString);
        var customers = new HttpClient { BaseAddress = new Uri(options.CustomersUrl), Timeout = TimeSpan.FromSeconds(3) };
        var feed = new CustomerFeed(db, customers);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(feed);
        builder.Services.AddHostedService<CustomerFeedReader>();
        var app = builder.Build();
        app.Lifetime.ApplicationStopped.Register(() => { db.Dispose(); customers.Dispose(); });
        var api = app.MapGroup("").AddEndpointFilter(Refused.Filter);

        api.MapPost("/orders", async (NewOrder order) =>
        {
            for (var attempt = 1; ; attempt++)
            {
                await using var connection = await db.OpenConnectionAsync();
                await using var transaction = await connection.BeginTransactionAsync();

                // The lock that used to be on the row in the customers table is on the row of the copy now.
                var customer = (await connection.QueryAsync("SELECT status, credit_limit FROM order_customers WHERE id = $1 FOR UPDATE",
                    row => (Status: row.GetString(0), CreditLimit: row.GetDecimal(1)), order.CustomerId)).SingleOrDefault();

                if (customer == default && attempt == 1)
                {
                    // A customer created a moment ago may not have arrived yet. Read the feed now, then look again.
                    await transaction.RollbackAsync();
                    try { await feed.CatchUpAsync(); }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
                    continue;
                }
                if (customer == default || customer.Status == "deleted") throw new Refused(422, "unknown_customer");
                if (customer.Status != "active") throw new Refused(422, "customer_blocked");

                var open = (decimal)(await connection.ScalarAsync(
                    "SELECT coalesce(sum(total), 0) FROM orders WHERE customer_id = $1 AND status IN ('open', 'on_hold')", order.CustomerId))!;
                if (open + order.Total > customer.CreditLimit) throw new Refused(422, "credit_limit_exceeded");

                try
                {
                    var id = (long)(await connection.ScalarAsync(
                        "INSERT INTO orders (customer_id, reference, total) VALUES ($1, $2, $3) RETURNING id", order.CustomerId, order.Reference, order.Total))!;
                    var placed = (await connection.QueryAsync($"{Select} WHERE o.id = $1", Read, id)).Single();
                    await transaction.CommitAsync();
                    return Results.Created($"/orders/{id}", placed);
                }
                // Only during the move, while the old foreign key to the customers table still exists and the
                // old customer application deletes without asking.
                catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { throw new Refused(422, "unknown_customer"); }
            }
        });

        api.MapGet("/orders/{id:long}", async (long id) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return (await connection.QueryAsync($"{Select} WHERE o.id = $1", Read, id)).SingleOrDefault() ?? throw new Refused(404, "unknown_order");
        });

        api.MapPost("/orders/{id:long}/cancel", (long id) => FinishAsync(db, id, "cancelled"));
        api.MapPost("/orders/{id:long}/deliver", (long id) => FinishAsync(db, id, "delivered"));

        // The same query as in the shared database, with the copy in the place of the customers table.
        api.MapGet("/orders", async (string? customer, string? sort, int? page, int? pageSize) =>
        {
            var size = Math.Clamp(pageSize ?? 20, 1, 100);
            var order = sort == "customer" ? "c.name, o.id" : "o.id DESC";
            const string where = "WHERE ($1::text IS NULL OR c.name ILIKE '%' || $1 || '%')";
            await using var connection = await db.OpenConnectionAsync();
            var total = (long)(await connection.ScalarAsync($"SELECT count(*) FROM orders o JOIN order_customers c ON c.id = o.customer_id {where}", customer))!;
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
                FROM orders o JOIN order_customers c ON c.id = o.customer_id
                WHERE o.status <> 'cancelled'
                GROUP BY c.id, c.name ORDER BY sum(o.total) DESC, c.id LIMIT $1
                """,
                row => new TopCustomer(row.GetInt64(0), row.GetString(1), row.GetInt32(2), row.GetDecimal(3)), limit ?? 10);
        });

        // For the customer service, before it deletes a customer. Answers 409 if the customer has orders.
        // Otherwise the customer is marked as deleted here first, under the same lock an order takes, so
        // that no order can slip in between this answer and the DELETE on the other side.
        api.MapPost("/internal/customers/{id:long}/retire", async (long id) =>
        {
            await feed.CatchUpAsync();
            await using var connection = await db.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await connection.ExecuteAsync("SELECT 1 FROM order_customers WHERE id = $1 FOR UPDATE", id);
            if (await connection.ScalarAsync("SELECT 1 FROM orders WHERE customer_id = $1 LIMIT 1", id) != null) throw new Refused(409, "customer_has_orders");
            await connection.ExecuteAsync("UPDATE order_customers SET status = 'deleted' WHERE id = $1", id);
            await transaction.CommitAsync();
            return Results.NoContent();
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
