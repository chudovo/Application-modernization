using Npgsql;
using Shop.Attempt.Catalog.Contracts;
using Shop.Attempt.Platform;

namespace Shop.Attempt.Catalog;

internal sealed class CatalogDb(string connectionString) : ModuleDb(connectionString, "catalog_module");

internal record NewProduct(string Sku, string Name, decimal Price, int Stock);
internal record ProductChange(string Name, decimal Price);

internal sealed class CatalogService(CatalogDb db) : ICatalog
{
    private static Product Read(NpgsqlDataReader row) => new(row.GetString(0), row.GetString(1), row.GetDecimal(2), row.GetInt32(3));

    public Task<List<Product>> ListAsync() => db.QueryAsync("SELECT sku, name, price, stock FROM catalog.products ORDER BY sku", Read);

    public async Task<Product?> FindAsync(string sku) =>
        (await db.QueryAsync("SELECT sku, name, price, stock FROM catalog.products WHERE sku = $1", Read, sku)).SingleOrDefault();

    public async Task<Product> GetAsync(string sku) => await FindAsync(sku) ?? throw new Refused(404, "unknown_product");

    public async Task<Product> AddAsync(NewProduct product)
    {
        await using var work = await db.BeginAsync();
        var added = await work.ExecuteAsync(
            "INSERT INTO catalog.products (sku, name, price, stock) VALUES ($1, $2, $3, $4) ON CONFLICT (sku) DO NOTHING",
            product.Sku, product.Name, product.Price, product.Stock);
        if (added == 0) throw new Refused(409, "product_exists");
        await work.CommitAsync();
        return new Product(product.Sku, product.Name, product.Price, product.Stock);
    }

    public async Task<Product> ChangeAsync(string sku, ProductChange change)
    {
        var found = await db.QueryAsync(
            "UPDATE catalog.products SET name = $2, price = $3 WHERE sku = $1 RETURNING sku, name, price, stock", Read, sku, change.Name, change.Price);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_product");
    }

    public async Task DeleteAsync(string sku)
    {
        // The foreign key from the order lines crossed a module boundary, so it was dropped. Nothing took its place.
        await using var work = await db.BeginAsync();
        if (await work.ExecuteAsync("DELETE FROM catalog.products WHERE sku = $1", sku) == 0) throw new Refused(404, "unknown_product");
        await work.CommitAsync();
    }

    public async Task<IReadOnlyList<ReservedLine>> ReserveAsync(IReadOnlyList<Quantity> lines)
    {
        await using var work = await db.BeginAsync();
        var reserved = new List<ReservedLine>();
        foreach (var line in lines)
        {
            if (line.Units <= 0) throw new Refused(422, "bad_quantity");
            var taken = await work.QueryAsync(
                "UPDATE catalog.products SET stock = stock - $2 WHERE sku = $1 AND stock >= $2 RETURNING name, price",
                row => new ReservedLine(line.Sku, row.GetString(0), line.Units, row.GetDecimal(1)), line.Sku, line.Units);
            if (taken.Count == 0)
            {
                var known = await work.ScalarAsync("SELECT 1 FROM catalog.products WHERE sku = $1", line.Sku) != null;
                throw known ? new Refused(409, "insufficient_stock") : new Refused(422, "unknown_product");
            }
            reserved.Add(taken[0]);
        }
        await work.CommitAsync();   // the catalog's transaction ends here, whatever the caller does next
        return reserved;
    }

    public async Task ReleaseAsync(IReadOnlyList<Quantity> lines)
    {
        await using var work = await db.BeginAsync();
        foreach (var line in lines)
            await work.ExecuteAsync("UPDATE catalog.products SET stock = stock + $2 WHERE sku = $1", line.Sku, line.Units);
        await work.CommitAsync();
    }
}
