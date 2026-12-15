using Xunit;
using Xunit.Abstractions;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Wholesale.Tests;

public class EngineTests(ITestOutputHelper output)
{
    private async Task<List<string>> RunAsync(Engine engine)
    {
        var failures = await Behaviour.FailuresAsync(engine);
        output.WriteLine($"ENGINE {engine}: {Behaviour.Checks.Length - failures.Count} of {Behaviour.Checks.Length} checks pass");
        foreach (var failure in failures) output.WriteLine($"ENGINE {engine} FAILS {failure}");
        return failures;
    }

    [Fact]
    public async Task Oracle_passes_every_check() => Assert.Empty(await RunAsync(Engine.Oracle));

    [Fact]
    public async Task Postgresql_passes_every_check() => Assert.Empty(await RunAsync(Engine.Postgres));

    // Not a goal. It records how far a statement-by-statement translation gets, so that the numbers in the README stay true.
    [Fact]
    public async Task The_mechanical_translation_fails_fourteen_of_eighteen()
    {
        var failures = await RunAsync(Engine.PostgresMechanical);
        Assert.Equal(14, failures.Count);
        // One of the fourteen is an error message. The other thirteen are answers.
        Assert.Single(failures, f => f.Contains("25P02"));
    }
}
