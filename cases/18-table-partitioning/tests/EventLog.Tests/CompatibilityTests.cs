using Xunit;
using Xunit.Abstractions;

namespace EventLog.Tests;

/// <summary>Which release works in which state of the database. This table is the order of the migration.</summary>
public class CompatibilityTests(ITestOutputHelper output)
{
    // true: every behaviour check passes. false: at least one fails.
    private static readonly Dictionary<(string Release, Schema State), bool> Expected = new()
    {
        [("before", Schema.Before)] = true,  [("before", Schema.Expanded)] = true, [("before", Schema.Building)] = true,
        [("before", Schema.Swapped)] = false, [("before", Schema.Contracted)] = false,
        [("after", Schema.Before)] = false,  [("after", Schema.Expanded)] = true,  [("after", Schema.Building)] = true,
        [("after", Schema.Swapped)] = true,  [("after", Schema.Contracted)] = true,
    };

    public static IEnumerable<object[]> Combinations() => Expected.Keys.Select(k => new object[] { k.Release, k.State });

    [Theory, MemberData(nameof(Combinations))]
    public async Task Release_in_schema_state(string release, Schema state)
    {
        var failures = await Behaviour.FailuresAsync(() => TestDatabase.CreateAsync(state), d => release == "before" ? d.Before : d.After);

        output.WriteLine($"MATRIX release {release} | {state} | {Behaviour.Checks.Length - failures.Count}/{Behaviour.Checks.Length}");
        foreach (var failure in failures.Take(3)) output.WriteLine("MATRIX   " + failure);

        Assert.Equal(Expected[(release, state)], failures.Count == 0);
    }
}
