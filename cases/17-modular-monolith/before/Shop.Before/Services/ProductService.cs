using Npgsql;

namespace Shop.Before.Services;

public record Product(string Sku, string Name, decimal Price, int Stock);

public sealed class ProductService(NpgsqlDataSource db)
{
    private static Product Read(NpgsqlDataReader row) => new(row.GetString(0), row.GetString(1), row.GetDecimal(2), row.GetInt32(3));

    public async Task<List<Product>> ListAsync()
    {
        await using var connection = await db.OpenConnectionAsync();
        return await connection.QueryAsync("SELECT sku, name, price, stock FROM shop.products ORDER BY sku", Read);
    }

    public async Task<Product> GetAsync(string sku)
    {
        await using var connection = await db.OpenConnectionAsync();
        var found = await connection.QueryAsync("SELECT sku, name, price, stock FROM shop.products WHERE sku = $1", Read, sku);
        return found.Count == 1 ? found[0] : throw new Refused(404, "unknown_product");
    }

    public async Task<Product> AddAsync(NewProduct product)
    {
        await using var connection = await db.OpenConnectionAsync();
        try
        {
            await connection.ExecuteAsync("INSERT INTO shop.products (sku, name, price, stock) VALUES ($1, $2, $3, $4)",
                product.Sku, product.Name, product.Price, product.Stock);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new Refused(409, "product_exists");
        }
        return new Product(product.Sku, product.Name, product.Price, product.Stock);
    }

    public async Task<Product> ChangeAsync(string sku, ProductChange change)
    {
        await using var connection = await db.OpenConnectionAsync();
        var changed = await connection.ExecuteAsync("UPDATE shop.products SET name = $2, price = $3 WHERE sku = $1", sku, change.Name, change.Price);
        if (changed == 0) throw new Refused(404, "unknown_product");
        return await GetAsync(sku);
    }

    public async Task DeleteAsync(string sku)
    {
        await using var connection = await db.OpenConnectionAsync();
        try
        {
            var deleted = await connection.ExecuteAsync("DELETE FROM shop.products WHERE sku = $1", sku);
            if (deleted == 0) throw new Refused(404, "unknown_product");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            // The rule "a product that was ordered stays" is not written anywhere in this code.
            // It is the foreign key from shop.order_lines.
            throw new Refused(409, "product_in_use");
        }
    }
}
