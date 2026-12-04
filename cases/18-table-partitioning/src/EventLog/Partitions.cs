using System.Globalization;
using Npgsql;

namespace EventLog;

public sealed record Partition(string Name, DateTime From, DateTime To);

/// <summary>Creating and dropping monthly partitions. This is the job that has to run on a schedule from now on.</summary>
public static class Partitions
{
    public static DateTime Month(int year, int month) => new(year, month, 1, 0, 0, 0, DateTimeKind.Utc);

    public static string NameOf(DateTime month) => $"events_{month:yyyy_MM}";

    /// <summary>The monthly partitions of a table, oldest first. The default partition is not in the list.</summary>
    public static async Task<IReadOnlyList<Partition>> ListAsync(NpgsqlDataSource db, string parent = "events")
    {
        await using var command = db.CreateCommand(
            "SELECT c.relname FROM pg_inherits i JOIN pg_class c ON c.oid = i.inhrelid WHERE i.inhparent = to_regclass($1) ORDER BY 1");
        command.Parameters.AddWithValue(parent);
        var partitions = new List<Partition>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var name = reader.GetString(0);
            if (!DateTime.TryParseExact(name, "'events_'yyyy_MM", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var from)) continue;
            partitions.Add(new Partition(name, from, from.AddMonths(1)));
        }
        return partitions;
    }

    /// <summary>
    /// Makes sure a partition exists for every month from first to last. Returns how many were created.
    /// Each month is its own short transaction with a lock timeout: a partition that cannot be added now is added on
    /// the next run, and nobody queues behind the attempt.
    /// </summary>
    public static async Task<int> EnsureMonthsAsync(NpgsqlDataSource db, DateTime first, DateTime last, TimeSpan lockTimeout, string parent = "events")
    {
        var existing = (await ListAsync(db, parent)).Select(p => p.Name).ToHashSet();
        var created = 0;
        for (var month = first; month <= last; month = month.AddMonths(1))
        {
            var name = NameOf(month);
            if (existing.Contains(name)) continue;

            await using var connection = await db.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await ExecuteAsync(connection, $"SET LOCAL lock_timeout = {(int)lockTimeout.TotalMilliseconds}");

            // The whole table is locked for these few statements. A lighter lock is possible (see AttachOnlyAsync),
            // and is safe only as long as no row of this month can arrive or already sits in the default partition.
            await ExecuteAsync(connection, $"LOCK TABLE {parent} IN ACCESS EXCLUSIVE MODE");
            await ExecuteAsync(connection, $"CREATE TABLE {name} (LIKE {parent} INCLUDING DEFAULTS INCLUDING CONSTRAINTS)");
            var (from, to) = (Literal(month), Literal(month.AddMonths(1)));

            // CREATE TABLE ... PARTITION OF fails when the default partition holds a row of this month, so the rows
            // move first, in the same transaction.
            await ExecuteAsync(connection,
                $"""
                WITH moved AS (DELETE FROM events_default WHERE occurred_at >= {from} AND occurred_at < {to} RETURNING *)
                INSERT INTO {name} SELECT * FROM moved
                """);
            await ExecuteAsync(connection, $"ALTER TABLE {parent} ATTACH PARTITION {name} FOR VALUES FROM ({from}) TO ({to})");
            await transaction.CommitAsync();
            created++;
        }
        return created;
    }

    /// <summary>
    /// The lighter variant, kept for the tests that show what it does under load: ATTACH PARTITION locks the parent
    /// only against other schema changes, and the default partition against everything.
    /// </summary>
    public static async Task AttachOnlyAsync(NpgsqlConnection connection, DateTime month, string parent = "events")
    {
        var (name, from, to) = (NameOf(month), Literal(month), Literal(month.AddMonths(1)));
        await ExecuteAsync(connection, $"CREATE TABLE {name} (LIKE {parent} INCLUDING DEFAULTS INCLUDING CONSTRAINTS)");
        await ExecuteAsync(connection, "LOCK TABLE events_default IN SHARE ROW EXCLUSIVE MODE");
        await ExecuteAsync(connection,
            $"""
            WITH moved AS (DELETE FROM events_default WHERE occurred_at >= {from} AND occurred_at < {to} RETURNING *)
            INSERT INTO {name} SELECT * FROM moved
            """);
        await ExecuteAsync(connection, $"ALTER TABLE {parent} ATTACH PARTITION {name} FOR VALUES FROM ({from}) TO ({to})");
    }

    public static async Task DropAsync(NpgsqlDataSource db, Partition partition, TimeSpan lockTimeout)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await ExecuteAsync(connection, $"SET LOCAL lock_timeout = {(int)lockTimeout.TotalMilliseconds}");
        await ExecuteAsync(connection, $"DROP TABLE {partition.Name}");
        await transaction.CommitAsync();
    }

    private static string Literal(DateTime month) => $"'{month:yyyy-MM-dd} 00:00:00+00'";

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync();
    }
}
