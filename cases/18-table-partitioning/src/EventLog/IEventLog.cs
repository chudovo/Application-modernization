using Npgsql;

namespace EventLog;

public sealed record Event(long Id, Guid Key, DateTime OccurredAt, int AccountId, string Kind, long AmountCents, IReadOnlyList<string> Notes);

public sealed record MonthTotal(DateTime Month, long Events, long TotalCents);

public sealed class UnknownEventException(long id) : Exception($"event {id} does not exist");

/// <summary>Everything the application does with the events table. One implementation per version of the table.</summary>
public interface IEventLog
{
    string Name { get; }

    /// <summary>Stores an event and returns its id. A repeat with a known key stores nothing and returns the first id.</summary>
    Task<long> AppendAsync(Guid key, DateTime occurredAt, int accountId, string kind, long amountCents);

    Task<Event?> GetAsync(long id);

    /// <summary>Events of an account with from &lt;= occurred_at &lt; to, oldest first.</summary>
    Task<IReadOnlyList<Event>> ListAsync(int accountId, DateTime from, DateTime to);

    Task<IReadOnlyList<MonthTotal>> MonthlyTotalsAsync(DateTime from, DateTime to);

    /// <summary>Throws <see cref="UnknownEventException"/> when the event does not exist.</summary>
    Task AddNoteAsync(long eventId, string note);

    /// <summary>The sender reported a wrong time. The event keeps its id and its notes.</summary>
    Task CorrectTimeAsync(long id, DateTime occurredAt);

    /// <summary>Retention: removes every event before the cutoff, with its notes. Returns the number of events removed.</summary>
    Task<long> PurgeBeforeAsync(DateTime cutoff);
}

/// <summary>The statements that are the same for every version of the table.</summary>
public abstract class EventLogBase(NpgsqlDataSource db)
{
    protected const string Columns = "id, event_key, occurred_at, account_id, kind, amount_cents";
    protected NpgsqlDataSource Db { get; } = db;

    public async Task<IReadOnlyList<Event>> ListAsync(int accountId, DateTime from, DateTime to)
    {
        await using var command = Db.CreateCommand(
            $"SELECT {Columns} FROM events WHERE account_id = $1 AND occurred_at >= $2 AND occurred_at < $3 ORDER BY occurred_at, id");
        command.Parameters.AddWithValue(accountId);
        command.Parameters.AddWithValue(from);
        command.Parameters.AddWithValue(to);
        var events = new List<Event>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) events.Add(Read(reader, []));
        return events;
    }

    public async Task<IReadOnlyList<MonthTotal>> MonthlyTotalsAsync(DateTime from, DateTime to)
    {
        await using var command = Db.CreateCommand(
            """
            SELECT date_trunc('month', occurred_at AT TIME ZONE 'UTC'), count(*), sum(amount_cents)::bigint
            FROM events WHERE occurred_at >= $1 AND occurred_at < $2 GROUP BY 1 ORDER BY 1
            """);
        command.Parameters.AddWithValue(from);
        command.Parameters.AddWithValue(to);
        var totals = new List<MonthTotal>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            totals.Add(new MonthTotal(DateTime.SpecifyKind(reader.GetDateTime(0), DateTimeKind.Utc), reader.GetInt64(1), reader.GetInt64(2)));
        return totals;
    }

    public async Task AddNoteAsync(long eventId, string note)
    {
        await using var command = Db.CreateCommand("INSERT INTO event_notes (event_id, note) VALUES ($1, $2)");
        command.Parameters.AddWithValue(eventId);
        command.Parameters.AddWithValue(note);
        try { await command.ExecuteNonQueryAsync(); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { throw new UnknownEventException(eventId); }
    }

    /// <summary>Runs the version's own lookup by id and adds the notes.</summary>
    protected async Task<Event?> GetAsync(string sql, long id)
    {
        await using var connection = await Db.OpenConnectionAsync();
        var notes = new List<string>();
        await using (var command = new NpgsqlCommand("SELECT note FROM event_notes WHERE event_id = $1 ORDER BY id", connection))
        {
            command.Parameters.AddWithValue(id);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) notes.Add(reader.GetString(0));
        }
        await using (var command = new NpgsqlCommand(sql, connection))
        {
            command.Parameters.AddWithValue(id);
            await using var reader = await command.ExecuteReaderAsync();
            return await reader.ReadAsync() ? Read(reader, notes) : null;
        }
    }

    protected async Task<long?> ScalarIdAsync(string sql, params object[] parameters)
    {
        await using var command = Db.CreateCommand(sql);
        foreach (var parameter in parameters) command.Parameters.AddWithValue(parameter);
        return await command.ExecuteScalarAsync() as long?;
    }

    private static Event Read(NpgsqlDataReader reader, IReadOnlyList<string> notes) => new(
        reader.GetInt64(0), reader.GetGuid(1), reader.GetDateTime(2), reader.GetInt32(3), reader.GetString(4), reader.GetInt64(5), notes);
}
