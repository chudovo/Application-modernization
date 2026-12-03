using Npgsql;

namespace Shop.Before.Services;

public record Invoice(string Number, long OrderId, string Customer, decimal Amount, string Status);
public record Balance(string Customer, decimal CreditLimit, decimal Open);

public sealed class InvoiceService(NpgsqlDataSource db)
{
    public async Task<Invoice> GetAsync(string number)
    {
        await using var connection = await db.OpenConnectionAsync();
        var found = await connection.QueryAsync("SELECT number, order_id, customer_id, amount, status FROM shop.invoices WHERE number = $1",
            row => new Invoice(row.GetString(0), row.GetInt64(1), row.GetString(2), row.GetDecimal(3), row.GetString(4)), number);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_invoice");
    }

    public async Task<Invoice> PayAsync(string number)
    {
        await using (var connection = await db.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            var status = (string?)await connection.ScalarAsync("SELECT status FROM shop.invoices WHERE number = $1 FOR UPDATE", number);
            if (status == null) throw new Refused(404, "unknown_invoice");
            if (status != "open") throw new Refused(409, "invoice_" + status);

            await connection.ExecuteAsync("UPDATE shop.invoices SET status = 'paid' WHERE number = $1", number);
            // Billing code writing to the orders table: short, and the reason nobody can change that table alone.
            await connection.ExecuteAsync("UPDATE shop.orders SET status = 'paid' WHERE id = (SELECT order_id FROM shop.invoices WHERE number = $1)", number);
            await transaction.CommitAsync();
        }
        return await GetAsync(number);
    }

    public async Task<Balance> BalanceAsync(string customer)
    {
        await using var connection = await db.OpenConnectionAsync();
        var found = await connection.QueryAsync(
            "SELECT c.id, c.credit_limit, (SELECT COALESCE(SUM(amount), 0) FROM shop.invoices i WHERE i.customer_id = c.id AND i.status = 'open') " +
            "FROM shop.customers c WHERE c.id = $1",
            row => new Balance(row.GetString(0), row.GetDecimal(1), row.GetDecimal(2)), customer);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_customer");
    }
}
