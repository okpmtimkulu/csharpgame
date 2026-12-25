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
        ["crm-profile"] = CrmProfile(),
        ["onboarding"] = Onboarding(),
        ["aml-rules"] = AmlRules(),
        ["messages"] = Messages(),
        ["cards"] = Cards(),
        ["programmable-card"] = ProgrammableCard(),
        ["forex"] = Forex(),
        ["investments"] = Investments(),
        ["loans"] = Loans(),
        ["functions"] = Functions(),
        ["insights"] = Insights(),
        ["vouchers"] = Vouchers(),
        ["audit-log"] = AuditLog(),
        ["unit-tests"] = MutationTests.All(),
    };

    private static void MustBeUnavailable(Reply reply, string system)
    {
        if (reply.Status is not (502 or 503)) throw new CheckFailedException($"{system} was down, so the client should get 502 or 503. They got {Reply.Describe(reply.Status)}.");
    }

    private static BankTestCase It(string name, Func<BankTest, Task> body, bool bonus = false) => new(name, TestKind.Integration, body, bonus);
    private static BankTestCase Unit(string name, Func<BankTest, Task> body, bool bonus = false) => new(name, TestKind.Unit, body, bonus);
}
