using System.Data.Common;
using Npgsql;

namespace Wholesale;

/// <summary>
/// The first attempt: every statement of <see cref="OracleStore"/> translated to PostgreSQL syntax, and nothing more.
/// NVL to COALESCE, SUBSTR to substr, DECODE to CASE, ADD_MONTHS to an interval, ROWNUM to LIMIT, sequences to
/// nextval(). One cast was added because PostgreSQL has no round(double precision, integer). Every statement runs.
/// </summary>
public class MechanicalPostgresStore(Database db) : IOrderDesk
{
    public Task<string?> DisplayNameAsync(int customerId) => db.WithConnectionAsync(async c =>
        (string?)await c.Command(
            "SELECT TRIM(title || ' ' || first_name || ' ' || last_name) FROM customers WHERE id = @id",
            ("id", customerId)).ScalarAsync());

    public Task<string?> MaskedIbanAsync(int customerId) => db.WithConnectionAsync(async c =>
        (string?)await c.Command(
            "SELECT '**** ' || substr(iban, -4) FROM customers WHERE id = @id",
            ("id", customerId)).ScalarAsync());

    public Task<List<string>> CustomerLastNamesAsync() => db.WithConnectionAsync(c =>
        c.Command("SELECT last_name FROM customers ORDER BY last_name").ListAsync(r => r.GetString(0)));

    public Task<List<string>> LargestOpenCustomersAsync(int count) => db.WithConnectionAsync(c =>
        c.Command("""
            SELECT c.last_name
            FROM customers c JOIN orders o ON o.customer_id = c.id JOIN order_lines l ON l.order_id = o.id
            WHERE o.shipped_at IS NULL
            GROUP BY c.last_name
            ORDER BY SUM(l.quantity * l.unit_price) DESC
            LIMIT @n
            """, ("n", count)).ListAsync(r => r.GetString(0)));

    public async Task<int> PlaceOrderAsync(int customerId, DateTime placedAt, string? note, params OrderLine[] lines)
    {
        await using var connection = await db.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var id = Convert.ToInt32(await connection.Command("SELECT nextval('orders_seq')").In(transaction).ScalarAsync());
        await connection.Command(
            "INSERT INTO orders (id, customer_id, placed_at, note) VALUES (@id, @customer, @placed, @note)",
            ("id", id), ("customer", customerId), ("placed", placedAt), ("note", note)).In(transaction).RunAsync();
        for (var i = 0; i < lines.Length; i++)
            await connection.Command("""
                INSERT INTO order_lines (order_id, line_no, product_id, quantity, unit_price)
                SELECT @id, @line_no, id, @quantity, unit_price FROM products WHERE id = @product
                """, ("id", id), ("line_no", i + 1), ("quantity", lines[i].Quantity), ("product", lines[i].ProductId)).In(transaction).RunAsync();

        var over = Convert.ToInt32(await connection.Command("""
            SELECT CASE WHEN (SELECT SUM(l.quantity * l.unit_price)
                              FROM orders o JOIN order_lines l ON l.order_id = o.id
                              WHERE o.customer_id = c.id AND o.shipped_at IS NULL) > c.credit_limit THEN 1 ELSE 0 END
            FROM customers c WHERE c.id = @customer
            """, ("customer", customerId)).In(transaction).ScalarAsync());
        if (over == 1)
        {
            await connection.Command("CALL log_refusal(@message)", ("message", $"order refused, credit limit, customer {customerId}")).In(transaction).RunAsync();
            await transaction.RollbackAsync();
            throw new CreditLimitException();
        }

        await transaction.CommitAsync();
        return id;
    }

    public Task<OrderView?> OrderAsync(int orderId) => db.WithConnectionAsync(async c =>
        (await c.Command("""
            SELECT o.placed_at,
                   o.note,
                   CASE o.shipped_at WHEN NULL THEN 'open' ELSE 'shipped' END,
                   date_trunc('day', o.placed_at) + interval '1 month',
                   round(((SELECT SUM(l.quantity * l.unit_price) FROM order_lines l WHERE l.order_id = o.id)
                          * (100 - COALESCE(o.discount_percent, 0)) / 100)::numeric, 2)
            FROM orders o WHERE o.id = @id
            """, ("id", orderId)).ListAsync(OracleStore.Read)).FirstOrDefault());

    public Task<List<int>> OrdersWithoutNoteAsync() => db.WithConnectionAsync(c =>
        c.Command("SELECT id FROM orders WHERE note IS NULL ORDER BY id").ListAsync(r => Convert.ToInt32(r.GetValue(0))));

    public Task<int> PacksToPickAsync(int orderId) => db.WithConnectionAsync(async c =>
        Convert.ToInt32(await c.Command("""
            SELECT SUM(CEIL(l.quantity / p.pack_size))
            FROM order_lines l JOIN products p ON p.id = l.product_id WHERE l.order_id = @id
            """, ("id", orderId)).ScalarAsync()));

    public async Task ApplyDiscountAsync(int orderId, string code)
    {
        await using var connection = await db.OpenAsync();
        try
        {
            await connection.Command("CALL apply_discount(@order_id, @code)", ("order_id", orderId), ("code", code)).RunAsync();
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.NoDataFound)
        {
            throw new UnknownDiscountCodeException();
        }
    }

    public async Task<int> AddProductAsync(NewProduct product)
    {
        await using var connection = await db.OpenAsync();
        try
        {
            return await InsertAsync(connection, null, product);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new DuplicateProductException();
        }
    }

    public async Task<int> ImportPriceListAsync(IReadOnlyList<NewProduct> products)
    {
        await using var connection = await db.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var added = 0;
        foreach (var product in products)
        {
            try
            {
                await InsertAsync(connection, transaction, product);
                added++;
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                // Known product: skip it.
            }
        }
        await transaction.CommitAsync();
        return added;
    }

    private static async Task<int> InsertAsync(DbConnection connection, DbTransaction? transaction, NewProduct product)
    {
        var command = connection.Command("SELECT nextval('products_seq')");
        if (transaction != null) command.In(transaction);
        var id = Convert.ToInt32(await command.ScalarAsync());
        command = connection.Command("""
            INSERT INTO products (id, sku, variant, name, unit_price, pack_size, released_on)
            VALUES (@id, @sku, @variant, @name, @price, @pack, CURRENT_DATE)
            """, ("id", id), ("sku", product.Sku), ("variant", product.Variant), ("name", product.Name), ("price", product.UnitPrice), ("pack", product.PackSize));
        if (transaction != null) command.In(transaction);
        await command.RunAsync();
        return id;
    }

    public Task<DateTime?> AvailableFromAsync(int productId) => db.WithConnectionAsync(async c =>
        (await c.Command(
            "SELECT GREATEST(released_on, restock_on) FROM products WHERE id = @id",
            ("id", productId)).ListAsync(r => r.Date(0))).Single());

    public Task<List<string>> AuditLogAsync() => db.WithConnectionAsync(c =>
        c.Command("SELECT message FROM audit_log ORDER BY id").ListAsync(r => r.GetString(0)));

    public Task<int> OrderCountAsync() => db.WithConnectionAsync(async c =>
        Convert.ToInt32(await c.Command("SELECT COUNT(*) FROM orders").ScalarAsync()));
}
