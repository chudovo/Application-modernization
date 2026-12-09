using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Shop.Common;

namespace Orders.Attempt;

public record Order(long Id, long CustomerId, string Customer, string Reference, decimal Total, string Status);
public record NewOrder(long CustomerId, string Reference, decimal Total);
public record OrderPage(int Total, List<Order> Items);
public record TopCustomer(long CustomerId, string Customer, int Orders, decimal Revenue);
public record CustomerDto(long Id, string Name, string Email, decimal CreditLimit, string Status);

/// <summary>
/// The order service of the first split. Its database has the orders table and nothing else. Every join with
/// the customers table is now an HTTP call to the customer service, one customer at a time.
/// </summary>
public static class OrdersApp
{
    private const string Select = "SELECT id, customer_id, reference, total, status FROM orders";
    private record Row(long Id, long CustomerId, string Reference, decimal Total, string Status);
    private static Row Read(NpgsqlDataReader row) => new(row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetDecimal(3), row.GetString(4));

    public static WebApplication Build(string connectionString, string customersUrl, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        configure?.Invoke(builder);
        var db = NpgsqlDataSource.Create(connectionString);
        var customers = new HttpClient { BaseAddress = new Uri(customersUrl), Timeout = TimeSpan.FromSeconds(3) };
        var app = builder.Build();
        app.Lifetime.ApplicationStopped.Register(() => { db.Dispose(); customers.Dispose(); });
        var api = app.MapGroup("").AddEndpointFilter(Refused.Filter);

        async Task<CustomerDto?> CustomerAsync(long id)
        {
            var response = await customers.GetAsync($"/customers/{id}");
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CustomerDto>();
        }

        async Task<Order> WithNameAsync(Row row) =>
            new(row.Id, row.CustomerId, (await CustomerAsync(row.CustomerId))?.Name ?? "(unknown customer)", row.Reference, row.Total, row.Status);

        api.MapPost("/orders", async (NewOrder order) =>
        {
            var customer = await CustomerAsync(order.CustomerId) ?? throw new Refused(422, "unknown_customer");
            if (customer.Status != "active") throw new Refused(422, "customer_blocked");

            await using var connection = await db.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            var open = (decimal)(await connection.ScalarAsync(
                "SELECT coalesce(sum(total), 0) FROM orders WHERE customer_id = $1 AND status IN ('open', 'on_hold')", order.CustomerId))!;
            if (open + order.Total > customer.CreditLimit) throw new Refused(422, "credit_limit_exceeded");
            var id = (long)(await connection.ScalarAsync(
                "INSERT INTO orders (customer_id, reference, total) VALUES ($1, $2, $3) RETURNING id", order.CustomerId, order.Reference, order.Total))!;
            await transaction.CommitAsync();
            return Results.Created($"/orders/{id}", new Order(id, customer.Id, customer.Name, order.Reference, order.Total, "open"));
        });

        api.MapGet("/orders/{id:long}", async (long id) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            var row = (await connection.QueryAsync($"{Select} WHERE id = $1", Read, id)).SingleOrDefault() ?? throw new Refused(404, "unknown_order");
            return await WithNameAsync(row);
        });

        api.MapPost("/orders/{id:long}/cancel", (long id) => FinishAsync(id, "cancelled"));
        api.MapPost("/orders/{id:long}/deliver", (long id) => FinishAsync(id, "delivered"));

        api.MapGet("/orders", async (string? customer, string? sort, int? page, int? pageSize) =>
        {
            var size = Math.Clamp(pageSize ?? 20, 1, 100);
            List<Row> rows;
            long total;
            await using (var connection = await db.OpenConnectionAsync())
            {
                total = (long)(await connection.ScalarAsync("SELECT count(*) FROM orders"))!;
                rows = await connection.QueryAsync($"{Select} ORDER BY id DESC LIMIT $1 OFFSET $2", Read, size, (Math.Max(page ?? 1, 1) - 1) * size);
            }

            // The name is not in this database any more: it is fetched for every row, and the search and the
            // sort by name happen afterwards, on the rows of this one page.
            var items = new List<Order>();
            foreach (var row in rows) items.Add(await WithNameAsync(row));
            if (customer != null) items = items.Where(o => o.Customer.Contains(customer, StringComparison.OrdinalIgnoreCase)).ToList();
            if (sort == "customer") items = items.OrderBy(o => o.Customer, StringComparer.Ordinal).ThenBy(o => o.Id).ToList();
            return new OrderPage((int)total, items);
        });

        api.MapGet("/reports/top-customers", async (int? limit) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            var rows = await connection.QueryAsync(
                "SELECT customer_id, count(*)::int, sum(total) FROM orders WHERE status <> 'cancelled' GROUP BY customer_id ORDER BY sum(total) DESC, customer_id LIMIT $1",
                row => (CustomerId: row.GetInt64(0), Orders: row.GetInt32(1), Revenue: row.GetDecimal(2)), limit ?? 10);
            var report = new List<TopCustomer>();
            foreach (var row in rows) report.Add(new TopCustomer(row.CustomerId, (await CustomerAsync(row.CustomerId))?.Name ?? "(unknown customer)", row.Orders, row.Revenue));
            return report;
        });

        // For the customer service: what it used to do with SQL on the orders table.
        api.MapGet("/internal/customers/{id:long}/orders/count", async (long id) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return (int)(long)(await connection.ScalarAsync("SELECT count(*) FROM orders WHERE customer_id = $1", id))!;
        });
        api.MapPost("/internal/customers/{id:long}/hold", (long id) => MoveAsync(id, "open", "on_hold"));
        api.MapPost("/internal/customers/{id:long}/release", (long id) => MoveAsync(id, "on_hold", "open"));
        return app;

        async Task<IResult> MoveAsync(long customerId, string from, string to)
        {
            await using var connection = await db.OpenConnectionAsync();
            await connection.ExecuteAsync("UPDATE orders SET status = $3 WHERE customer_id = $1 AND status = $2", customerId, from, to);
            return Results.NoContent();
        }

        async Task<Order> FinishAsync(long id, string status)
        {
            await using var connection = await db.OpenConnectionAsync();
            var row = (await connection.QueryAsync(
                "UPDATE orders SET status = $2 WHERE id = $1 AND status IN ('open', 'on_hold') RETURNING id, customer_id, reference, total, status", Read, id, status)).SingleOrDefault();
            if (row == null)
            {
                var exists = await connection.ScalarAsync("SELECT 1 FROM orders WHERE id = $1", id) != null;
                throw exists ? new Refused(409, "order_is_finished") : new Refused(404, "unknown_order");
            }
            return await WithNameAsync(row);
        }
    }
}
