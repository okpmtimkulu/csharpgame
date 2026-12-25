using System.Net.Http.Json;
using GoLive.Quests;
using GoLive.Studio.Hosting;
using Kestrel.Bank;

namespace GoLive.Api.Live;

/// <summary>Something a client does in the app. Only possible once the ticket behind it has shipped.</summary>
/// <param name="Weight">How often clients do this, compared to the others.</param>
public sealed record ClientAction(string Quest, int Weight, Func<HttpClient, SimulatedClient, CancellationToken, Task<HttpResponseMessage>> Send);

/// <summary>One of the bank's other clients. They have their own accounts, so they never touch Naledi's.</summary>
public sealed class SimulatedClient(int index)
{
    public Persona Persona { get; } = Persona.Crowd(index);
    public int Private { get; } = 200 + index * 2;
    public int Savings { get; } = 201 + index * 2;
    public int Beneficiary { get; } = 100 + index;

    public static decimal Amount(int min, int max) => Random.Shared.Next(min * 100, max * 100) / 100m;
}

public static class ClientActions
{
    private static readonly string[] Subjects = ["New address", "Card for my daughter", "Statement for my visa", "Question about my rate", "Travelling next week"];

    public static readonly IReadOnlyList<ClientAction> All =
    [
        new("accounts", 12, (http, _, ct) => http.GetAsync("accounts", ct)),
        new("transactions", 8, (http, me, ct) => http.GetAsync($"accounts/{me.Private}/transactions", ct)),
        new("transfers", 3, (http, me, ct) =>
        {
            var toSavings = Random.Shared.Next(2) == 0;
            return http.PostAsJsonAsync("transfers", new { fromAccountId = toSavings ? me.Private : me.Savings, toAccountId = toSavings ? me.Savings : me.Private, amount = SimulatedClient.Amount(50, 900), reference = "Savings" }, ct);
        }),
        new("beneficiaries", 2, (http, _, ct) => http.GetAsync("beneficiaries", ct)),
        new("payments", 5, (http, me, ct) => PayAsync(http, me, SimulatedClient.Amount(20, 850), ct)),
        new("crm-profile", 2, (http, _, ct) => http.GetAsync("profile", ct)),
        new("messages", 1, (http, _, ct) => http.GetAsync("messages", ct)),
        new("cards", 2, (http, _, ct) => http.GetAsync("cards", ct)),
        new("forex", 2, (http, _, ct) => http.PostAsJsonAsync("fx/quotes", new { currency = Random.Shared.Next(3) switch { 0 => "USD", 1 => "EUR", _ => "GBP" }, randAmount = SimulatedClient.Amount(500, 9000) }, ct)),
        new("investments", 1, (http, _, ct) => http.GetAsync("investments", ct)),
        new("loans", 1, (http, _, ct) => http.PostAsJsonAsync("loans/quote", new { amount = Random.Shared.Next(5, 200) * 1000, termMonths = 24, netIncome = 42_000 }, ct)),
        new("insights", 3, (http, _, ct) => http.GetAsync("insights?days=30", ct)),
        new("vouchers", 1, (http, me, ct) => http.PostAsJsonAsync("vouchers", new { accountId = me.Private, amount = 50 * Random.Shared.Next(1, 6) }, ct)),
    ];

    public static Task<HttpResponseMessage> PayAsync(HttpClient http, SimulatedClient me, decimal amount, CancellationToken ct, string rail = "eft")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "payments")
        {
            Content = JsonContent.Create(new { fromAccountId = me.Private, beneficiaryId = me.Beneficiary, amount, reference = "Thanks", rail }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return http.SendAsync(request, ct);
    }

    public static Task<HttpResponseMessage> WriteAsync(HttpClient http, CancellationToken ct) =>
        http.PostAsJsonAsync("messages", new { subject = Subjects[Random.Shared.Next(Subjects.Length)], body = "Could you help me with this when you have a moment?" }, ct);

    public static Task<HttpResponseMessage> ApplyAsync(HttpClient http, CancellationToken ct)
    {
        var roll = Random.Shared.Next(12);
        var name = SeedData.CrowdName(Random.Shared.Next(1000));
        name = roll switch { 0 => $"Hon. {name}", 1 => $"{name} Phantom", _ => name };
        var id = SouthAfricanId.Create(Random.Shared.Next(1955, 2006), Random.Shared.Next(1, 13), Random.Shared.Next(1, 29), Random.Shared.Next(10_000));
        return http.PostAsJsonAsync("onboarding", new { fullName = name, idNumber = id, email = $"new{Random.Shared.Next(100_000)}@example.com" }, ct);
    }

    public static ClientAction? Choose(IReadOnlyDictionary<string, LoadedModule> modules)
    {
        var possible = All.Where(a => modules.ContainsKey(a.Quest)).ToList();
        if (possible.Count == 0) return null;
        var roll = Random.Shared.Next(possible.Sum(a => a.Weight));
        foreach (var action in possible)
        {
            roll -= action.Weight;
            if (roll < 0) return action;
        }
        return possible[^1];
    }
}
