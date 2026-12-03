using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Shop.Catalog.Contracts;
using Shop.Platform;

namespace Shop.Catalog;

internal sealed class Marker;

internal record NewProduct(string Sku, string Name, decimal Price, int Stock);
internal record ProductChange(string Name, decimal Price);

internal sealed class CatalogService(UnitOfWork work, IServiceProvider services) : ICatalog
{
    private readonly ModuleDb _db = work.For<Marker>();

    private static Product Read(NpgsqlDataReader row) => new(row.GetString(0), row.GetString(1), row.GetDecimal(2), row.GetInt32(3));

    public Task<List<Product>> ListAsync() => _db.QueryAsync("SELECT sku, name, price, stock FROM catalog.products ORDER BY sku", Read);

    public async Task<Product> GetAsync(string sku)
    {
        var found = await _db.QueryAsync("SELECT sku, name, price, stock FROM catalog.products WHERE sku = $1", Read, sku);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_product");
    }

    public async Task<Product> AddAsync(NewProduct product)
    {
        var added = await _db.ExecuteAsync(
            "INSERT INTO catalog.products (sku, name, price, stock) VALUES ($1, $2, $3, $4) ON CONFLICT (sku) DO NOTHING",
            product.Sku, product.Name, product.Price, product.Stock);
        if (added == 0) throw new Refused(409, "product_exists");
        return new Product(product.Sku, product.Name, product.Price, product.Stock);
    }

    public async Task<Product> ChangeAsync(string sku, ProductChange change)
    {
        var found = await _db.QueryAsync(
            "UPDATE catalog.products SET name = $2, price = $3 WHERE sku = $1 RETURNING sku, name, price, stock", Read, sku, change.Name, change.Price);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_product");
    }

    public async Task DeleteAsync(string sku)
    {
        // The monolith had a foreign key for this rule. The key crossed a module boundary and is gone,
        // so the rule has to be asked for.
        foreach (var guard in services.GetServices<IProductDeletionGuard>())
            if (await guard.IsInUseAsync(sku)) throw new Refused(409, "product_in_use");

        if (await _db.ExecuteAsync("DELETE FROM catalog.products WHERE sku = $1", sku) == 0) throw new Refused(404, "unknown_product");
    }

    public async Task<IReadOnlyList<ReservedLine>> ReserveAsync(IReadOnlyList<Quantity> lines)
    {
        var reserved = new List<ReservedLine>();
        foreach (var line in lines)
        {
            if (line.Units <= 0) throw new Refused(422, "bad_quantity");
            var taken = await _db.QueryAsync(
                "UPDATE catalog.products SET stock = stock - $2 WHERE sku = $1 AND stock >= $2 RETURNING name, price",
                row => new ReservedLine(line.Sku, row.GetString(0), line.Units, row.GetDecimal(1)), line.Sku, line.Units);
            if (taken.Count == 0)
            {
                var known = await _db.ScalarAsync("SELECT 1 FROM catalog.products WHERE sku = $1", line.Sku) != null;
                throw known ? new Refused(409, "insufficient_stock") : new Refused(422, "unknown_product");
            }
            reserved.Add(taken[0]);
        }
        return reserved;
    }

    public async Task ReleaseAsync(IReadOnlyList<Quantity> lines)
    {
        foreach (var line in lines)
            await _db.ExecuteAsync("UPDATE catalog.products SET stock = stock + $2 WHERE sku = $1", line.Sku, line.Units);
    }

    public async Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> skus)
    {
        var names = await _db.QueryAsync("SELECT sku, name FROM catalog.products WHERE sku = ANY($1)",
            row => (Sku: row.GetString(0), Name: row.GetString(1)), (object)skus.ToArray());
        return names.ToDictionary(n => n.Sku, n => n.Name);
    }
}
