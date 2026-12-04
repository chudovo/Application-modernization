using System.Diagnostics;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;
using static EventLog.Tests.Behaviour;

namespace EventLog.Tests;

/// <summary>
/// The three versions with the same 600 000 events, 25 000 a month for 2025 and 2026. What is counted comes from
/// PostgreSQL itself (pages read, bytes of write-ahead log, bytes on disk); times depend on the machine.
/// </summary>
public class MeasurementTests(ITestOutputHelper output)
{
    private const int Months = 24, PerMonth = 25_000;

    public static IEnumerable<object[]> Versions() => [["before"], ["first attempt"], ["after"]];

    [Theory, MemberData(nameof(Versions))]
    public async Task Measure(string version)
    {
        await using var database = version == "first attempt" ? await TestDatabase.FirstAttemptAsync() : await TestDatabase.CreateAsync(version == "before" ? Schema.Before : Schema.Contracted);
        var log = version switch { "before" => database.Before, "after" => database.After, _ => database.FirstAttempt };
        var getSql = version switch { "before" => HeapEventLog.GetSql, "after" => PartitionedEventLog.GetSql, _ => FirstAttemptEventLog.GetSql };
        if (version == "after") await Partitions.EnsureMonthsAsync(database.Db, Partitions.Month(2025, 1), TestDatabase.LastMonth, TimeSpan.FromSeconds(2));
        void Line(string what, string value) => output.WriteLine($"MEASURE {version,-13} | {what,-44} | {value}");

        // The same rows for every version, in the order of their time, as an application would have appended them.
        await database.ExecuteAsync("TRUNCATE event_notes, events" + (version == "after" ? ", event_refs" : ""));
        await database.ExecuteAsync(
            $"""
            INSERT INTO events (event_key, occurred_at, account_id, kind, amount_cents, payload)
            SELECT md5('event ' || n)::uuid,
                   TIMESTAMPTZ '2025-01-01 00:00:00+00' + make_interval(months => n / {PerMonth}) + (n % {PerMonth}) * interval '100 seconds',
                   n % 500, CASE WHEN n % 10 = 0 THEN 'refund' ELSE 'payment' END, 100 + n % 9000,
                   jsonb_build_object('source', 'import', 'reference', md5('reference ' || n), 'memo', md5('a ' || n) || md5('b ' || n) || md5('c ' || n))
            FROM generate_series(0, {Months * PerMonth - 1}) AS n
            """);
        if (version == "after") await database.ExecuteAsync("INSERT INTO event_refs (id, event_key, occurred_at) SELECT id, event_key, occurred_at FROM events");
        await database.ExecuteAsync("VACUUM (ANALYZE)");
        await database.ExecuteAsync("CHECKPOINT");

        Line("rows", $"{await database.ScalarAsync<long>("SELECT count(*) FROM events")}");
        Line("size on disk with indexes", Megabytes(await SizeAsync(database)));

        // 1. A report over one month.
        var report = await ExplainAsync(database, "SELECT kind, count(*), sum(amount_cents) FROM events WHERE occurred_at >= '2026-03-01 00:00:00+00' AND occurred_at < '2026-04-01 00:00:00+00' GROUP BY kind");
        Line("report over one month", $"{report.Pages} pages read, {report.Milliseconds:0.0} ms");

        // 2. One account's events in one month.
        var list = await ExplainAsync(database, "SELECT id, occurred_at, amount_cents FROM events WHERE account_id = 42 AND occurred_at >= '2026-03-01 00:00:00+00' AND occurred_at < '2026-04-01 00:00:00+00' ORDER BY occurred_at, id");
        Line("one account, one month", $"{list.Pages} pages read, {list.Milliseconds:0.00} ms");

        // 3. One event by id, with the statement the version really uses.
        var id = await database.ScalarAsync<long>("SELECT id FROM events WHERE event_key = md5('event 333333')::uuid");
        var get = await ExplainAsync(database, getSql.Replace("$1", id.ToString()));
        Line("one event by id", $"{get.Pages} pages read, {get.PartitionsSearched} {(version == "before" ? "table" : "partitions")} searched, {get.Milliseconds:0.00} ms");

        // 4. One account's events over all time: a question without the partition column.
        var history = await ExplainAsync(database, "SELECT count(*), sum(amount_cents) FROM events WHERE account_id = 42");
        Line("one account, all time", $"{history.Pages} pages read, {history.Milliseconds:0.00} ms");

        // 5. Storing 2 000 new events through the version's own code.
        await database.ExecuteAsync("CHECKPOINT");
        var (mark, clock) = (await LsnAsync(database), Stopwatch.StartNew());
        for (var n = 0; n < 2_000; n++) await log.AppendAsync(Guid.NewGuid(), Utc(2026, 12, 4).AddSeconds(n), n % 500, "payment", 100);
        var elapsed = clock.ElapsedMilliseconds;
        var wal = await WalSinceAsync(database, mark);
        Line("storing 2 000 events", $"{wal.Records / 2_000} bytes of WAL records per event, {elapsed} ms");

        // 6. Retention: the six oldest months, 150 000 events.
        await database.ExecuteAsync("CHECKPOINT");
        var sizeBefore = await SizeAsync(database);
        (mark, clock) = (await LsnAsync(database), Stopwatch.StartNew());
        if (log is PartitionedEventLog partitioned)
        {
            var dropped = await partitioned.DropWholeMonthsBeforeAsync(Utc(2025, 7, 1));
            Line($"retention, dropping {dropped} partitions", $"{clock.ElapsedMilliseconds} ms, {Megabytes(await SizeAsync(database))} on disk afterwards");
        }
        var removed = await log.PurgeBeforeAsync(Utc(2025, 7, 1));
        elapsed = clock.ElapsedMilliseconds;
        wal = await WalSinceAsync(database, mark);
        Line($"retention, {removed} events removed", $"{elapsed} ms, WAL: {Megabytes(wal.Records)} of records and {Megabytes(wal.PageImages)} of page images");
        Line("size on disk after retention", $"{Megabytes(await SizeAsync(database))} (was {Megabytes(sizeBefore)})");
        await database.ExecuteAsync("VACUUM");
        Line("size on disk after retention and VACUUM", Megabytes(await SizeAsync(database)));

        Assert.Equal(6L * PerMonth, removed);
        Assert.Equal((Months - 6L) * PerMonth + 2_000, await database.ScalarAsync<long>("SELECT count(*) FROM events"));
        Assert.Equal(version == "before" ? 1 : version == "after" ? 1 : Months + 1, get.PartitionsSearched);
    }

