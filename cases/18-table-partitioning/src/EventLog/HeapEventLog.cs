using Npgsql;

namespace EventLog;

/// <summary>Before: one table. The primary key and the unique key do the work.</summary>
public sealed class HeapEventLog(NpgsqlDataSource db) : EventLogBase(db), IEventLog
{
    public string Name => "before";

    public const string GetSql = $"SELECT {Columns} FROM events WHERE id = $1";

    public async Task<long> AppendAsync(Guid key, DateTime occurredAt, int accountId, string kind, long amountCents) =>
        await ScalarIdAsync(
            """
            INSERT INTO events (event_key, occurred_at, account_id, kind, amount_cents) VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (event_key) DO NOTHING RETURNING id
            """, key, occurredAt, accountId, kind, amountCents)
        ?? (await ScalarIdAsync("SELECT id FROM events WHERE event_key = $1", key))!.Value;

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
        // Notes go with their events through ON DELETE CASCADE.
        await using var command = Db.CreateCommand("DELETE FROM events WHERE occurred_at < $1");
        command.Parameters.AddWithValue(cutoff);
        return await command.ExecuteNonQueryAsync();
    }
}
