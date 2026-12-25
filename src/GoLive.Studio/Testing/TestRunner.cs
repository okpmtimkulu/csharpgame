using System.Diagnostics;
using GoLive.Studio.Hosting;
using Kestrel.Bank.Runtime;

namespace GoLive.Studio.Testing;

public enum TestKind { Unit, Integration }

/// <param name="Bonus">Not needed to ship. Counts towards the third star.</param>
public sealed record BankTestCase(string Name, TestKind Kind, Func<BankTest, Task> Body, bool Bonus = false);

public sealed record TestOutcome(string Name, string Kind, bool Passed, bool Bonus, string? Message, double Ms, IReadOnlyList<Exchange> Exchanges, IReadOnlyList<string> Logs);

public static class TestRunner
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(12);

    /// <summary>Runs each test against its own copy of the bank.</summary>
    public static async Task<IReadOnlyList<TestOutcome>> RunAsync(IReadOnlyList<BankTestCase> tests, IReadOnlyList<LoadedModule> modules, StatementQuery? statement = null, CancellationToken ct = default)
    {
        var outcomes = new TestOutcome[tests.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, tests.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 6), CancellationToken = ct },
            async (i, _) => outcomes[i] = await RunOneAsync(tests[i], modules, statement));
        return outcomes;
    }

    private static async Task<TestOutcome> RunOneAsync(BankTestCase test, IReadOnlyList<LoadedModule> modules, StatementQuery? statement)
    {
        var watch = Stopwatch.StartNew();
        BankTest? bank = null;
        string? failure = null;
        try
        {
            bank = await BankTest.StartAsync(modules, statement);
            watch.Restart();
            await Task.Run(async () =>
            {
                Guard.Allow(Limit - TimeSpan.FromSeconds(2));
                await test.Body(bank);
            }).WaitAsync(Limit);
        }
        catch (CheckFailedException e) { failure = e.Message; }
        catch (TimeoutException) { failure = "This test ran out of time. Look for a loop that never ends or a task nobody awaits."; }
        catch (Exception e) { failure = BankHost.Explain(e); }

        var outcome = new TestOutcome(test.Name, test.Kind.ToString(), failure is null, test.Bonus, failure, watch.Elapsed.TotalMilliseconds,
            bank is null ? [] : [.. bank.Exchanges.TakeLast(4)],
            bank is null ? [] : [.. bank.Telemetry.Logs.TakeLast(6).Select(l => $"{l.Level}: {l.Message}")]);
        if (bank is not null) await bank.DisposeAsync();
        return outcome;
    }
}
