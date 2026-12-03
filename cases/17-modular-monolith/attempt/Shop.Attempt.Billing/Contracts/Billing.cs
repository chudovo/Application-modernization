namespace Shop.Attempt.Billing.Contracts;

/// <summary>What other modules may ask of billing.</summary>
public interface IBilling
{
    /// <summary>Checks the credit limit of the customer and writes an invoice. Returns the invoice number.</summary>
    Task<string> InvoiceAsync(long orderId, string customer, decimal amount);

    /// <summary>Voids the invoice of an order that was cancelled.</summary>
    Task VoidAsync(long orderId);
}

/// <summary>Published when an invoice has been paid. Billing does not know who listens.</summary>
public record InvoicePaid(string Number, long OrderId);
