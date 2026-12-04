using Xunit;
using Xunit.Abstractions;

namespace EventLog.Tests;

/// <summary>The same checks against the old table, the first attempt and the finished version.</summary>
public class ContractTests(ITestOutputHelper output)
{
    [Fact]
    public async Task The_old_table_passes_every_check()
    {
        var failures = await Behaviour.FailuresAsync(() => TestDatabase.CreateAsync(), d => d.Before);
        Report("before", failures);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task The_finished_version_passes_every_check()
    {
        var failures = await Behaviour.FailuresAsync(() => TestDatabase.CreateAsync(Schema.Contracted), d => d.After);
        Report("after", failures);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task The_first_attempt_fails_these_checks_and_no_others()
    {
        var failures = await Behaviour.FailuresAsync(TestDatabase.FirstAttemptAsync, d => d.FirstAttempt);
        Report("first attempt", failures);
        Assert.Equal(
        [
            "a retry that the sender stamped a second later is the same event",
            "a retry that arrives after midnight on the last day of a month is the same event",
            "an event that arrives years late is accepted",
            "an event from a sender whose clock runs a year ahead is accepted",
            "a note for an event that does not exist is refused",
            "a retry of an event whose time was corrected is still the same event",
            "retention removes an old event that arrived late",
        ], failures.Select(f => f.Split(": ")[0]));
    }

    private void Report(string version, List<string> failures)
    {
        output.WriteLine($"CONTRACT {version}: {Behaviour.Checks.Length - failures.Count}/{Behaviour.Checks.Length}");
        foreach (var failure in failures) output.WriteLine("CONTRACT   failed: " + failure);
    }
}
