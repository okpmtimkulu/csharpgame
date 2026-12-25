using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kestrel.Bank;

/// <summary>
/// One deployable slice of the bank. Implement it to add endpoints, services, or both.
/// </summary>
public interface IBankModule
{
    /// <summary>Register services in the dependency injection container.</summary>
    void ConfigureServices(IServiceCollection services) { }

    /// <summary>Map HTTP endpoints.</summary>
    void Map(IEndpointRouteBuilder app) { }
}

/// <summary>
/// Who is calling. Add it as a parameter on any endpoint and it is filled in from the access token.
/// </summary>
/// <param name="Id">The client the caller acts for. Matches <c>Account.ClientId</c>.</param>
/// <param name="UserId">The person who signed in. A business client can have several users.</param>
/// <param name="Name">Display name.</param>
/// <param name="CrmContactId">The client's contact id in Dynamics 365.</param>
public sealed record CurrentClient(int Id, string UserId, string Name, Guid CrmContactId)
{
    public const string ClientIdClaim = "client_id";
    public const string CrmIdClaim = "crm_id";

    public static ValueTask<CurrentClient?> BindAsync(HttpContext http, ParameterInfo parameter)
        => ValueTask.FromResult(From(http.User));

    public static CurrentClient? From(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && int.TryParse(user.FindFirstValue(ClientIdClaim), out var id)
            ? new CurrentClient(id, user.FindFirstValue("sub") ?? "", user.FindFirstValue("name") ?? "",
                Guid.TryParse(user.FindFirstValue(CrmIdClaim), out var crm) ? crm : Guid.Empty)
            : null;
}

/// <summary>Publishes integration events to Azure Service Bus topics.</summary>
public interface IEventPublisher
{
    Task PublishAsync(string topic, object message, CancellationToken ct = default);
}

/// <summary>Published to the <c>card-transactions</c> topic whenever a card purchase is approved.</summary>
public sealed record CardSpent(string EventId, int ClientId, int CardId, string Merchant, decimal Amount);

// ---- AML ------------------------------------------------------------------------------------------

/// <summary>A payment as the anti-money-laundering engine sees it.</summary>
public sealed record AmlPayment(Guid Id, int ClientId, decimal Amount, string Country, DateTime At);

/// <summary>What a rule gets to look at.</summary>
/// <param name="Payment">The payment being screened.</param>
/// <param name="History">The client's other recent payments, newest first. Does not include <paramref name="Payment"/>.</param>
public sealed record AmlContext(AmlPayment Payment, IReadOnlyList<AmlPayment> History);

public sealed record AmlFinding(string RuleCode, int Score, string Reason);

/// <summary>One AML detection rule. The engine runs every registered rule against every payment.</summary>
public interface IAmlRule
{
    string Code { get; }

    /// <summary>Return a finding when the payment looks suspicious, otherwise <c>null</c>.</summary>
    AmlFinding? Evaluate(AmlContext context);
}

// ---- Programmable card ----------------------------------------------------------------------------

/// <summary>A card purchase waiting for a decision.</summary>
/// <param name="Mcc">The four-digit merchant category code.</param>
/// <param name="CountryCode">ISO country code of the merchant, for example <c>ZA</c>.</param>
public sealed record CardSwipe(string Merchant, string Mcc, decimal Amount, string Currency, string CountryCode, DateTime At);

/// <param name="SpentToday">What this card has already spent today.</param>
/// <param name="TravelMode">True when the client told the bank they are travelling.</param>
public sealed record CardContext(decimal SpentToday, decimal DailyLimit, bool TravelMode);

public sealed record CardDecision(bool Approved, string Reason)
{
    public static CardDecision Approve() => new(true, "Approved");
    public static CardDecision Decline(string reason) => new(false, reason);
}

/// <summary>Code that runs on every card purchase, before and after the money moves.</summary>
public interface ICardProgram
{
    CardDecision BeforeTransaction(CardSwipe swipe, CardContext context);

    /// <summary>Returns the amount to sweep into savings after an approved purchase. Zero for none.</summary>
    decimal AfterTransaction(CardSwipe swipe);
}

// ---- Fees (the system under test in the unit testing ticket) ----------------------------------------

public interface IFeeCalculator
{
    /// <summary>The fee for a payment on the given rail: <c>"eft"</c> or <c>"instant"</c>.</summary>
    decimal FeeFor(string rail, decimal amount);
}
