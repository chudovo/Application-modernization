using Npgsql;
using Shop.Common;

namespace Customers.Before;

public record Customer(long Id, string Name, string Email, decimal CreditLimit, string Status);
public record NewCustomer(string Name, string Email, decimal CreditLimit);
public record CustomerChange(string Name, decimal CreditLimit);

/// <summary>The customer application. It owns the table "customers" and also writes to "orders".</summary>
public static class CustomersApp
{
    private const string Columns = "id, name, email, credit_limit, status";
    private static Customer Read(NpgsqlDataReader row) => new(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetDecimal(3), row.GetString(4));

    public static WebApplication Build(string connectionString, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        configure?.Invoke(builder);
        var db = NpgsqlDataSource.Create(connectionString);
        var app = builder.Build();
        app.Lifetime.ApplicationStopped.Register(db.Dispose);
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

        // Blocking a customer stops the orders that are not delivered yet. The orders belong to the other
        // application, but they are in the same database, so this is one more UPDATE in the same transaction.
        api.MapPost("/customers/{id:long}/block", (long id) => SetStatusAsync(db, id, "blocked", from: "open", to: "on_hold"));
        api.MapPost("/customers/{id:long}/unblock", (long id) => SetStatusAsync(db, id, "active", from: "on_hold", to: "open"));

        api.MapDelete("/customers/{id:long}", async (long id) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            try
            {
                if (await connection.ExecuteAsync("DELETE FROM customers WHERE id = $1", id) == 0) throw new Refused(404, "unknown_customer");
                return Results.NoContent();
            }
            // The rule "a customer with orders stays" is nowhere in the code. It is the foreign key of the orders table.
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { throw new Refused(409, "customer_has_orders"); }
        });
        return app;
    }

    private static async Task<Customer> SetStatusAsync(NpgsqlDataSource db, long id, string status, string from, string to)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var customer = (await connection.QueryAsync($"UPDATE customers SET status = $2 WHERE id = $1 RETURNING {Columns}", Read, id, status)).SingleOrDefault()
            ?? throw new Refused(404, "unknown_customer");
        await connection.ExecuteAsync("UPDATE orders SET status = $3 WHERE customer_id = $1 AND status = $2", id, from, to);
        await transaction.CommitAsync();
        return customer;
    }
}
