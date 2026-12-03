using Shop.Billing.Contracts;
using Shop.Platform;

namespace Shop.Billing;

internal sealed class Marker;

internal record Invoice(string Number, long OrderId, string Customer, decimal Amount, string Status);
internal record Balance(string Customer, decimal CreditLimit, decimal Open);

internal sealed class BillingService(UnitOfWork work, Events events) : IBilling
{
    private readonly ModuleDb _db = work.For<Marker>();

    public async Task<string> InvoiceAsync(long orderId, string customer, decimal amount)
    {
        // The row lock makes two orders of the same customer wait for each other at the credit check.
        var limit = await _db.ScalarAsync("SELECT credit_limit FROM billing.customers WHERE id = $1 FOR UPDATE", customer);
        if (limit == null) throw new Refused(422, "unknown_customer");

        var open = (decimal)(await _db.ScalarAsync(
            "SELECT COALESCE(SUM(amount), 0) FROM billing.invoices WHERE customer_id = $1 AND status = 'open'", customer))!;
        if (open + amount > (decimal)limit) throw new Refused(409, "credit_limit_exceeded");

        return (string)(await _db.ScalarAsync(
            "INSERT INTO billing.invoices (number, order_id, customer_id, amount, status) " +
            "VALUES ('INV-' || lpad(nextval('billing.invoice_numbers')::text, 6, '0'), $1, $2, $3, 'open') RETURNING number",
            orderId, customer, amount))!;
    }

    public Task VoidAsync(long orderId) => _db.ExecuteAsync("UPDATE billing.invoices SET status = 'void' WHERE order_id = $1", orderId);

    public async Task<Invoice> GetAsync(string number)
    {
        var found = await _db.QueryAsync("SELECT number, order_id, customer_id, amount, status FROM billing.invoices WHERE number = $1",
            row => new Invoice(row.GetString(0), row.GetInt64(1), row.GetString(2), row.GetDecimal(3), row.GetString(4)), number);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_invoice");
    }

    public async Task<Invoice> PayAsync(string number)
    {
        var status = (string?)await _db.ScalarAsync("SELECT status FROM billing.invoices WHERE number = $1 FOR UPDATE", number);
        if (status == null) throw new Refused(404, "unknown_invoice");
        if (status != "open") throw new Refused(409, "invoice_" + status);

        await _db.ExecuteAsync("UPDATE billing.invoices SET status = 'paid' WHERE number = $1", number);
        var invoice = await GetAsync(number);
        // The monolith updated the orders table here. Billing now says what happened and leaves the rest to whoever listens.
        await events.PublishAsync(new InvoicePaid(invoice.Number, invoice.OrderId));
        return invoice;
    }

    public async Task<Balance> BalanceAsync(string customer)
    {
        var found = await _db.QueryAsync(
            "SELECT c.id, c.credit_limit, (SELECT COALESCE(SUM(amount), 0) FROM billing.invoices i WHERE i.customer_id = c.id AND i.status = 'open') " +
            "FROM billing.customers c WHERE c.id = $1",
            row => new Balance(row.GetString(0), row.GetDecimal(1), row.GetDecimal(2)), customer);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_customer");
    }
}
