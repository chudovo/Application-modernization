namespace Wholesale;

public record OrderLine(int ProductId, int Quantity);
public record NewProduct(string Sku, string? Variant, string Name, decimal UnitPrice, int PackSize);
public record OrderView(DateTime PlacedAt, string? Note, string Status, DateTime PaymentDue, decimal Total);

public class CreditLimitException() : Exception("the order would exceed the customer's credit limit");
public class DuplicateProductException() : Exception("a product with this SKU and variant already exists");
public class UnknownDiscountCodeException() : Exception("unknown discount code");

/// <summary>
/// Everything the order desk application asks of its database. Three implementations: Oracle (before), the first
/// translation to PostgreSQL, and the finished PostgreSQL version.
/// </summary>
public interface IOrderDesk
{
    Task<string?> DisplayNameAsync(int customerId);
    Task<string?> MaskedIbanAsync(int customerId);
    Task<List<string>> CustomerLastNamesAsync();
    Task<List<string>> LargestOpenCustomersAsync(int count);

    /// <summary>Saves the order, or logs the refusal and throws <see cref="CreditLimitException"/>.</summary>
    Task<int> PlaceOrderAsync(int customerId, DateTime placedAt, string? note, params OrderLine[] lines);
    Task<OrderView?> OrderAsync(int orderId);
    Task<List<int>> OrdersWithoutNoteAsync();
    Task<int> PacksToPickAsync(int orderId);
    Task ApplyDiscountAsync(int orderId, string code);

    Task<int> AddProductAsync(NewProduct product);
    /// <summary>Adds the products that are new and skips the ones that exist, in one transaction. Returns how many were added.</summary>
    Task<int> ImportPriceListAsync(IReadOnlyList<NewProduct> products);
    Task<DateTime?> AvailableFromAsync(int productId);

    Task<List<string>> AuditLogAsync();
    Task<int> OrderCountAsync();
}
