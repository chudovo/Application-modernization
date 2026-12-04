using System.Diagnostics;
using Npgsql;
using Xunit;
using Xunit.Abstractions;
using static EventLog.Tests.Behaviour;

namespace EventLog.Tests;

/// <summary>What PostgreSQL refuses, what it accepts without a word, and what the behaviour checks cannot see.</summary>
public class PitfallTests(ITestOutputHelper output)
{
    [Fact]
    public async Task A_unique_key_without_the_partition_column_is_refused()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Contracted);

        var unique = await database.ErrorOfAsync("ALTER TABLE events ADD CONSTRAINT uq_events_key UNIQUE (event_key)");
        var reference = await database.ErrorOfAsync("ALTER TABLE event_notes ADD FOREIGN KEY (event_id) REFERENCES events (id)");
        output.WriteLine($"PITFALL unique (event_key): {unique}");
        output.WriteLine($"PITFALL foreign key to events (id): {reference}");

        Assert.Contains("must include all partitioning columns", unique);
        Assert.Contains("no unique constraint matching given keys", reference);
    }

    [Fact]
    public async Task The_first_attempt_stores_one_event_once_per_timestamp()
    {
        await using var database = await TestDatabase.FirstAttemptAsync();
        var (log, key) = (database.FirstAttempt, Guid.NewGuid());

        var first = await log.AppendAsync(key, Utc(2026, 11, 30, 23), 7, "payment", 5000);
        var retry = await log.AppendAsync(key, Utc(2026, 12, 1), 7, "payment", 5000);
        var stored = await database.ScalarAsync<long>($"SELECT count(*) FROM events WHERE event_key = '{key}'");
        output.WriteLine($"PITFALL first attempt, one key sent twice with two timestamps: ids {first} and {retry}, {stored} rows");

        Assert.NotEqual(first, retry);
        Assert.Equal(2, stored);
    }

    [Fact]
    public async Task The_first_attempt_leaves_the_notes_of_removed_events_behind()
    {
        async Task<long> NotesLeftAsync(TestDatabase database, IEventLog log)
        {
            for (var day = 1; day <= 20; day++)
                await log.AddNoteAsync(await log.AppendAsync(Guid.NewGuid(), Utc(2025, 2, day), 7, "payment", 100), "to be removed");
            await log.PurgeBeforeAsync(Utc(2025, 3, 1));
            return await database.ScalarAsync<long>("SELECT count(*) FROM event_notes n WHERE NOT EXISTS (SELECT 1 FROM events e WHERE e.id = n.event_id)");
        }

        await using var first = await TestDatabase.FirstAttemptAsync();
        await using var finished = await TestDatabase.CreateAsync(Schema.Contracted);
        var (orphansFirst, orphansFinished) = (await NotesLeftAsync(first, first.FirstAttempt), await NotesLeftAsync(finished, finished.After));
        output.WriteLine($"PITFALL notes without an event after retention: first attempt {orphansFirst}, finished {orphansFinished}");

        Assert.Equal(20, orphansFirst);
        Assert.Equal(0, orphansFinished);
    }

    [Fact]
    public async Task A_row_in_the_default_partition_blocks_the_partition_for_its_month()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Contracted);
        var log = database.After;

        // The job that adds partitions did not run in time, and March 2027 arrives.
        var id = await log.AppendAsync(Guid.NewGuid(), Utc(2027, 3, 5), 7, "payment", 100);
        Assert.Equal("events_default", await database.ScalarAsync<string>($"SELECT tableoid::regclass::text FROM events WHERE id = {id}"));

        var plain = await database.ErrorOfAsync(
            "CREATE TABLE events_2027_03 PARTITION OF events FOR VALUES FROM ('2027-03-01 00:00:00+00') TO ('2027-04-01 00:00:00+00')");
        output.WriteLine($"PITFALL create partition for a month that is already in the default partition: {plain}");
        Assert.Contains("would be violated by some row", plain);

        // The maintenance job moves the rows in the same transaction that attaches the partition.
        Assert.Equal(2, await Partitions.EnsureMonthsAsync(database.Db, Partitions.Month(2027, 2), Partitions.Month(2027, 3), TimeSpan.FromSeconds(2)));
        Assert.Equal("events_2027_03", await database.ScalarAsync<string>($"SELECT tableoid::regclass::text FROM events WHERE id = {id}"));
        Assert.Equal(Utc(2027, 3, 5), (await log.GetAsync(id))!.OccurredAt);
        Assert.Equal(0, await Partitions.EnsureMonthsAsync(database.Db, Partitions.Month(2027, 2), Partitions.Month(2027, 3), TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Adding_a_partition_gives_up_instead_of_queueing_behind_a_long_report()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Contracted);
        var log = database.After;

        // A report has read one month, and its transaction stays open.
        await using var report = await database.Db.OpenConnectionAsync();
        await using var transaction = await report.BeginTransactionAsync();
        await new NpgsqlCommand("SELECT count(*) FROM events WHERE occurred_at >= '2026-12-01'", report).ExecuteScalarAsync();

        var clock = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            Partitions.EnsureMonthsAsync(database.Db, Partitions.Month(2027, 2), Partitions.Month(2027, 2), TimeSpan.FromMilliseconds(300)));
        output.WriteLine($"PITFALL add a partition while a report is open: {error.MessageText} after {clock.ElapsedMilliseconds} ms");
        Assert.Equal(PostgresErrorCodes.LockNotAvailable, error.SqlState);
        Assert.InRange(clock.ElapsedMilliseconds, 200, 3_000);

        // Nothing is left half done, and the application was never behind the attempt in a queue.
        Assert.Equal(0, await database.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'events_2027_02'"));
        await log.AppendAsync(Guid.NewGuid(), Utc(2026, 12, 4), 7, "payment", 100);

        await transaction.CommitAsync();
        Assert.Equal(1, await Partitions.EnsureMonthsAsync(database.Db, Partitions.Month(2027, 2), Partitions.Month(2027, 2), TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task Without_a_timeout_the_same_statement_makes_new_events_wait()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Contracted);
        var log = database.After;

        await using var report = await database.Db.OpenConnectionAsync();
        await using var transaction = await report.BeginTransactionAsync();
        await new NpgsqlCommand("SELECT count(*) FROM events", report).ExecuteScalarAsync();

        // The textbook statement, no timeout. It waits for the report, and everything else waits for it.
        var create = database.ExecuteAsync(
            "CREATE TABLE events_2027_02 PARTITION OF events FOR VALUES FROM ('2027-02-01 00:00:00+00') TO ('2027-03-01 00:00:00+00')");
        await Task.Delay(300);

        var append = log.AppendAsync(Guid.NewGuid(), Utc(2026, 12, 4), 7, "payment", 100);
        var finishedInTime = await Task.WhenAny(append, Task.Delay(1_500)) == append;
        output.WriteLine($"PITFALL create partition without a timeout behind a report: a new event stored within 1.5 s: {finishedInTime}");
        Assert.False(finishedInTime);

        await transaction.CommitAsync();
        await create;
        await append;
    }

    [Fact]
    public async Task Attaching_with_the_lighter_lock_fails_an_insert_and_hides_rows_from_a_reader()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Contracted);
        var log = database.After;
        for (var day = 1; day <= 5; day++) await log.AppendAsync(Guid.NewGuid(), Utc(2027, 2, day), 7, "payment", 100);   // in the default partition

        Task<long> insert;
        Task<IReadOnlyList<Event>> read;
        await using (var maintenance = await database.Db.OpenConnectionAsync())
        await using (var transaction = await maintenance.BeginTransactionAsync())
        {
            // The partition for February 2027 is attached with the lighter lock, the five rows moved into it.
            await Partitions.AttachOnlyAsync(maintenance, Partitions.Month(2027, 2));

            // Meanwhile one more event of that month arrives, and somebody lists the account.
            insert = log.AppendAsync(Guid.NewGuid(), Utc(2027, 2, 20), 8, "payment", 100);
            read = log.ListAsync(7, Utc(2000, 1, 1), Utc(2100, 1, 1));
            await Task.Delay(500);
            Assert.False(insert.IsCompleted || read.IsCompleted);
            await transaction.CommitAsync();
        }

        var error = await Assert.ThrowsAsync<PostgresException>(() => insert);
        var seen = (await read).Count;
        output.WriteLine($"PITFALL lighter lock, insert during the attach: {error.MessageText}");
        output.WriteLine($"PITFALL lighter lock, list during the attach: {seen} of 5 events; asked again: {(await log.ListAsync(7, Utc(2000, 1, 1), Utc(2100, 1, 1))).Count} of 5");
        Assert.Contains("violates partition constraint", error.MessageText);
        Assert.Equal(0, seen);
    }

    [Fact]
    public async Task Adding_a_partition_under_the_full_lock_makes_both_wait_and_then_answer_correctly()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Contracted);
        var log = database.After;
        for (var day = 1; day <= 5; day++) await log.AppendAsync(Guid.NewGuid(), Utc(2027, 2, day), 7, "payment", 100);

        // A report keeps the maintenance job waiting for its lock, which gives the insert and the list time to queue behind it.
        await using var report = await database.Db.OpenConnectionAsync();
        await using var transaction = await report.BeginTransactionAsync();
        await new NpgsqlCommand("SELECT count(*) FROM events WHERE occurred_at >= '2026-12-01'", report).ExecuteScalarAsync();

        var maintenance = Partitions.EnsureMonthsAsync(database.Db, Partitions.Month(2027, 2), Partitions.Month(2027, 2), TimeSpan.FromSeconds(5));
        await Task.Delay(300);
        var insert = log.AppendAsync(Guid.NewGuid(), Utc(2027, 2, 20), 7, "payment", 100);
        var read = log.ListAsync(7, Utc(2000, 1, 1), Utc(2100, 1, 1));
        await Task.Delay(300);
        Assert.False(maintenance.IsCompleted || insert.IsCompleted || read.IsCompleted);
        await transaction.CommitAsync();

        Assert.Equal(1, await maintenance);
        var id = await insert;
        var seen = (await read).Count;
        output.WriteLine($"PITFALL full lock, insert and list during the move: insert stored in {await database.ScalarAsync<string>($"SELECT tableoid::regclass::text FROM events WHERE id = {id}")}, list saw {seen} events");
        Assert.InRange(seen, 5, 6);   // five, or six if the insert got in first; never fewer
        Assert.Equal("events_2027_02", await database.ScalarAsync<string>($"SELECT tableoid::regclass::text FROM events WHERE id = {id}"));
    }

    [Fact]
    public async Task Detaching_concurrently_is_not_available_next_to_a_default_partition()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Contracted);
        var error = await database.ErrorOfAsync("ALTER TABLE events DETACH PARTITION events_2025_03 CONCURRENTLY");
        output.WriteLine($"PITFALL detach concurrently: {error}");
        Assert.Contains("default partition", error);
    }

    [Fact]
    public async Task Old_and_new_release_storing_the_same_events_at_the_same_time_store_each_once()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Expanded);
        var keys = Enumerable.Range(0, 300).Select(_ => Guid.NewGuid()).ToArray();

        async Task<long[]> SendAllAsync(IEventLog log, bool reversed)
        {
            var ids = new long[keys.Length];
            await Parallel.ForEachAsync(Enumerable.Range(0, keys.Length), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (i, _) =>
            {
                var n = reversed ? keys.Length - 1 - i : i;
                ids[n] = await log.AppendAsync(keys[n], Utc(2026, 12, 4), 7, "payment", 100);
            });
            return ids;
        }

        var results = await Task.WhenAll(SendAllAsync(database.Before, false), SendAllAsync(database.After, true),
                                         SendAllAsync(database.Before, true), SendAllAsync(database.After, false));

        var stored = await database.ScalarAsync<long>("SELECT count(*) FROM events WHERE account_id = 7");
        output.WriteLine($"PITFALL {keys.Length} events sent 4 times by two releases at once: {stored} stored");
        Assert.Equal(keys.Length, stored);
        Assert.All(results, ids => Assert.Equal(results[0], ids));
        Assert.Equal(0, await new Backfill(database.Db).RefDifferencesAsync());
    }

    [Fact]
    public async Task The_gate_before_the_swap_notices_one_changed_amount_and_one_missing_row()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Building);
        var backfill = new Backfill(database.Db);
        Assert.Equal(0, await backfill.DifferencesAsync());

        await database.ExecuteAsync("UPDATE events_new SET amount_cents = amount_cents + 1 WHERE event_key = '00000000-0000-0000-0000-000000000004'");
        Assert.Equal(2, await backfill.DifferencesAsync());   // the row as it is in each table

        await database.ExecuteAsync("DELETE FROM events_new WHERE event_key = '00000000-0000-0000-0000-000000000005'");
        Assert.Equal(3, await backfill.DifferencesAsync());
    }

    [Fact]
    public async Task The_copy_can_be_stopped_and_started_again()
    {
        await using var database = await TestDatabase.CreateAsync(Schema.Building);
        var backfill = new Backfill(database.Db);

        await database.ExecuteAsync("DELETE FROM events_new WHERE occurred_at < '2026-01-01'");   // as if the copy had stopped half way
        Assert.Equal(4, await backfill.DifferencesAsync());
        Assert.Equal(4, await backfill.RowsAsync(batchSize: 2));
        Assert.Equal(0, await backfill.RowsAsync(batchSize: 2));
        Assert.Equal(0, await backfill.DifferencesAsync());
    }
}
