using System.Net;
using Npgsql;
using Shop.Common;

namespace Customers;

public record Customer(long Id, string Name, string Email, decimal CreditLimit, string Status);
public record NewCustomer(string Name, string Email, decimal CreditLimit);
public record CustomerChange(string Name, decimal CreditLimit);

/// <summary>One entry of the feed: the customer after a change. Status is active, blocked or deleted.</summary>
public record CustomerChanged(long Id, long CustomerId, string Name, string Status, decimal CreditLimit);

/// <param name="Transitional">
/// True for the one release that runs while the old order application is still there (see the README, "The
/// move"): the orders table is in the same database, and nobody reads the feed yet.
/// </param>
public record CustomersOptions(string ConnectionString, string OrdersUrl, bool Transitional = false);

/// <summary>The customer service. It owns the customers table and never touches a table of the order service.</summary>
public static class CustomersApp
{
    private const string Columns = "id, name, email, credit_limit, status";
    private static Customer Read(NpgsqlDataReader row) => new(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetDecimal(3), row.GetString(4));

    public static WebApplication Build(CustomersOptions options, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        configure?.Invoke(builder);
        var db = NpgsqlDataSource.Create(options.ConnectionString);
        var orders = new HttpClient { BaseAddress = new Uri(options.OrdersUrl), Timeout = TimeSpan.FromSeconds(3) };
        var app = builder.Build();
        app.Lifetime.ApplicationStopped.Register(() => { db.Dispose(); orders.Dispose(); });
        var api = app.MapGroup("").AddEndpointFilter(Refused.Filter);

        api.MapPost("/customers", async (NewCustomer customer) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            try
            {
                var created = (await connection.QueryAsync(
                    $"INSERT INTO customers (name, email, credit_limit) VALUES ($1, $2, $3) RETURNING {Columns}", Read,
                    customer.Name, customer.Email, customer.CreditLimit)).Single();
                return Results.Created($"/customers/{created.Id}", created);
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { throw new Refused(409, "email_taken"); }
        });

        api.MapGet("/customers/{id:long}", async (long id) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return (await connection.QueryAsync($"SELECT {Columns} FROM customers WHERE id = $1", Read, id)).SingleOrDefault()
                ?? throw new Refused(404, "unknown_customer");
        });

        api.MapPut("/customers/{id:long}", async (long id, CustomerChange change) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return (await connection.QueryAsync($"UPDATE customers SET name = $2, credit_limit = $3 WHERE id = $1 RETURNING {Columns}", Read,
                id, change.Name, change.CreditLimit)).SingleOrDefault() ?? throw new Refused(404, "unknown_customer");
        });

        // Blocking is a change of the customer and nothing else. What it means for orders is decided by the
        // order service when it reads the change from the feed.
        api.MapPost("/customers/{id:long}/block", (long id) => SetStatusAsync(id, "blocked", from: "open", to: "on_hold"));
        api.MapPost("/customers/{id:long}/unblock", (long id) => SetStatusAsync(id, "active", from: "on_hold", to: "open"));

        api.MapDelete("/customers/{id:long}", async (long id) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            try
            {
                // The row stays locked while the order service is asked: nobody renames or unblocks a customer
                // between the answer and the DELETE. An HTTP call inside a transaction is a price worth paying
                // for a command that is this rare.
                if (await connection.ScalarAsync("SELECT 1 FROM customers WHERE id = $1 FOR UPDATE", id) == null) throw new Refused(404, "unknown_customer");
                if (!options.Transitional) await RetireAsync(id);
                await connection.ExecuteAsync("DELETE FROM customers WHERE id = $1", id);
                await transaction.CommitAsync();
                return Results.NoContent();
            }
            // Only while the old foreign key still exists (transitional release).
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { throw new Refused(409, "customer_has_orders"); }
        });

        // The feed. The order service asks for everything after the last change it has applied.
        app.MapGet("/changes", async (long? after, int? limit) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return await connection.QueryAsync(
                "SELECT id, customer_id, name, status, credit_limit FROM customer_changes WHERE id > $1 ORDER BY id LIMIT $2",
                row => new CustomerChanged(row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetString(3), row.GetDecimal(4)),
                after ?? 0, Math.Clamp(limit ?? 500, 1, 1000));
        });
        return app;

        async Task<Customer> SetStatusAsync(long id, string status, string from, string to)
        {
            await using var connection = await db.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            var customer = (await connection.QueryAsync($"UPDATE customers SET status = $2 WHERE id = $1 RETURNING {Columns}", Read, id, status)).SingleOrDefault()
                ?? throw new Refused(404, "unknown_customer");
            if (options.Transitional) await connection.ExecuteAsync("UPDATE orders SET status = $3 WHERE customer_id = $1 AND status = $2", id, from, to);
            await transaction.CommitAsync();
            return customer;
        }

        // The order service answers under a lock of its own: either the customer has orders, or it has none
        // and will not get any. If it cannot be reached, the customer is not deleted.
        async Task RetireAsync(long id)
        {
            HttpResponseMessage response;
            try { response = await orders.PostAsync($"/internal/customers/{id}/retire", null); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new Refused(503, "order_service_unavailable"); }
            if (response.StatusCode == HttpStatusCode.Conflict) throw new Refused(409, "customer_has_orders");
            if (!response.IsSuccessStatusCode) throw new Refused(503, "order_service_unavailable");
        }
    }
}
