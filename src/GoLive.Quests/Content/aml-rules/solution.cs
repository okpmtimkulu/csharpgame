using Kestrel.Bank;

public class StructuringRule : IAmlRule
{
    private const decimal ReportingThreshold = 50_000m;
    private const decimal Suspicious = 40_000m;

    public string Code => "STRUCTURING";

    public AmlFinding? Evaluate(AmlContext context)
    {
        if (!JustUnderThreshold(context.Payment.Amount)) return null;

        var since = context.Payment.At.AddHours(-24);
        var similar = context.History.Where(p => p.At > since && JustUnderThreshold(p.Amount)).ToList();
        if (similar.Count < 2) return null;

        var count = similar.Count + 1;
        return new AmlFinding(Code, Math.Min(100, 50 + count * 10),
            $"{count} payments just under R{ReportingThreshold:0} within 24 hours, R{similar.Sum(p => p.Amount) + context.Payment.Amount:0.00} in total");
    }

    private static bool JustUnderThreshold(decimal amount) => amount >= Suspicious && amount < ReportingThreshold;
}

public class VelocityRule : IAmlRule
{
    private const int Allowed = 10;

    public string Code => "VELOCITY";

    public AmlFinding? Evaluate(AmlContext context)
    {
        var since = context.Payment.At.AddHours(-1);
        var count = context.History.Count(p => p.At > since) + 1;

        return count > Allowed
            ? new AmlFinding(Code, Math.Min(100, 30 + count * 2), $"{count} payments within an hour")
            : null;
    }
}

public class AmlModule : IBankModule
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IAmlRule, StructuringRule>();
        services.AddSingleton<IAmlRule, VelocityRule>();
    }
}
