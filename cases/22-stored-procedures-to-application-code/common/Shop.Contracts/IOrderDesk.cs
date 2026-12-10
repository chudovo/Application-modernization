namespace Shop;

/// <summary>
/// What the rest of the application sees of ordering. Three implementations exist: the old one calls stored
/// procedures, the first port and the finished version have the logic in C#. The scenarios run against all three.
/// </summary>
public interface IOrderDesk
{
    Task<PlaceResult> PlaceAsync(int customerId, string? reference, IReadOnlyList<LineRequest> lines);
    Task<Order?> GetAsync(int orderId);
    Task<int> CancelAsync(int orderId);

    /// <summary>Cancels open orders older than the given number of days. Returns how many were cancelled.</summary>
    Task<int> CancelStaleAsync(int days);

    Task<IReadOnlyList<SalesDay>> SalesByDayAsync(DateOnly from, DateOnly to);

    /// <summary>Round trips to the database since this object was created: commands, and the start and end of transactions.</summary>
    long RoundTrips { get; }
}

/// <summary>The return codes of the old procedures. Callers of the application know them, so they stay.</summary>
public static class Codes
{
    public const int Ok = 0, NotFound = 1, CustomerBlocked = 2, AlreadyCancelled = 2, UnknownProduct = 3,
                     NotEnoughStock = 4, CreditLimit = 5, NoLines = 6;
}

public sealed record LineRequest(string Sku, int Quantity);
public sealed record PlaceResult(int Code, int OrderId);
public sealed record OrderLine(int LineNumber, string Sku, int Quantity, decimal UnitPrice, decimal DiscountPercent, decimal Net, decimal Tax);
public sealed record Order(int Id, string Number, int CustomerId, string? Reference, string Status,
                           decimal Net, decimal Tax, decimal Total, DateTime CreatedAt, IReadOnlyList<OrderLine> Lines);
public sealed record SalesDay(DateOnly Day, int Orders, decimal Total, decimal AveragePieces);