    private static string Megabytes(long bytes) => $"{bytes / 1024.0 / 1024.0:0.0} MB";

    private static Task<string> LsnAsync(TestDatabase database) => database.ScalarAsync<string>("SELECT pg_current_wal_flush_lsn()::text");

    /// <summary>Write-ahead log since the mark, split by pg_walinspect into the records themselves and full page images.</summary>
    private static async Task<(long Records, long PageImages)> WalSinceAsync(TestDatabase database, string mark)
    {
        await database.ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pg_walinspect");
        await using var reader = await database.Db.CreateCommand(
            $"SELECT COALESCE(sum(record_size), 0)::bigint, COALESCE(sum(fpi_size), 0)::bigint FROM pg_get_wal_stats('{mark}', pg_current_wal_flush_lsn())").ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    /// <summary>Tables, indexes and TOAST of events (every partition) and of event_refs where it exists.</summary>
    private static Task<long> SizeAsync(TestDatabase database) => database.ScalarAsync<long>(
        """
        SELECT COALESCE(sum(pg_total_relation_size(c.oid)), 0)::bigint FROM pg_class c
        WHERE c.relkind = 'r' AND c.relnamespace = 'public'::regnamespace AND (c.relname LIKE 'events%' OR c.relname = 'event_refs')
        """);

    private sealed record Explained(long Pages, double Milliseconds, int PartitionsSearched);

    /// <summary>Runs the statement five times and reports the fastest run: pages touched, time, and how many tables were really opened.</summary>
    private static async Task<Explained> ExplainAsync(TestDatabase database, string sql)
    {
        Explained? best = null;
        for (var run = 0; run < 5; run++)
        {
            using var document = JsonDocument.Parse(await database.ScalarAsync<string>("EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + sql));
            var root = document.RootElement[0];
            var plan = root.GetProperty("Plan");
            var searched = 0;
            void Walk(JsonElement node)
            {
                if (node.TryGetProperty("Relation Name", out var relation) && relation.GetString()!.StartsWith("events") && node.GetProperty("Actual Loops").GetInt32() > 0) searched++;
                if (node.TryGetProperty("Plans", out var children)) foreach (var child in children.EnumerateArray()) Walk(child);
            }
            Walk(plan);
            var result = new Explained(plan.GetProperty("Shared Hit Blocks").GetInt64() + plan.GetProperty("Shared Read Blocks").GetInt64(), root.GetProperty("Execution Time").GetDouble(), searched);
            if (best is null || result.Milliseconds < best.Milliseconds) best = result;
        }
        return best!;
    }
}
