using Kestrel.Bank;

public class StructuringRule : IAmlRule
{
    public string Code => "STRUCTURING";

    public AmlFinding? Evaluate(AmlContext context)
    {
        // Three or more payments just under R50 000 within 24 hours, counting this one.
        return null;
    }
}

public class VelocityRule : IAmlRule
{
    public string Code => "VELOCITY";

    public AmlFinding? Evaluate(AmlContext context)
    {
        // More than ten payments within an hour, counting this one.
        return null;
    }
}

public class AmlModule : IBankModule
{
    public void ConfigureServices(IServiceCollection services)
    {
        // Register the rules.
    }
}
