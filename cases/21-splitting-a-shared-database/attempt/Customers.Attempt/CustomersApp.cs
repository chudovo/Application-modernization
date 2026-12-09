using System.Net.Http.Json;
using Npgsql;
using Shop.Common;

namespace Customers.Attempt;

public record Customer(long Id, string Name, string Email, decimal CreditLimit, string Status);
public record NewCustomer(string Name, string Email, decimal CreditLimit);
public record CustomerChange(string Name, decimal CreditLimit);

/// <summary>
/// The customer service of the first split. Its database has the customers table and nothing else. Every
/// statement that used to touch the orders table is now an HTTP call to the order service.
/// </summary>
public static class CustomersApp
{
    private const string Columns = "id, name, email, credit_limit, status";
    private static Customer Read(NpgsqlDataReader row) => new(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetDecimal(3), row.GetString(4));

    public static WebApplication Build(string connectionString, string ordersUrl, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        configure?.Invoke(builder);
        var db = NpgsqlDataSource.Create(connectionString);
        var orders = new HttpClient { BaseAddress = new Uri(ordersUrl), Timeout = TimeSpan.FromSeconds(3) };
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

        api.MapPost("/customers/{id:long}/block", (long id) => SetStatusAsync(db, orders, id, "blocked", "hold"));
        api.MapPost("/customers/{id:long}/unblock", (long id) => SetStatusAsync(db, orders, id, "active", "release"));

        api.MapDelete("/customers/{id:long}", async (long id) =>
        {
            // What the foreign key did: ask the order service, then delete.
            if (await orders.GetFromJsonAsync<int>($"/internal/customers/{id}/orders/count") > 0) throw new Refused(409, "customer_has_orders");
            await using var connection = await db.OpenConnectionAsync();
            if (await connection.ExecuteAsync("DELETE FROM customers WHERE id = $1", id) == 0) throw new Refused(404, "unknown_customer");
            return Results.NoContent();
        });
        return app;
    }

    private static async Task<Customer> SetStatusAsync(NpgsqlDataSource db, HttpClient orders, long id, string status, string action)
    {
        Customer customer;
        await using (var connection = await db.OpenConnectionAsync())
            customer = (await connection.QueryAsync($"UPDATE customers SET status = $2 WHERE id = $1 RETURNING {Columns}", Read, id, status)).SingleOrDefault()
                ?? throw new Refused(404, "unknown_customer");

        // What the second UPDATE did: tell the order service. The change above is already committed.
        (await orders.PostAsync($"/internal/customers/{id}/{action}", null)).EnsureSuccessStatusCode();
        return customer;
    }
}
