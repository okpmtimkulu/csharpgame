using System.Collections.Concurrent;
using Kestrel.Bank;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GoLive.InternalSystems;

// ---- KYC -------------------------------------------------------------------------------------------

public sealed class KycVerification
{
    public required string VerificationId { get; set; }
    public required string FullName { get; set; }
    public string MaskedId { get; set; } = "";
    public required string Identity { get; set; }
    public required string Sanctions { get; set; }
    public bool Pep { get; set; }
    public required string Risk { get; set; }
    /// <summary>What a KYC analyst decided, if the case was referred to one.</summary>
    public string? AnalystDecision { get; set; }
    public DateTime At { get; set; }
}

/// <summary>Identity, sanctions and politically-exposed-person screening.</summary>
public sealed class KycSystem(Systems systems)
{
    private readonly Lock _gate = new();
    private List<KycVerification> _all = [];

    public IReadOnlyList<KycVerification> All { get { lock (_gate) return [.. _all.AsEnumerable().Reverse()]; } }

    public KycVerification? Decide(string id, string decision)
    {
        KycVerification? found;
        lock (_gate)
        {
            found = _all.Find(v => v.VerificationId == id);
            if (found is not null) found.AnalystDecision = decision;
        }
        if (found is not null) systems.Raise("kyc", $"{found.FullName}: {decision}", "Decision recorded by the KYC analyst");
        return found;
    }

    internal static void Map(IEndpointRouteBuilder app) =>
        app.MapPost("/v1/verifications", (KycRequest request, HttpContext http) => SystemsHost.Current(http).Kyc.Verify(request));

    private IResult Verify(KycRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FullName) || request.IdNumber is not { Length: 13 })
            return Results.Json(new { error = "fullName and a 13-digit idNumber are required" }, statusCode: 400);

        var name = request.FullName.Trim();
        var pep = name.StartsWith("Hon.", StringComparison.OrdinalIgnoreCase);
        var hit = name.Contains("Phantom", StringComparison.OrdinalIgnoreCase);
        var mismatch = name.Equals("John Doe", StringComparison.OrdinalIgnoreCase);
        KycVerification verification;
        lock (_gate)
        {
            verification = new KycVerification
            {
                VerificationId = $"KYC-{_all.Count + 2001}",
                FullName = name,
                MaskedId = $"{request.IdNumber[..2]}*********{request.IdNumber[^2..]}",
                Identity = mismatch ? "Mismatch" : "Verified",
                Sanctions = hit ? "Hit" : "Clear",
                Pep = pep,
                Risk = hit ? "High" : pep ? "Medium" : "Low",
                At = systems.Now,
            };
            _all.Add(verification);
        }
        systems.Raise("kyc", $"Screened {name}", $"Identity {verification.Identity.ToLowerInvariant()}, sanctions {verification.Sanctions.ToLowerInvariant()}, risk {verification.Risk.ToLowerInvariant()}");
        return Results.Json(new
        {
            verification.VerificationId,
            verification.Identity,
            verification.Sanctions,
            verification.Pep,
            verification.Risk,
        });
    }

    internal List<KycVerification> Export() { lock (_gate) return [.. _all]; }
    internal void Import(List<KycVerification> all) { lock (_gate) _all = all; }

    internal sealed record KycRequest(string? FullName, string? IdNumber);
}

// ---- AML -------------------------------------------------------------------------------------------

public sealed class AmlAlert
{
    public required string AlertId { get; set; }
    public Guid PaymentId { get; set; }
    public int ClientId { get; set; }
    public required string RuleCode { get; set; }
    public int Score { get; set; }
    public required string Reason { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Open, Cleared or Reported.</summary>
    public string Status { get; set; } = "Open";
    public DateTime At { get; set; }
}

/// <summary>Case management for the anti-money-laundering team.</summary>
public sealed class AmlSystem(Systems systems)
{
    private readonly Lock _gate = new();
    private readonly List<Drill> _drills = [];
    private List<AmlAlert> _alerts = [];

