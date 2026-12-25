using GoLive.Studio.Testing;

namespace GoLive.Quests.Checks;

/// <summary>The automated tests behind every C# ticket.</summary>
public static partial class CSharpChecks
{
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<BankTestCase>> All = new Dictionary<string, IReadOnlyList<BankTestCase>>
    {
        ["health"] = Health(),
        ["accounts"] = Accounts(),
        ["transactions"] = Transactions(),
        ["transfers"] = Transfers(),
        ["beneficiaries"] = Beneficiaries(),
        ["payments"] = Payments(),
        ["approvals"] = Approvals(),
    };

    private static BankTestCase It(string name, Func<BankTest, Task> body, bool bonus = false) => new(name, TestKind.Integration, body, bonus);
    private static BankTestCase Unit(string name, Func<BankTest, Task> body, bool bonus = false) => new(name, TestKind.Unit, body, bonus);
}
