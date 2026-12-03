using Shop.Attempt.Billing.Contracts;
using Shop.Attempt.Platform;

namespace Shop.Attempt.Billing;

internal sealed class BillingDb(string connectionString) : ModuleDb(connectionString, "billing_module");

internal record Invoice(string Number, long OrderId, string Customer, decimal Amount, string Status);
internal record Balance(string Customer, decimal CreditLimit, decimal Open);

internal sealed class BillingService(BillingDb db, Events events) : IBilling
{
    public async Task<string> InvoiceAsync(long orderId, string customer, decimal amount)
    {
        await using var work = await db.BeginAsync();
        var limit = await work.ScalarAsync("SELECT credit_limit FROM billing.customers WHERE id = $1 FOR UPDATE", customer);
        if (limit == null) throw new Refused(422, "unknown_customer");

        var open = (decimal)(await work.ScalarAsync(
            "SELECT COALESCE(SUM(amount), 0) FROM billing.invoices WHERE customer_id = $1 AND status = 'open'", customer))!;
        if (open + amount > (decimal)limit) throw new Refused(409, "credit_limit_exceeded");

        var number = (string)(await work.ScalarAsync(
            "INSERT INTO billing.invoices (number, order_id, customer_id, amount, status) " +
            "VALUES ('INV-' || lpad(nextval('billing.invoice_numbers')::text, 6, '0'), $1, $2, $3, 'open') RETURNING number",
            orderId, customer, amount))!;
        await work.CommitAsync();
        return number;
    }

    public async Task VoidAsync(long orderId)
    {
        await using var work = await db.BeginAsync();
        await work.ExecuteAsync("UPDATE billing.invoices SET status = 'void' WHERE order_id = $1", orderId);
        await work.CommitAsync();
    }

    public async Task<Invoice> GetAsync(string number)
    {
        var found = await db.QueryAsync("SELECT number, order_id, customer_id, amount, status FROM billing.invoices WHERE number = $1",
            row => new Invoice(row.GetString(0), row.GetInt64(1), row.GetString(2), row.GetDecimal(3), row.GetString(4)), number);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_invoice");
    }

    public async Task<Invoice> PayAsync(string number)
    {
        await using (var work = await db.BeginAsync())
        {
            var status = (string?)await work.ScalarAsync("SELECT status FROM billing.invoices WHERE number = $1 FOR UPDATE", number);
            if (status == null) throw new Refused(404, "unknown_invoice");
            if (status != "open") throw new Refused(409, "invoice_" + status);
            await work.ExecuteAsync("UPDATE billing.invoices SET status = 'paid' WHERE number = $1", number);
            await work.CommitAsync();
        }
        var invoice = await GetAsync(number);
        await events.PublishAsync(new InvoicePaid(invoice.Number, invoice.OrderId));
        return invoice;
    }

    public async Task<Balance> BalanceAsync(string customer)
    {
        var found = await db.QueryAsync(
            "SELECT c.id, c.credit_limit, (SELECT COALESCE(SUM(amount), 0) FROM billing.invoices i WHERE i.customer_id = c.id AND i.status = 'open') " +
            "FROM billing.customers c WHERE c.id = $1",
            row => new Balance(row.GetString(0), row.GetDecimal(1), row.GetDecimal(2)), customer);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_customer");
    }
}