    public IReadOnlyList<AmlAlert> Alerts { get { lock (_gate) return [.. _alerts.AsEnumerable().Reverse()]; } }

    public AmlAlert? Decide(string id, string status)
    {
        AmlAlert? found;
        lock (_gate)
        {
            found = _alerts.Find(a => a.AlertId == id);
            if (found is not null) found.Status = status;
        }
        if (found is not null) systems.Raise("aml", $"Alert {found.AlertId} {status.ToLowerInvariant()}", found.Reason);
        return found;
    }

    internal static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/alerts", (HttpContext http) => Results.Json(SystemsHost.Current(http).Aml.Alerts));
        app.MapPost("/v1/alerts", (AlertRequest request, HttpContext http) => SystemsHost.Current(http).Aml.Open(request));
    }

    /// <summary>An analyst follows a client, not a payment. While an alert is open, the same rule updates it.</summary>
    private IResult Open(AlertRequest request)
    {
        AmlAlert alert;
        bool isNew;
        lock (_gate)
        {
            var open = _alerts.Find(a => a.Status == "Open" && a.ClientId == request.ClientId && a.RuleCode == request.RuleCode);
            isNew = open is null;
            alert = open ?? new AmlAlert { AlertId = $"AML-{_alerts.Count + 501}", ClientId = request.ClientId, RuleCode = request.RuleCode, Reason = request.Reason };
            (alert.PaymentId, alert.Amount, alert.Score, alert.Reason, alert.At) = (request.PaymentId, request.Amount, request.Score, request.Reason, systems.Now);
            if (isNew) _alerts.Add(alert);
        }
        if (isNew) systems.Raise("aml", $"New alert {alert.AlertId}", $"{alert.RuleCode}: {alert.Reason}");
        return Results.Json(new { alert.AlertId }, statusCode: isNew ? 201 : 200);
    }

    /// <summary>Payments made between now and Dispose come from a load test. They are nobody's crime, now or later.</summary>
    public IDisposable BeginDrill()
    {
        var drill = new Drill(systems) { From = systems.Now };
        lock (_gate) _drills.Add(drill);
        return drill;
    }

    public bool IsDrill(DateTime at) { lock (_gate) return _drills.Exists(d => at >= d.From && at <= d.To); }

    private sealed class Drill(Systems systems) : IDisposable
    {
        public DateTime From { get; init; }
        public DateTime To { get; private set; } = DateTime.MaxValue;
        public void Dispose() => To = systems.Now;
    }

    internal List<AmlAlert> Export() { lock (_gate) return [.. _alerts]; }
    internal void Import(List<AmlAlert> all) { lock (_gate) _alerts = all; }

    internal sealed record AlertRequest(Guid PaymentId, int ClientId, string RuleCode, int Score, string Reason, decimal Amount);
}

// ---- Payments hub ----------------------------------------------------------------------------------

public sealed class HubInstruction
{
    public required string InstructionId { get; set; }
    public required string Rail { get; set; }
    public decimal Amount { get; set; }
    public required string CreditorName { get; set; }
    public required string CreditorAccount { get; set; }
    public string Reference { get; set; } = "";
    public DateTime At { get; set; }

    public string StatusAt(DateTime now) =>
        now - At > (Rail == "instant" ? TimeSpan.FromSeconds(3) : TimeSpan.FromSeconds(25)) ? "Settled" : "Accepted";
}

/// <summary>The gateway to the national clearing systems. It does not spot duplicates. That is the caller's job.</summary>
public sealed class PaymentsHub(Systems systems)
{
    private readonly Lock _gate = new();
    private List<HubInstruction> _all = [];

    public IReadOnlyList<HubInstruction> Instructions { get { lock (_gate) return [.. _all.AsEnumerable().Reverse()]; } }

    internal static void Map(IEndpointRouteBuilder app) =>
        app.MapPost("/v1/instructions", (InstructionRequest request, HttpContext http) => SystemsHost.Current(http).Hub.Submit(request));

