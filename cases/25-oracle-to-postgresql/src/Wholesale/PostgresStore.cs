using System.Data.Common;
using Npgsql;

namespace Wholesale;

/// <summary>After. Every statement that differs from the first translation says what Oracle did without being asked.</summary>
public class PostgresStore(Database db) : IOrderDesk
{
    /// <summary>Oracle stores an empty string as NULL. This is the one place where the application now does it itself.</summary>
    private static object? Text(string? value) => string.IsNullOrEmpty(value) ? null : value;

    public Task<string?> DisplayNameAsync(int customerId) => db.WithConnectionAsync(async c =>
        (string?)await c.Command(
            // In Oracle, text || NULL is the text. In PostgreSQL it is NULL. concat_ws skips NULLs.
            "SELECT concat_ws(' ', title, first_name, last_name) FROM customers WHERE id = @id",
            ("id", customerId)).ScalarAsync());

    public Task<string?> MaskedIbanAsync(int customerId) => db.WithConnectionAsync(async c =>
        (string?)await c.Command(
            // Oracle's SUBSTR counts a negative position from the end. PostgreSQL's substr returns the whole
            // string for it: the mask would show the complete IBAN. And a customer without an IBAN has always
            // got "**** " from Oracle, not NULL: the contract caught the first version of this line.
            "SELECT '**** ' || COALESCE(right(iban, 4), '') FROM customers WHERE id = @id",
            ("id", customerId)).ScalarAsync());

    public Task<List<string>> CustomerLastNamesAsync() => db.WithConnectionAsync(c =>
        // Oracle sorted byte by byte (NLS_SORT = BINARY): capitals first, then lower case, then umlauts.
        // The database's own collation sorts as a dictionary would. "C" is the byte order.
        c.Command("""SELECT last_name FROM customers ORDER BY last_name COLLATE "C" """).ListAsync(r => r.GetString(0)));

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
            ("id", id), ("customer", customerId), ("placed", placedAt), ("note", Text(note))).In(transaction).RunAsync();
        for (var i = 0; i < lines.Length; i++)
            await connection.Command("""
                INSERT INTO order_lines (order_id, line_no, product_id, quantity, unit_price)
                SELECT @id, @line_no, id, @quantity, unit_price FROM products WHERE id = @product
                """, ("id", id), ("line_no", i + 1), ("quantity", lines[i].Quantity), ("product", lines[i].ProductId)).In(transaction).RunAsync();

        // The statement is the same as in the first translation. The columns are numeric now, so 6 x 0.35 + 9 x 33.10
        // is 300.00 and not 300.00000000000006.
        var over = Convert.ToInt32(await connection.Command("""
            SELECT CASE WHEN (SELECT SUM(l.quantity * l.unit_price)
                              FROM orders o JOIN order_lines l ON l.order_id = o.id
                              WHERE o.customer_id = c.id AND o.shipped_at IS NULL) > c.credit_limit THEN 1 ELSE 0 END
            FROM customers c WHERE c.id = @customer
            """, ("customer", customerId)).In(transaction).ScalarAsync());
        if (over == 1)
        {
            await transaction.RollbackAsync();
            await LogRefusalAsync($"order refused, credit limit, customer {customerId}");
            throw new CreditLimitException();
        }

        await transaction.CommitAsync();
        return id;
    }

    /// <summary>
    /// What PRAGMA AUTONOMOUS_TRANSACTION did in Oracle: the entry is written over a connection of its own and is
    /// committed whatever happens to the order.
    /// </summary>
    private async Task LogRefusalAsync(string message)
    {
        await using var connection = await db.OpenAsync();
        await connection.Command(
            "INSERT INTO audit_log (id, at, message) VALUES (nextval('audit_seq'), LOCALTIMESTAMP(0), @message)",
            ("message", message)).RunAsync();
    }

    public Task<OrderView?> OrderAsync(int orderId) => db.WithConnectionAsync(async c =>
        (await c.Command("""
            SELECT o.placed_at,
                   o.note,
                   -- DECODE treats NULL as equal to NULL. "CASE x WHEN NULL" never matches.
                   CASE WHEN o.shipped_at IS NULL THEN 'open' ELSE 'shipped' END,
                   -- add_months is defined in schema.sql: the last day of a month stays the last day of a month.
                   add_months(date_trunc('day', o.placed_at), 1),
                   round((SELECT SUM(l.quantity * l.unit_price) FROM order_lines l WHERE l.order_id = o.id)
                         * (100 - COALESCE(o.discount_percent, 0)) / 100, 2)
            FROM orders o WHERE o.id = @id
            """, ("id", orderId)).ListAsync(OracleStore.Read)).FirstOrDefault());

    public Task<List<int>> OrdersWithoutNoteAsync() => db.WithConnectionAsync(c =>
        c.Command("SELECT id FROM orders WHERE note IS NULL ORDER BY id").ListAsync(r => Convert.ToInt32(r.GetValue(0))));

    public Task<int> PacksToPickAsync(int orderId) => db.WithConnectionAsync(async c =>
        Convert.ToInt32(await c.Command("""
            -- In Oracle 7 / 2 is 3.5. Between two integer columns PostgreSQL answers 3.
            SELECT SUM(CEIL(l.quantity::numeric / p.pack_size))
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
            // Raised by SELECT ... INTO STRICT in the procedure.
            throw new UnknownDiscountCodeException();
        }
    }

    public async Task<int> AddProductAsync(NewProduct product)
    {
        await using var connection = await db.OpenAsync();
        try
        {
            return await InsertAsync(connection, null, product, skipKnown: false) ?? throw new DuplicateProductException();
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
            // In PostgreSQL a failed statement ends the transaction: there is nothing to catch and carry on from.
            // ON CONFLICT DO NOTHING never fails on a known product.
            if (await InsertAsync(connection, transaction, product, skipKnown: true) != null) added++;
        await transaction.CommitAsync();
        return added;
    }

    private static async Task<int?> InsertAsync(DbConnection connection, DbTransaction? transaction, NewProduct product, bool skipKnown)
    {
        var command = connection.Command($"""
            INSERT INTO products (id, sku, variant, name, unit_price, pack_size, released_on)
            VALUES (nextval('products_seq'), @sku, @variant, @name, @price, @pack, CURRENT_DATE)
            {(skipKnown ? "ON CONFLICT (sku, variant) DO NOTHING" : "")}
            RETURNING id
            """, ("sku", product.Sku), ("variant", Text(product.Variant)), ("name", product.Name), ("price", product.UnitPrice), ("pack", product.PackSize));
        if (transaction != null) command.In(transaction);
        return (int?)await command.ScalarAsync();
    }

    public Task<DateTime?> AvailableFromAsync(int productId) => db.WithConnectionAsync(async c =>
        (await c.Command(
            // Oracle's GREATEST is NULL when any argument is NULL. PostgreSQL's ignores NULLs and would answer
            // with the release date for a product whose restock date nobody has confirmed.
            "SELECT CASE WHEN restock_on IS NOT NULL THEN GREATEST(released_on, restock_on) END FROM products WHERE id = @id",
            ("id", productId)).ListAsync(r => r.Date(0))).Single());

    public Task<List<string>> AuditLogAsync() => db.WithConnectionAsync(c =>
        c.Command("SELECT message FROM audit_log ORDER BY id").ListAsync(r => r.GetString(0)));

    public Task<int> OrderCountAsync() => db.WithConnectionAsync(async c =>
        Convert.ToInt32(await c.Command("SELECT COUNT(*) FROM orders").ScalarAsync()));
}
