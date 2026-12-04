using Npgsql;

namespace EventLog;

/// <summary>
/// After: events is partitioned by month. What has to be unique across all months (the id and the sender's key) lives
/// in event_refs, which is not partitioned. These statements also work on the old table once event_refs exists, which
/// is what lets this release be deployed before the table is swapped.
/// </summary>
public sealed class PartitionedEventLog(NpgsqlDataSource db) : EventLogBase(db), IEventLog
{
    public string Name => "after";

    /// <summary>How long a retention run may wait for its lock before it gives up and tries again later.</summary>
    public TimeSpan LockTimeout { get; init; } = TimeSpan.FromSeconds(2);

    // The subquery is evaluated first, and PostgreSQL then opens only the partition that can hold that time.
    public const string GetSql =
        $"SELECT {Columns} FROM events WHERE id = $1 AND occurred_at = (SELECT occurred_at FROM event_refs WHERE id = $1)";

    public async Task<long> AppendAsync(Guid key, DateTime occurredAt, int accountId, string kind, long amountCents) =>
        await ScalarIdAsync(
            // One statement, so one transaction: the key is claimed in event_refs, and only the winner stores the event.
            """
            WITH claimed AS (
                INSERT INTO event_refs (id, event_key, occurred_at) VALUES (nextval('event_ids'), $1, $2)
                ON CONFLICT (event_key) DO NOTHING
                RETURNING id
            )
            INSERT INTO events (id, event_key, occurred_at, account_id, kind, amount_cents)
            SELECT id, $1, $2, $3, $4, $5 FROM claimed
            RETURNING id
            """, key, occurredAt, accountId, kind, amountCents)
        ?? (await ScalarIdAsync("SELECT id FROM event_refs WHERE event_key = $1", key))!.Value;

    public Task<Event?> GetAsync(long id) => GetAsync(GetSql, id);

    public async Task CorrectTimeAsync(long id, DateTime occurredAt)
    {
        await using var connection = await Db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        // The entry is locked first, so two corrections of one event take turns.
        await using var find = new NpgsqlCommand("SELECT occurred_at FROM event_refs WHERE id = $1 FOR UPDATE", connection);
        find.Parameters.AddWithValue(id);
        if (await find.ExecuteScalarAsync() is not DateTime previous) return;

        // With the old time in the condition only one partition is searched. When the month changes, PostgreSQL
        // moves the row to the other partition.
        await using var move = new NpgsqlCommand(
            """
            WITH moved AS (UPDATE events SET occurred_at = $2 WHERE id = $1 AND occurred_at = $3)
            UPDATE event_refs SET occurred_at = $2 WHERE id = $1
            """, connection);
        move.Parameters.AddWithValue(id);
        move.Parameters.AddWithValue(occurredAt);
        move.Parameters.AddWithValue(previous);
        await move.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    public async Task<long> PurgeBeforeAsync(DateTime cutoff)
    {
        var removed = (long)(await ScalarAsync("SELECT count(*) FROM event_refs WHERE occurred_at < $1", cutoff))!;

        // Whole months: dropping a partition removes its rows without touching them.
        await DropWholeMonthsBeforeAsync(cutoff);

        // The month the cutoff falls into, and anything old in the default partition.
        await ScalarAsync("DELETE FROM events WHERE occurred_at < $1", cutoff);

        // The entries for all of them; their notes follow through ON DELETE CASCADE.
        await ScalarAsync("DELETE FROM event_refs WHERE occurred_at < $1", cutoff);
        return removed;
    }

    /// <summary>The part of retention that frees the disk space. Returns the number of partitions dropped.</summary>
    public async Task<int> DropWholeMonthsBeforeAsync(DateTime cutoff)
    {
        var dropped = 0;
        foreach (var partition in await Partitions.ListAsync(Db))
        {
            if (partition.To > cutoff) continue;
            await Partitions.DropAsync(Db, partition, LockTimeout);
            dropped++;
        }
        return dropped;
    }

    private async Task<object?> ScalarAsync(string sql, DateTime cutoff)
    {
        await using var command = Db.CreateCommand(sql);
        command.CommandTimeout = 300;
        command.Parameters.AddWithValue(cutoff);
        return await command.ExecuteScalarAsync();
    }
}
