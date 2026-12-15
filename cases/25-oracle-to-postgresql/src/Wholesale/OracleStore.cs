using System.Data.Common;
using Oracle.ManagedDataAccess.Client;

namespace Wholesale;

/// <summary>Before: the statements as they have run on Oracle for years.</summary>
public class OracleStore(Database db) : IOrderDesk
{
    private const int UniqueViolation = 1;   // ORA-00001
    private const int NoDataFound = 1403;    // ORA-01403

    public Task<string?> DisplayNameAsync(int customerId) => db.WithConnectionAsync(async c =>
        (string?)await c.Command(
            "SELECT TRIM(title || ' ' || first_name || ' ' || last_name) FROM customers WHERE id = :id",
            ("id", customerId)).ScalarAsync());

    public Task<string?> MaskedIbanAsync(int customerId) => db.WithConnectionAsync(async c =>
        (string?)await c.Command(
            "SELECT '**** ' || SUBSTR(iban, -4) FROM customers WHERE id = :id",
            ("id", customerId)).ScalarAsync());

    public Task<List<string>> CustomerLastNamesAsync() => db.WithConnectionAsync(c =>
        c.Command("SELECT last_name FROM customers ORDER BY last_name").ListAsync(r => r.GetString(0)));

    public Task<List<string>> LargestOpenCustomersAsync(int count) => db.WithConnectionAsync(c =>
        c.Command("""
            SELECT last_name FROM (
                SELECT c.last_name, SUM(l.quantity * l.unit_price) AS open_value
                FROM customers c JOIN orders o ON o.customer_id = c.id JOIN order_lines l ON l.order_id = o.id
                WHERE o.shipped_at IS NULL
                GROUP BY c.last_name
                ORDER BY open_value DESC)
            WHERE ROWNUM <= :n
            """, ("n", count)).ListAsync(r => r.GetString(0)));

    public async Task<int> PlaceOrderAsync(int customerId, DateTime placedAt, string? note, params OrderLine[] lines)
    {
        await using var connection = await db.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var id = Convert.ToInt32(await connection.Command("SELECT orders_seq.NEXTVAL FROM dual").In(transaction).ScalarAsync());
        // An empty note arrives from the form as "". Oracle stores it as NULL.
        await connection.Command(
            "INSERT INTO orders (id, customer_id, placed_at, note) VALUES (:id, :customer, :placed, :note)",
            ("id", id), ("customer", customerId), ("placed", placedAt), ("note", note)).In(transaction).RunAsync();
        for (var i = 0; i < lines.Length; i++)
            await connection.Command("""
                INSERT INTO order_lines (order_id, line_no, product_id, quantity, unit_price)
                SELECT :id, :line_no, id, :quantity, unit_price FROM products WHERE id = :product
                """, ("id", id), ("line_no", i + 1), ("quantity", lines[i].Quantity), ("product", lines[i].ProductId)).In(transaction).RunAsync();

        var over = Convert.ToInt32(await connection.Command("""
            SELECT CASE WHEN (SELECT SUM(l.quantity * l.unit_price)
                              FROM orders o JOIN order_lines l ON l.order_id = o.id
                              WHERE o.customer_id = c.id AND o.shipped_at IS NULL) > c.credit_limit THEN 1 ELSE 0 END
            FROM customers c WHERE c.id = :customer
            """, ("customer", customerId)).In(transaction).ScalarAsync());
        if (over == 1)
        {
            // log_refusal is an autonomous transaction: the entry is committed, the order is rolled back.
            await connection.Command("BEGIN log_refusal(:message); END;", ("message", $"order refused, credit limit, customer {customerId}")).In(transaction).RunAsync();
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
                   DECODE(o.shipped_at, NULL, 'open', 'shipped'),
                   ADD_MONTHS(TRUNC(o.placed_at), 1),
                   ROUND((SELECT SUM(l.quantity * l.unit_price) FROM order_lines l WHERE l.order_id = o.id)
                         * (100 - NVL(o.discount_percent, 0)) / 100, 2)
            FROM orders o WHERE o.id = :id
            """, ("id", orderId)).ListAsync(Read)).FirstOrDefault());

    internal static OrderView Read(DbDataReader r) =>
        new(r.GetDateTime(0), r.Text(1), r.GetString(2), r.GetDateTime(3), Convert.ToDecimal(r.GetValue(4)));

    public Task<List<int>> OrdersWithoutNoteAsync() => db.WithConnectionAsync(c =>
        c.Command("SELECT id FROM orders WHERE note IS NULL ORDER BY id").ListAsync(r => Convert.ToInt32(r.GetValue(0))));

    public Task<int> PacksToPickAsync(int orderId) => db.WithConnectionAsync(async c =>
        Convert.ToInt32(await c.Command("""
            SELECT SUM(CEIL(l.quantity / p.pack_size))
            FROM order_lines l JOIN products p ON p.id = l.product_id WHERE l.order_id = :id
            """, ("id", orderId)).ScalarAsync()));

    public async Task ApplyDiscountAsync(int orderId, string code)
    {
        await using var connection = await db.OpenAsync();
        try
        {
            await connection.Command("BEGIN apply_discount(:order_id, :code); END;", ("order_id", orderId), ("code", code)).RunAsync();
        }
        catch (OracleException e) when (e.Number == NoDataFound)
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
        catch (OracleException e) when (e.Number == UniqueViolation)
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
            catch (OracleException e) when (e.Number == UniqueViolation)
            {
                // Known product: skip it. Oracle undoes the failed statement only; the transaction goes on.
            }
        }
        await transaction.CommitAsync();
        return added;
    }

    private static async Task<int> InsertAsync(DbConnection connection, DbTransaction? transaction, NewProduct product)
    {
        var command = connection.Command("SELECT products_seq.NEXTVAL FROM dual");
        if (transaction != null) command.In(transaction);
        var id = Convert.ToInt32(await command.ScalarAsync());
        command = connection.Command("""
            INSERT INTO products (id, sku, variant, name, unit_price, pack_size, released_on)
            VALUES (:id, :sku, :variant, :name, :price, :pack, TRUNC(SYSDATE))
            """, ("id", id), ("sku", product.Sku), ("variant", product.Variant), ("name", product.Name), ("price", product.UnitPrice), ("pack", product.PackSize));
        if (transaction != null) command.In(transaction);
        await command.RunAsync();
        return id;
    }

    public Task<DateTime?> AvailableFromAsync(int productId) => db.WithConnectionAsync(async c =>
        (await c.Command(
            // The later of the two dates. With no confirmed restock date the answer is NULL: "on request".
            "SELECT GREATEST(released_on, restock_on) FROM products WHERE id = :id",
            ("id", productId)).ListAsync(r => r.Date(0))).Single());

    public Task<List<string>> AuditLogAsync() => db.WithConnectionAsync(c =>
        c.Command("SELECT message FROM audit_log ORDER BY id").ListAsync(r => r.GetString(0)));

    public Task<int> OrderCountAsync() => db.WithConnectionAsync(async c =>
        Convert.ToInt32(await c.Command("SELECT COUNT(*) FROM orders").ScalarAsync()));
}
