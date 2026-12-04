using System.Collections.Concurrent;
using Xunit;
using Xunit.Abstractions;

namespace EventLog.Tests;

/// <summary>The whole migration, start to finish, while the application is in use.</summary>
public class RolloutTests(ITestOutputHelper output)
{
    [Fact]
    public async Task The_table_is_partitioned_under_load_without_a_failed_operation_or_a_lost_event()
    {
        await using var database = await TestDatabase.CreateAsync();

        // What is deployed right now. A rolling deployment replaces one instance at a time, so two releases overlap.
        IEventLog[] deployed = [database.Before, database.Before];
        void Deploy(params IEventLog[] releases) => Volatile.Write(ref deployed, releases);

        var failures = new ConcurrentBag<string>();
        var operations = 0;
        using var stop = new CancellationTokenSource();

        // Eight clients. Each has its own account and keeps its own books of what the table must contain.
        var clients = Enumerable.Range(0, 8).Select(n => Task.Run(async () =>
        {
            var account = 1000 + n;
            var random = new Random(n);
            var books = new Dictionary<long, (Guid Key, DateTime At, long Cents)>();
            DateTime AnyTime() => Partitions.Month(2025, 1).AddMinutes(random.Next(0, 30 * 30 * 24 * 60));   // January 2025 to June 2027
            while (!stop.IsCancellationRequested)
            {
                var instances = Volatile.Read(ref deployed);
                var log = instances[random.Next(instances.Length)];
                try
                {
                    var known = books.Count == 0 ? default : books.ElementAt(random.Next(books.Count));
                    switch (books.Count == 0 ? 0 : random.Next(10))
                    {
                        case < 5:   // a new event
                            var (key, at, cents) = (Guid.NewGuid(), AnyTime(), random.Next(1, 100_000));
                            books[await log.AppendAsync(key, at, account, "payment", cents)] = (key, at, cents);
                            break;
                        case < 7:   // a retry of a known event, stamped later
                            var id = await log.AppendAsync(known.Value.Key, known.Value.At.AddSeconds(random.Next(0, 90_000)), account, "payment", known.Value.Cents);
                            if (id != known.Key) failures.Add($"{log.Name}: retry of event {known.Key} stored as {id}");
                            break;
                        case < 8:   // a corrected time, often in another month
                            var corrected = AnyTime();
                            await log.CorrectTimeAsync(known.Key, corrected);
                            books[known.Key] = known.Value with { At = corrected };
                            break;
                        case < 9:   // a lookup by id
                            var read = await log.GetAsync(known.Key);
                            if (read is null || read.OccurredAt != known.Value.At || read.AmountCents != known.Value.Cents)
                                failures.Add($"{log.Name}: event {known.Key} read as {read?.OccurredAt:s} {read?.AmountCents}");
                            break;
                        default:    // the account's whole history
                            var listed = await log.ListAsync(account, Partitions.Month(2000, 1), Partitions.Month(2100, 1));
                            if (listed.Count != books.Count || listed.Sum(e => e.AmountCents) != books.Values.Sum(b => b.Cents))
                                failures.Add($"{log.Name}: account {account} lists {listed.Count} events, expected {books.Count}");
                            break;
                    }
                }
                catch (Exception e)
                {
                    failures.Add($"{log.Name}: {e.Message.Split('\n')[0]}");
                }
                Interlocked.Increment(ref operations);
            }
            return (account, books);
        })).ToArray();

        async Task Phase(string name, Func<Task> action)
        {
            var before = Volatile.Read(ref operations);
            await action();
            await Task.Delay(300);   // let the clients work in the new situation for a moment
            output.WriteLine($"ROLLOUT {name}: {Volatile.Read(ref operations) - before} operations, {failures.Count} failures so far");
        }

        var migrator = new Migrator(database.Db);
        var backfill = new Backfill(database.Db);
        var lockTimeout = TimeSpan.FromMilliseconds(500);
        Task Step(string file) => migrator.RunAsync(TestDatabase.Sql(file), lockTimeout);

        await Phase("old release only, one table", () => Task.CompletedTask);
        await Phase("step 1 expand: event_refs and its trigger", () => Step("steps/1-expand.sql"));
        await Phase("step 1 copy into event_refs, small batches", async () => output.WriteLine($"ROLLOUT   {await backfill.RefsAsync(batchSize: 50)} entries copied"));
        Assert.Equal(0, await backfill.RefDifferencesAsync());   // the gate before notes point at event_refs
        await Phase("step 2 notes reference event_refs", async () => { foreach (var step in TestDatabase.NotesSteps) await Step(step); });
        await Phase("deploy: old and new release side by side", () => { Deploy(database.Before, database.After); return Task.CompletedTask; });
        await Phase("deploy: new release only", () => { Deploy(database.After, database.After); return Task.CompletedTask; });
        await Phase("step 3 build: partitioned table with its monthly partitions, then the mirror trigger", async () =>
        {
            await Step("steps/3a-build.sql");
            await Partitions.EnsureMonthsAsync(database.Db, Partitions.Month(2025, 1), TestDatabase.LastMonth, lockTimeout, parent: "events_new");
            await Step("steps/3b-mirror.sql");
        });
        await Phase("step 3 copy the rows, small batches", async () => output.WriteLine($"ROLLOUT   {await backfill.RowsAsync(batchSize: 50)} rows copied"));
        Assert.Equal(0, await backfill.DifferencesAsync());      // the gate before the swap, taken while the clients write
        await Phase("step 4 swap", () => Step("steps/4-swap.sql"));
        await Phase("step 5 contract: drop the old table", () => Step("steps/5-contract.sql"));
        await Phase("maintenance: partitions for February to April 2027, rows leave the default partition", async () =>
            output.WriteLine($"ROLLOUT   {await Partitions.EnsureMonthsAsync(database.Db, Partitions.Month(2027, 2), Partitions.Month(2027, 4), lockTimeout)} partitions added"));

        stop.Cancel();
        var all = await Task.WhenAll(clients);
        output.WriteLine($"ROLLOUT total: {operations} operations, {failures.Count} failures, {all.Sum(c => c.books.Count)} events, schema steps needed {migrator.Attempts} attempts for 8 transactions");
        foreach (var failure in failures.Take(10)) output.WriteLine("ROLLOUT   " + failure);

        Assert.Empty(failures);
        Assert.True(operations > 500, $"only {operations} operations ran");

        // At the end the table agrees with every client's own books, event by event.
        var final = database.After;
        foreach (var (account, books) in all)
        {
            var listed = await final.ListAsync(account, Partitions.Month(2000, 1), Partitions.Month(2100, 1));
            Assert.Equal(books.OrderBy(b => b.Key).Select(b => (b.Key, b.Value.At, b.Value.Cents)), listed.OrderBy(e => e.Id).Select(e => (e.Id, e.OccurredAt, e.AmountCents)));
        }

        // The table is partitioned, every row is where its time says, and event_refs has exactly one entry per event.
        Assert.Equal("p", await database.ScalarAsync<string>("SELECT relkind::text FROM pg_class WHERE relname = 'events'"));
        Assert.Equal(0, await database.ScalarAsync<long>(
            "SELECT count(*) FROM events WHERE tableoid::regclass::text <> 'events_' || to_char(occurred_at AT TIME ZONE 'UTC', 'YYYY_MM') AND occurred_at < '2027-05-01'"));
        Assert.Equal(0, await backfill.RefDifferencesAsync());
        Assert.Equal(6 + all.Sum(c => c.books.Count), await database.ScalarAsync<long>("SELECT count(*) FROM events"));
        output.WriteLine($"ROLLOUT rows in the default partition at the end: {await database.ScalarAsync<long>("SELECT count(*) FROM events_default")}");
    }
}