    private IResult Submit(InstructionRequest request)
    {
        if (request.Amount <= 0) return Results.Json(new { error = "amount must be positive" }, statusCode: 422);
        if (request.Rail is not ("eft" or "instant")) return Results.Json(new { error = "rail must be 'eft' or 'instant'" }, statusCode: 422);
        if (string.IsNullOrWhiteSpace(request.CreditorName) || string.IsNullOrWhiteSpace(request.CreditorAccount))
            return Results.Json(new { error = "creditorName and creditorAccount are required" }, statusCode: 422);

        HubInstruction instruction;
        lock (_gate)
        {
            instruction = new HubInstruction
            {
                InstructionId = $"PH-{_all.Count + 700_001}",
                Rail = request.Rail,
                Amount = request.Amount,
                CreditorName = request.CreditorName,
                CreditorAccount = request.CreditorAccount,
                Reference = request.Reference ?? "",
                At = systems.Now,
            };
            _all.Add(instruction);
            if (_all.Count > 500) _all.RemoveAt(0);
        }
        systems.Raise("payments-hub", $"{(request.Rail == "instant" ? "Instant" : "EFT")} accepted: R{request.Amount:0.00}", $"To {request.CreditorName}");
        return Results.Json(new { instruction.InstructionId, status = "Accepted" }, statusCode: 201);
    }

    internal List<HubInstruction> Export() { lock (_gate) return [.. _all]; }
    internal void Import(List<HubInstruction> all) { lock (_gate) _all = all; }

    internal sealed record InstructionRequest(string? Rail, decimal Amount, string? CreditorName, string? CreditorAccount, string? BranchCode, string? Reference);
}

// ---- Card management -------------------------------------------------------------------------------

public sealed record CardRecord(int CardId, string Status, decimal DailyLimit, DateTime UpdatedAt);

/// <summary>The card scheme's system of record. If it says ACTIVE, the plastic works, whatever our database thinks.</summary>
public sealed class CardSystem(Systems systems)
{
    private readonly ConcurrentDictionary<int, CardRecord> _cards = new();

    public IReadOnlyList<CardRecord> Cards => [.. _cards.Values.OrderBy(c => c.CardId)];

    public CardRecord? Find(int id) => _cards.GetValueOrDefault(id);

    internal static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut("/v1/cards/{id:int}", (int id, CardRequest request, HttpContext http) => SystemsHost.Current(http).Cards.Put(id, request));
        app.MapGet("/v1/cards/{id:int}", (int id, HttpContext http) =>
            SystemsHost.Current(http).Cards.Find(id) is { } card ? Results.Json(card) : Results.NotFound());
    }

    private IResult Put(int id, CardRequest request)
    {
        if (request.Status is not ("ACTIVE" or "BLOCKED")) return Results.Json(new { error = "status must be ACTIVE or BLOCKED" }, statusCode: 400);
        var record = new CardRecord(id, request.Status, request.DailyLimit, systems.Now);
        _cards[id] = record;
        systems.Raise("card-management", $"Card {id} is {request.Status}", $"Daily limit R{request.DailyLimit:0}");
        return Results.Json(record);
    }

    internal sealed record CardRequest(string? Status, decimal DailyLimit);
}

// ---- Treasury --------------------------------------------------------------------------------------

/// <summary>Foreign exchange mid-market rates against the rand.</summary>
public sealed class TreasurySystem(Systems systems)
{
    private static readonly Dictionary<string, decimal> Base = new()
    {
        ["USDZAR"] = 18.2450m, ["EURZAR"] = 19.8630m, ["GBPZAR"] = 23.1175m, ["BWPZAR"] = 1.3420m, ["NADZAR"] = 1.0000m,
    };

    public IReadOnlyDictionary<string, decimal> Rates => Base.ToDictionary(p => p.Key, p => RateFor(p.Key)!.Value);

