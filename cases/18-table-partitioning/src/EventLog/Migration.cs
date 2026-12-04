using Npgsql;

namespace EventLog;

/// <summary>Runs a schema step with a lock timeout and retries, so that it never makes the application queue.</summary>
public sealed class Migrator(NpgsqlDataSource db)
{
    public int Attempts { get; private set; }

    public async Task RunAsync(string sql, TimeSpan lockTimeout, int maxAttempts = 50)
    {
        for (var attempt = 1; ; attempt++)
        {
            Attempts++;
            await using var connection = await db.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            try
            {
                await using (var set = new NpgsqlCommand($"SET LOCAL lock_timeout = {(int)lockTimeout.TotalMilliseconds}", connection))
                    await set.ExecuteNonQueryAsync();
                await using (var step = new NpgsqlCommand(sql, connection) { CommandTimeout = 300 })
                    await step.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
                return;
            }
            catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected && attempt < maxAttempts)
            {
                await transaction.RollbackAsync();
                await Task.Delay(Random.Shared.Next(50, 250));
            }
        }
    }
}

/// <summary>The two copies of the migration, both in batches by id, both safe to stop and start again.</summary>
public sealed class Backfill(NpgsqlDataSource db)
{
    /// <summary>Step 1: an entry in event_refs for every event that was stored before the trigger existed.</summary>
    public Task<long> RefsAsync(int batchSize = 5_000) => InBatchesAsync(batchSize,
        """
        INSERT INTO event_refs (id, event_key, occurred_at)
        SELECT id, event_key, occurred_at FROM events WHERE id > $1 AND id <= $2
        FOR SHARE                         -- waits for a change in flight and then reads its result
        ON CONFLICT (id) DO NOTHING
        """);

    /// <summary>Step 3: the rows themselves, into the partitioned table.</summary>
    public Task<long> RowsAsync(int batchSize = 5_000) => InBatchesAsync(batchSize,
        """
        INSERT INTO events_new
        SELECT * FROM events WHERE id > $1 AND id <= $2
        FOR SHARE
        ON CONFLICT (id, occurred_at) DO NOTHING
        """);

    /// <summary>The gate before the swap: rows that are in one table and not, or not identically, in the other.</summary>
    public async Task<long> DifferencesAsync() => (long)(await db.CreateCommand(
        """
        SELECT count(*) FROM (
            (SELECT * FROM events EXCEPT ALL SELECT * FROM events_new)
            UNION ALL
            (SELECT * FROM events_new EXCEPT ALL SELECT * FROM events)
        ) AS difference
        """).ExecuteScalarAsync())!;

    /// <summary>The gate before step 2: events without an entry, entries without an event, entries with another time.</summary>
    public async Task<long> RefDifferencesAsync() => (long)(await db.CreateCommand(
        """
        SELECT count(*) FROM events e FULL JOIN event_refs r ON r.id = e.id
        WHERE e.id IS NULL OR r.id IS NULL OR r.event_key <> e.event_key OR r.occurred_at <> e.occurred_at
        """).ExecuteScalarAsync())!;

    private async Task<long> InBatchesAsync(int batchSize, string sql)
    {
        var last = await db.CreateCommand("SELECT COALESCE(max(id), 0) FROM events").ExecuteScalarAsync() as long? ?? 0;
        long copied = 0;
        for (long from = 0; from < last; from += batchSize)
        {
            await using var command = db.CreateCommand(sql);
            command.CommandTimeout = 300;
            command.Parameters.AddWithValue(from);
            command.Parameters.AddWithValue(from + batchSize);
            copied += await command.ExecuteNonQueryAsync();
        }
        return copied;
    }
}
