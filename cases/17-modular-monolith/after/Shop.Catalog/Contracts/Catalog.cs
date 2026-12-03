namespace Shop.Catalog.Contracts;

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

    /// <summary>The current names of many products in one call.</summary>
    Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> skus);
}

/// <summary>
/// Asked before a product is deleted. The catalog defines the question; whoever keeps references to products
/// implements it. The catalog does not learn who that is.
/// </summary>
public interface IProductDeletionGuard
{
    Task<bool> IsInUseAsync(string sku);
}