    private decimal? RateFor(string pair)
    {
        if (!Base.TryGetValue(pair, out var mid)) return null;
        if (!systems.SimulateLatency || pair == "NADZAR") return mid;
        // Live rates drift gently so quotes really do go stale.
        var minutes = (systems.Now - DateTime.UnixEpoch).TotalMinutes;
        return decimal.Round(mid * (1m + (decimal)(Math.Sin(minutes / 3 + pair[0]) * 0.006)), 4);
    }

    internal static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/v1/rates/{pair}", (string pair, HttpContext http) =>
        {
            var env = SystemsHost.Current(http);
            return env.Treasury.RateFor(pair.ToUpperInvariant()) is { } mid
                ? Results.Json(new { pair = pair.ToUpperInvariant(), mid, asOf = env.Now })
                : Results.Json(new { error = $"No rate for {pair}. Pairs look like USDZAR." }, statusCode: 404);
        });
}

// ---- Market data -----------------------------------------------------------------------------------

/// <summary>Share prices, one symbol at a time, and never quickly.</summary>
public sealed class MarketDataSystem(Systems systems)
{
    private static readonly Dictionary<string, decimal> Base = new()
    {
        ["KARO"] = 104.60m, ["TBLB"] = 198.40m, ["FYNB"] = 44.15m, ["GLDR"] = 688.00m, ["WTRB"] = 81.90m, ["PRTA"] = 17.20m,
    };

    /// <summary>Symbols the feed currently refuses to price.</summary>
    public HashSet<string> Suspended { get; } = [];

    public IReadOnlyDictionary<string, decimal> Prices => Base.ToDictionary(p => p.Key, p => PriceFor(p.Key)!.Value);

    private decimal? PriceFor(string symbol)
    {
        if (!Base.TryGetValue(symbol, out var price)) return null;
        if (!systems.SimulateLatency) return price;
        var minutes = (systems.Now - DateTime.UnixEpoch).TotalMinutes;
        return decimal.Round(price * (1m + (decimal)(Math.Sin(minutes / 2 + symbol[1]) * 0.015)), 2);
    }

    internal static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/v1/prices/{symbol}", async (string symbol, HttpContext http) =>
        {
            var env = SystemsHost.Current(http);
            await Task.Delay(120, http.RequestAborted);
            symbol = symbol.ToUpperInvariant();
            if (env.Market.Suspended.Contains(symbol)) return Results.Json(new { error = "trading halted" }, statusCode: 503);
            return env.Market.PriceFor(symbol) is { } price
                ? Results.Json(new { symbol, price })
                : Results.Json(new { error = $"Unknown symbol {symbol}" }, statusCode: 404);
        });
}

// ---- Credit bureau ---------------------------------------------------------------------------------

/// <summary>Credit scores. The ID number travels in the body, because URLs end up in logs.</summary>
public sealed class CreditBureau
{
    internal static void Map(IEndpointRouteBuilder app) =>
        app.MapPost("/v1/reports", (ReportRequest request) =>
        {
            if (!SouthAfricanId.IsValid(request.IdNumber)) return Results.Json(new { error = "idNumber is not valid" }, statusCode: 400);
            var report = ReportFor(request.IdNumber!);
            return Results.Json(new { score = report.Score, monthlyObligations = report.MonthlyObligations, defaults = report.Defaults });
        });

    /// <summary>Deterministic, so the same person always gets the same answer.</summary>
    public static (int Score, decimal MonthlyObligations, int Defaults) ReportFor(string id)
    {
        if (id == SouthAfricanId.Create(1988, 4, 12, 5047)) return (712, 19_840m, 0);
        if (id == SouthAfricanId.Create(1991, 7, 23, 5123)) return (588, 11_200m, 1);
        var seed = id.Aggregate(17, (acc, c) => (acc * 31 + c) % 100_003);
        return (560 + seed % 260, 2_000m + seed % 9_000, seed % 11 == 0 ? 1 : 0);
    }

    internal sealed record ReportRequest(string? IdNumber);
}
