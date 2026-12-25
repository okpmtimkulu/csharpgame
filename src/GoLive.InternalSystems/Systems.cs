using System.Collections.Concurrent;
using Kestrel.Bank;

namespace GoLive.InternalSystems;

public enum FaultMode { Healthy, Slow, Flaky, Down }

/// <summary>Something happened inside an internal system that people watching the back office should see.</summary>
public sealed record SystemEvent(string System, string Title, string Detail, DateTime At);

/// <summary>One call that arrived at an internal system.</summary>
public sealed record SystemCall(string System, string Method, string Path, int Status, double Ms, DateTime At, string? Body);

/// <summary>
/// The state of every internal platform for one environment. The live bank owns one instance,
/// and each automated test gets its own, so tests can break the CRM without anybody noticing.
/// </summary>
public sealed class Systems
{
    private readonly ConcurrentDictionary<string, FaultMode> _faults = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<ScriptedFault>> _scripted = new();
    private readonly ConcurrentQueue<SystemCall> _calls = new();
    private int _flakyCounter;

    public Systems(TimeProvider clock, bool simulateLatency = false)
    {
        Clock = clock;
        SimulateLatency = simulateLatency;
        Crm = new CrmSystem(this);
        Kyc = new KycSystem(this);
        Aml = new AmlSystem(this);
        Hub = new PaymentsHub(this);
        Cards = new CardSystem(this);
        Treasury = new TreasurySystem(this);
        Market = new MarketDataSystem(this);
        Bureau = new CreditBureau();
    }

    public static readonly string[] Names = ["crm", "kyc", "payments-hub", "card-management", "treasury", "market-data", "credit-bureau", "aml"];

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public TimeProvider Clock { get; }
    public bool SimulateLatency { get; }

    public CrmSystem Crm { get; }
    public KycSystem Kyc { get; }
    public AmlSystem Aml { get; }
    public PaymentsHub Hub { get; }
    public CardSystem Cards { get; }
    public TreasurySystem Treasury { get; }
    public MarketDataSystem Market { get; }
    public CreditBureau Bureau { get; }

    public event Action<SystemEvent>? Happened;
    public event Action<SystemCall>? Called;

    public DateTime Now => Clock.GetUtcNow().UtcDateTime;

    public IReadOnlyList<SystemCall> Calls => [.. _calls];

    public IReadOnlyList<SystemCall> CallsTo(string system, string? method = null) =>
        [.. _calls.Where(c => c.System == system && (method is null || c.Method == method))];

    public FaultMode FaultFor(string system) => _faults.GetValueOrDefault(system, FaultMode.Healthy);

    public void SetFault(string system, FaultMode mode)
    {
        if (!Names.Contains(system)) throw new ArgumentException($"There is no internal system called '{system}'.", nameof(system));
        _faults[system] = mode;
    }

    /// <summary>
    /// Makes the next <paramref name="times"/> calls fail. With <paramref name="afterCommit"/> the system does
    /// the work and then loses the response, which is the failure that turns a careless retry into a duplicate.
    /// </summary>
    public void FailNext(string system, int times, int status = 503, bool afterCommit = false)
    {
        var queue = _scripted.GetOrAdd(system, _ => new());
        for (var i = 0; i < times; i++) queue.Enqueue(new ScriptedFault(status, afterCommit));
    }

    internal ScriptedFault? NextFault(string system)
    {
        if (_scripted.TryGetValue(system, out var queue) && queue.TryDequeue(out var scripted)) return scripted;
        return FaultFor(system) switch
        {
            FaultMode.Down => new ScriptedFault(503, false),
            FaultMode.Flaky when Interlocked.Increment(ref _flakyCounter) % 2 == 1 => new ScriptedFault(503, false),
            _ => null,
        };
    }

    internal void Raise(string system, string title, string detail) =>
        Happened?.Invoke(new SystemEvent(system, title, detail, Now));

    internal void Record(SystemCall call)
    {
        _calls.Enqueue(call);
        while (_calls.Count > 400) _calls.TryDequeue(out _);
        Called?.Invoke(call);
    }

    internal sealed record ScriptedFault(int Status, bool AfterCommit);

    // ---- Snapshots, so the back office survives a restart ----

    public SystemsSnapshot Export() => new(Crm.Export(), Kyc.Export(), Aml.Export(), Hub.Export());

    public void Import(SystemsSnapshot snapshot)
    {
        Crm.Import(snapshot.Crm);
        Kyc.Import(snapshot.Kyc);
        Aml.Import(snapshot.Aml);
        Hub.Import(snapshot.Hub);
    }
}

public sealed record SystemsSnapshot(CrmSnapshot Crm, List<KycVerification> Kyc, List<AmlAlert> Aml, List<HubInstruction> Hub);

internal static class CrmSeed
{
    public static readonly Guid Thandi = Guid.Parse("a1000000-0000-4000-8000-000000000001");
    public static readonly Guid Johan = Guid.Parse("a1000000-0000-4000-8000-000000000002");

    public static List<CrmUser> Users() =>
    [
        new(Thandi, "Thandi Mokoena", "thandi.mokoena@kestrel.example", "+27 21 555 0142", "Private Banker"),
        new(Johan, "Johan Steyn", "johan.steyn@kestrel.example", "+27 21 555 0177", "Private Banker"),
    ];

    public static List<CrmContact> Contacts(DateTime now)
    {
        var list = new List<CrmContact>
        {
            new() { Id = SeedData.NalediCrm, FullName = "Naledi Dlamini", Email = "naledi@fynbosfoods.example", Mobile = "+27 82 555 0110", GovernmentId = SouthAfricanId.Create(1988, 4, 12, 5047), Segment = "Private + Business", OwnerId = Thandi, CreatedOn = now.AddYears(-6) },
            new() { Id = SeedData.TariqCrm, FullName = "Tariq Naidoo", Email = "tariq@naidoo.example", Mobile = "+27 83 555 0125", GovernmentId = SouthAfricanId.Create(1991, 7, 23, 5123), Segment = "Private", OwnerId = Johan, CreatedOn = now.AddYears(-3) },
        };
        for (var i = 0; i < SeedData.CrowdSize; i++)
        {
            var id = SeedData.FirstCrowdClient + i;
            list.Add(new CrmContact { Id = SeedData.CrowdCrm(id), FullName = SeedData.CrowdName(i), Email = $"client{id}@kestrel.example", Mobile = $"+27 71 555 {i:D4}", GovernmentId = "", Segment = "Private", OwnerId = i % 2 == 0 ? Thandi : Johan, CreatedOn = now.AddDays(-30 * (i + 1)) });
        }
        return list;
    }
}
