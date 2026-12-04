namespace EventLog.Tests;

/// <summary>
/// What the application does with events, as a list of named checks. The old table defines the expected answers.
/// Every check runs on a fresh database that holds the rows of database/seed.sql.
/// </summary>
public static class Behaviour
{
    private static readonly DateTime Always = Utc(2000, 1, 1), Never = Utc(2100, 1, 1);

    public static readonly (string Name, Func<IEventLog, Task> Check)[] Checks =
    [
        ("an existing event is read with its notes", async log =>
        {
            var refund = (await log.ListAsync(1, Utc(2025, 4, 1), Utc(2025, 5, 1))).Single();
            var read = await log.GetAsync(refund.Id);
            Equal("refund -500 [checked by support]", $"{read!.Kind} {read.AmountCents} [{string.Join(",", read.Notes)}]");
        }),
        ("an unknown event is not found", async log =>
        {
            Equal(null, await log.GetAsync(999_999));
        }),
        ("a new event is stored and read back", async log =>
        {
            var key = Guid.NewGuid();
            var id = await log.AppendAsync(key, Utc(2026, 12, 4, 10), 100, "payment", 2500);
            Equal(new Event(id, key, Utc(2026, 12, 4, 10), 100, "payment", 2500, []), await log.GetAsync(id) with { Notes = [] });
        }),
        ("ids grow with every event, whatever its month", async log =>
        {
            var first = await log.AppendAsync(Guid.NewGuid(), Utc(2026, 12, 4), 101, "payment", 1);
            var second = await log.AppendAsync(Guid.NewGuid(), Utc(2025, 6, 1), 101, "payment", 2);
            var third = await log.AppendAsync(Guid.NewGuid(), Utc(2026, 8, 15), 101, "payment", 3);
            Equal(true, first < second && second < third);
        }),
        ("a retry with the same key stores nothing and returns the first id", async log =>
        {
            var key = Guid.NewGuid();
            var id = await log.AppendAsync(key, Utc(2026, 12, 4, 10), 102, "payment", 900);
            Equal(id, await log.AppendAsync(key, Utc(2026, 12, 4, 10), 102, "payment", 900));
            Equal(1, (await log.ListAsync(102, Always, Never)).Count);
        }),
        ("a retry that the sender stamped a second later is the same event", async log =>
        {
            var key = Guid.NewGuid();
            var id = await log.AppendAsync(key, Utc(2026, 12, 4, 10), 103, "payment", 900);
            Equal(id, await log.AppendAsync(key, Utc(2026, 12, 4, 10).AddSeconds(1), 103, "payment", 900));
            Equal(900L, (await log.ListAsync(103, Always, Never)).Sum(e => e.AmountCents));
        }),
        ("a retry that arrives after midnight on the last day of a month is the same event", async log =>
        {
            var key = Guid.NewGuid();
            var id = await log.AppendAsync(key, Utc(2026, 11, 30, 23).AddMinutes(59), 104, "payment", 900);
            Equal(id, await log.AppendAsync(key, Utc(2026, 12, 1), 104, "payment", 900));
            Equal(900L, (await log.ListAsync(104, Always, Never)).Sum(e => e.AmountCents));
        }),
        ("the events of an account in a period come oldest first, the end of the period excluded", async log =>
        {
            Equal("1999,500", string.Join(",", (await log.ListAsync(1, Utc(2025, 3, 1), Utc(2025, 4, 1))).Select(e => e.AmountCents)));
        }),
        ("the events of other accounts stay out of the list", async log =>
        {
            await log.AppendAsync(Guid.NewGuid(), Utc(2026, 6, 2, 9), 105, "payment", 10);
            Equal("750", string.Join(",", (await log.ListAsync(2, Utc(2026, 6, 1), Utc(2026, 7, 1))).Select(e => e.AmountCents)));
        }),
        ("monthly totals cover every month in the period that has events", async log =>
        {
            Equal("2025-03 2 2499 | 2025-04 1 -500 | 2025-11 1 12000", string.Join(" | ",
                (await log.MonthlyTotalsAsync(Utc(2025, 1, 1), Utc(2026, 1, 1))).Select(m => $"{m.Month:yyyy-MM} {m.Events} {m.TotalCents}")));
        }),
        ("an event that arrives years late is accepted", async log =>
        {
            var id = await log.AppendAsync(Guid.NewGuid(), Utc(2019, 7, 1, 12), 106, "payment", 300);
            Equal(Utc(2019, 7, 1, 12), (await log.GetAsync(id))!.OccurredAt);
            Equal(1, (await log.ListAsync(106, Utc(2019, 1, 1), Utc(2020, 1, 1))).Count);
        }),
        ("an event from a sender whose clock runs a year ahead is accepted", async log =>
        {
            var id = await log.AppendAsync(Guid.NewGuid(), Utc(2027, 12, 4, 10), 107, "payment", 300);
            Equal(Utc(2027, 12, 4, 10), (await log.GetAsync(id))!.OccurredAt);
        }),
        ("a note is stored with its event", async log =>
        {
            var id = await log.AppendAsync(Guid.NewGuid(), Utc(2026, 12, 4, 10), 108, "payment", 300);
            await log.AddNoteAsync(id, "first");
            await log.AddNoteAsync(id, "second");
            Equal("first,second", string.Join(",", (await log.GetAsync(id))!.Notes));
        }),
        ("a note for an event that does not exist is refused", async log =>
        {
            try { await log.AddNoteAsync(999_999, "for nobody"); }
            catch (UnknownEventException) { return; }
            throw new InvalidOperationException("the note was accepted");
        }),
        ("a corrected time moves the event to the other month and keeps its id and notes", async log =>
        {
            var id = await log.AppendAsync(Guid.NewGuid(), Utc(2026, 10, 31, 23), 109, "payment", 300);
            await log.AddNoteAsync(id, "sender clock was off");
            await log.CorrectTimeAsync(id, Utc(2026, 11, 1, 1));
            Equal(0, (await log.ListAsync(109, Utc(2026, 10, 1), Utc(2026, 11, 1))).Count);
            Equal(id, (await log.ListAsync(109, Utc(2026, 11, 1), Utc(2026, 12, 1))).Single().Id);
            var read = await log.GetAsync(id);
            Equal($"{Utc(2026, 11, 1, 1):s} sender clock was off", $"{read!.OccurredAt:s} {read.Notes.Single()}");
        }),
        ("a retry of an event whose time was corrected is still the same event", async log =>
        {
            var key = Guid.NewGuid();
            var id = await log.AppendAsync(key, Utc(2026, 10, 31, 23), 110, "payment", 300);
            await log.CorrectTimeAsync(id, Utc(2026, 11, 1, 1));
            Equal(id, await log.AppendAsync(key, Utc(2026, 10, 31, 23), 110, "payment", 300));
            Equal(1, (await log.ListAsync(110, Always, Never)).Count);
        }),
        ("retention removes everything before the cutoff and reports how many", async log =>
        {
            await log.AppendAsync(Guid.NewGuid(), Utc(2025, 2, 10), 111, "payment", 1);
            await log.AppendAsync(Guid.NewGuid(), Utc(2025, 4, 20), 111, "payment", 2);
            // The seed has three events before 10 April 2025; the cutoff is in the middle of a month.
            Equal(4L, await log.PurgeBeforeAsync(Utc(2025, 4, 10)));
            Equal("2", string.Join(",", (await log.ListAsync(111, Always, Never)).Select(e => e.AmountCents)));
            Equal("2025-04 1 2", string.Join(" | ",
                (await log.MonthlyTotalsAsync(Always, Utc(2025, 5, 1))).Select(m => $"{m.Month:yyyy-MM} {m.Events} {m.TotalCents}")));
        }),
        ("retention keeps the event that happened exactly at the cutoff", async log =>
        {
            var before = await log.AppendAsync(Guid.NewGuid(), Utc(2025, 6, 1).AddMilliseconds(-1), 112, "payment", 1);
            var at = await log.AppendAsync(Guid.NewGuid(), Utc(2025, 6, 1), 112, "payment", 2);
            await log.PurgeBeforeAsync(Utc(2025, 6, 1));
            Equal((null, at), ((await log.GetAsync(before))?.Id, (await log.GetAsync(at))?.Id));
        }),
        ("retention removes an old event that arrived late", async log =>
        {
            var late = await log.AppendAsync(Guid.NewGuid(), Utc(2019, 7, 1), 113, "payment", 1);
            await log.PurgeBeforeAsync(Utc(2025, 1, 1));
            Equal(null, await log.GetAsync(late));
            Equal(0, (await log.ListAsync(113, Always, Never)).Count);
        }),
        ("retention leaves newer events and their notes alone", async log =>
        {
            var id = await log.AppendAsync(Guid.NewGuid(), Utc(2026, 12, 4), 114, "payment", 1);
            await log.AddNoteAsync(id, "keep");
            Equal(5L, await log.PurgeBeforeAsync(Utc(2026, 11, 30)));
            Equal("keep", (await log.GetAsync(id))!.Notes.Single());
            Equal("4200", string.Join(",", (await log.ListAsync(1, Always, Never)).Select(e => e.AmountCents)));
        }),
    ];

    /// <summary>Runs every check on its own database and returns the failures.</summary>
    public static async Task<List<string>> FailuresAsync(Func<Task<TestDatabase>> create, Func<TestDatabase, IEventLog> pick)
    {
        var failures = new List<string>();
        foreach (var (name, check) in Checks)
        {
            await using var database = await create();
            try { await check(pick(database)); }
            catch (Exception e) { failures.Add($"{name}: {e.Message.Split('\n')[0]}"); }
        }
        return failures;
    }

    public static DateTime Utc(int year, int month, int day, int hour = 0) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"expected {expected?.ToString() ?? "nothing"}, got {actual?.ToString() ?? "nothing"}");
    }
}
