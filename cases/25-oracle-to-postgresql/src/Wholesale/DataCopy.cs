using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Wholesale;

/// <summary>Copies the rows of every table and the position of every sequence from Oracle to PostgreSQL, and proves that the rows arrived.</summary>
public class DataCopy(Database source, Database target)
{
    private static readonly (string Table, string Columns, string Key)[] Tables =
    [
        ("customers", "id, title, first_name, last_name, iban, credit_limit", "id"),
        ("products", "id, sku, variant, name, unit_price, pack_size, released_on, restock_on", "id"),
        ("discount_codes", "code, percent", "code"),
        ("orders", "id, customer_id, placed_at, shipped_at, note, discount_code, discount_percent", "id"),
        ("order_lines", "order_id, line_no, product_id, quantity, unit_price", "order_id, line_no"),
        ("audit_log", "id, at, message", "id"),
    ];

    public async Task<long> RunAsync()
    {
        long copied = 0;
        await using var from = await source.OpenAsync();
        await using var to = await target.OpenAsync();
        foreach (var (table, columns, key) in Tables)
        {
            var rows = await from.Command($"SELECT {columns} FROM {table} ORDER BY {key}").ListAsync(r =>
            {
                var values = new object[r.FieldCount];
                r.GetValues(values);
                return values;
            });
            var placeholders = string.Join(", ", Enumerable.Range(0, columns.Split(',').Length).Select(i => "@p" + i));
            foreach (var row in rows)
            {
                await to.Command($"INSERT INTO {table} ({columns}) VALUES ({placeholders})",
                    row.Select((value, i) => ("p" + i, (object?)value)).ToArray()).RunAsync();
                copied++;
            }
        }

        // A sequence is not data in a table, and nothing copies it unless somebody thinks of it. LAST_NUMBER is the
        // first value Oracle has not handed out or cached, so ids after the move are above every id before it.
        var sequences = await from.Command("SELECT sequence_name, last_number FROM user_sequences")
            .ListAsync(r => (Name: r.GetString(0).ToLowerInvariant(), Next: Convert.ToInt64(r.GetValue(1))));
        foreach (var (name, next) in sequences)
            await to.Command("SELECT setval(@name::regclass, @next, false)", ("name", name), ("next", next)).ScalarAsync();
        return copied;
    }

    /// <summary>Row count and a checksum over every value of every row, for each table on both sides.</summary>
    public async Task<List<(string Table, long SourceRows, long TargetRows, bool Same)>> VerifyAsync()
    {
        var result = new List<(string, long, long, bool)>();
        foreach (var (table, columns, key) in Tables)
        {
            var (sourceRows, sourceHash) = await FingerprintAsync(source, table, columns, key);
            var (targetRows, targetHash) = await FingerprintAsync(target, table, columns, key);
            result.Add((table, sourceRows, targetRows, sourceHash == targetHash));
        }
        return result;
    }

    private static async Task<(long Rows, string Hash)> FingerprintAsync(Database db, string table, string columns, string key)
    {
        await using var connection = await db.OpenAsync();
        await using var command = connection.Command($"SELECT {columns} FROM {table} ORDER BY {key}");
        await using var reader = await command.ExecuteReaderAsync();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long rows = 0;
        while (await reader.ReadAsync())
        {
            rows++;
            for (var i = 0; i < reader.FieldCount; i++) hash.AppendData(Encoding.UTF8.GetBytes(Normalize(reader.GetValue(i)) + "\u001f"));
            hash.AppendData("\u001e"u8);
        }
        return (rows, Convert.ToHexString(hash.GetHashAndReset()));
    }

    /// <summary>The same value has to give the same text whichever driver read it: NUMBER and integer, DATE and timestamp.</summary>
    private static string Normalize(object value) => value switch
    {
        DBNull => "\u0000",
        DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " 00:00:00",
        DateTime moment => moment.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        string text => text,
        double number => ((decimal)number).ToString("0.##########", CultureInfo.InvariantCulture),
        IConvertible number => Convert.ToDecimal(number, CultureInfo.InvariantCulture).ToString("0.##########", CultureInfo.InvariantCulture),
        _ => throw new NotSupportedException(value.GetType().Name),
    };
}
