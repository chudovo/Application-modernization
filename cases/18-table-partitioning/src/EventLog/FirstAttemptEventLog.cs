using Npgsql;

namespace EventLog;

/// <summary>
/// The first attempt: the statements from <see cref="HeapEventLog"/> with the smallest changes that make them run on
/// database/first-attempt.sql. Every statement is valid. Kept in the repository to be measured, not to be used.
/// </summary>
public sealed class FirstAttemptEventLog(NpgsqlDataSource db) : EventLogBase(db), IEventLog
{
    public string Name => "first attempt";

    public const string GetSql = HeapEventLog.GetSql;

    public async Task<long> AppendAsync(Guid key, DateTime occurredAt, int accountId, string kind, long amountCents) =>
        await ScalarIdAsync(
            // ON CONFLICT (event_key) is refused: there is no unique constraint on event_key alone any more.
            """
            INSERT INTO events (event_key, occurred_at, account_id, kind, amount_cents) VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (event_key, occurred_at) DO NOTHING RETURNING id
            """, key, occurredAt, accountId, kind, amountCents)
        ?? (await ScalarIdAsync("SELECT id FROM events WHERE event_key = $1 AND occurred_at = $2", key, occurredAt))!.Value;

    public Task<Event?> GetAsync(long id) => GetAsync(GetSql, id);

    public async Task CorrectTimeAsync(long id, DateTime occurredAt)
    {
        await using var command = Db.CreateCommand("UPDATE events SET occurred_at = $2 WHERE id = $1");
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(occurredAt);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<long> PurgeBeforeAsync(DateTime cutoff)
    {
        long removed = 0;
        foreach (var partition in await Partitions.ListAsync(Db))
        {
            if (partition.To > cutoff) continue;
            removed += (long)(await Db.CreateCommand($"SELECT count(*) FROM {partition.Name}").ExecuteScalarAsync())!;
            await Db.CreateCommand($"DROP TABLE {partition.Name}").ExecuteNonQueryAsync();
        }
        await using var command = Db.CreateCommand("DELETE FROM events WHERE occurred_at < $1");
        command.Parameters.AddWithValue(cutoff);
        return removed + await command.ExecuteNonQueryAsync();
    }
}
