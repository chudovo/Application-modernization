namespace Shop.Attempt.Catalog.Contracts;

public record Product(string Sku, string Name, decimal Price, int Stock);
public record Quantity(string Sku, int Units);
public record ReservedLine(string Sku, string Name, int Units, decimal UnitPrice);

/// <summary>What other modules may ask of the catalog. Everything else in this assembly is internal.</summary>
public interface ICatalog
{
    /// <summary>Takes the units out of stock and returns names and prices as they are now. All lines or none.</summary>
    Task<IReadOnlyList<ReservedLine>> ReserveAsync(IReadOnlyList<Quantity> lines);

    /// <summary>Puts units back into stock.</summary>
    Task ReleaseAsync(IReadOnlyList<Quantity> lines);

    Task<Product?> FindAsync(string sku);
}
