using System.Globalization;
using System.Reflection;
using GoLive.Studio.Testing;
using Kestrel.Bank;
using Xunit;

namespace GoLive.Quests.Checks;

/// <summary>Runs the player's xUnit tests against a correct fee calculator and then against eight broken ones.</summary>
internal static class MutationTests
{
    private sealed class Fees(
        decimal eft = 2.50m, decimal percent = 0.01m, decimal minimum = 5m, decimal maximum = 50m,
        bool freeAtTheLimit = true, bool refusesZero = true, bool refusesUnknownRails = true) : IFeeCalculator
    {
        public decimal FeeFor(string rail, decimal amount)
        {
            if (refusesZero ? amount <= 0 : amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            if (rail == "eft") return eft;
            if (rail != "instant" && refusesUnknownRails) throw new ArgumentException("Unknown rail", nameof(rail));
            if (freeAtTheLimit ? amount <= 100m : amount < 100m) return 0m;
            return Math.Clamp(decimal.Round(amount * percent, 2), minimum, maximum);
        }
    }

    private static readonly (string Name, string Clue, IFeeCalculator Calculator)[] Mutants =
    [
        ("the maximum became R500", "Nothing checked the fee on a very large instant payment.", new Fees(maximum: 500m)),
        ("the minimum fee was removed", "Nothing checked the fee on an instant payment a little above R100.", new Fees(minimum: 0m)),
        ("R100 exactly is no longer free", "Nothing checked an instant payment of exactly R100.", new Fees(freeAtTheLimit: false)),
        ("1% became 2%", "Nothing checked an instant payment in the middle of the range.", new Fees(percent: 0.02m)),
        ("EFT became free", "Nothing checked the EFT fee.", new Fees(eft: 0m)),
        ("zero is accepted", "Nothing checked that an amount of exactly zero is refused.", new Fees(refusesZero: false)),
        ("unknown rails are accepted", "Nothing checked that an unknown rail is refused.", new Fees(refusesUnknownRails: false)),
        ("the maximum became R40", "Nothing checked the exact fee at or above R5 000.", new Fees(maximum: 40m)),
    ];

    public static List<BankTestCase> All() =>
    [
        new("Your tests pass on the correct calculator", TestKind.Unit, bank =>
        {
            var (count, failure) = Run(bank, new Fees());
            bank.True(count > 0, "There are no tests. Mark a public method with [Fact] or [Theory].");
            bank.True(failure is null, $"The calculator is right, but {failure}");
            return Task.CompletedTask;
        }),
        .. Mutants.Select(m => new BankTestCase($"Caught: {m.Name}", TestKind.Unit, bank =>
        {
            // A suite that also fails on the correct calculator has not caught anything.
            bank.True(Run(bank, new Fees()) is { Count: > 0, Failure: null }, "First make your tests pass on the correct calculator.");
            bank.True(Run(bank, m.Calculator).Failure is not null, $"This broken version survived: {m.Name}. {m.Clue}");
            return Task.CompletedTask;
        })),
    ];

    /// <summary>A small xUnit runner: facts, theories with inline data, and constructor injection of the calculator.</summary>
    private static (int Count, string? Failure) Run(BankTest bank, IFeeCalculator calculator)
    {
        var count = 0;
        string? failure = null;
        foreach (var type in bank.Modules.SelectMany(m => m.Assembly.GetTypes()).Where(t => t is { IsPublic: true, IsClass: true, IsAbstract: false }))
            foreach (var method in type.GetMethods())
            {
                if (method.GetCustomAttribute<FactAttribute>() is null) continue; // [Theory] derives from [Fact]
                var rows = method.GetCustomAttributes<InlineDataAttribute>().Select(d => d.Data).ToList();
                if (rows.Count == 0) rows.Add([]);
                foreach (var row in rows)
                {
                    count++;
                    failure ??= Invoke(type, method, row, calculator) is { } why ? $"{method.Name}({string.Join(", ", row.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)))}) failed: {why}" : null;
                }
            }
        return (count, failure);
    }

    private static string? Invoke(Type type, MethodInfo method, object?[] row, IFeeCalculator calculator)
    {
        try
        {
            var constructor = type.GetConstructors()[0];
            var target = constructor.Invoke([.. constructor.GetParameters().Select(p => p.ParameterType == typeof(IFeeCalculator) ? calculator
                : throw new CheckFailedException($"The constructor of {type.Name} asks for {p.ParameterType.Name}. Only IFeeCalculator is available."))]);
            var parameters = method.GetParameters();
            if (parameters.Length != row.Length) throw new CheckFailedException($"{method.Name} has {parameters.Length} parameters, but its data has {row.Length} values.");
            var result = method.Invoke(target, BindingFlags.DoNotWrapExceptions, null,
                [.. parameters.Zip(row, (p, v) => v is null || p.ParameterType.IsInstanceOfType(v) ? v : Convert.ChangeType(v, p.ParameterType, CultureInfo.InvariantCulture))], null);
            (result as Task)?.GetAwaiter().GetResult();
            return null;
        }
        catch (CheckFailedException) { throw; }
        catch (Exception e) { return string.Join(' ', e.Message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)); }
    }
}
