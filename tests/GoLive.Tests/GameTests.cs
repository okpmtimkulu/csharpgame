using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoLive.Quests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace GoLive.Tests;

/// <summary>Plays the game through its API: a new save, tickets through the pipeline into the live bank, and what comes out.</summary>
public sealed class GameTests : IAsyncLifetime
{
    private static readonly QuestCatalog Catalog = QuestCatalog.Load();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "golive-tests", $"game-{Guid.NewGuid():N}");
    private WebApplicationFactory<Program> _studio = null!;
    private HttpClient _http = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _studio = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("GoLive:Data", _folder).UseSetting("ConnectionStrings:Bank", ""));
        _http = _studio.CreateClient();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _studio.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private async Task<JsonElement> PostAsync(string path, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await _http.PostAsJsonAsync(path, body, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
    }

    private Task<JsonElement> ShipAsync(string id, string? code = null) => PostAsync($"/api/quests/{id}/ship", new { code = code ?? Catalog.Find(id)!.Solution });

    private async Task<HttpRequestMessage> AsNaledi(HttpMethod method, string path)
    {
        var token = (await PostAsync("/api/identity/token", new { userId = "naledi" })).GetProperty("token").GetString();
        return new HttpRequestMessage(method, path) { Headers = { { "Authorization", $"Bearer {token}" } } };
    }

    [Fact]
    public async Task A_shipped_ticket_is_live_earns_points_and_unlocks_the_phone()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/bank/health", Ct)).StatusCode);

        var release = await ShipAsync("health");
        Assert.True(release.GetProperty("shipped").GetBoolean());
        Assert.Equal(3, release.GetProperty("award").GetProperty("stars").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/bank/health", Ct)).StatusCode);
        var game = await _http.GetFromJsonAsync<JsonElement>("/api/game", Ct);
        Assert.Equal(104, game.GetProperty("xp").GetInt32());
        Assert.Contains("phone:splash", game.GetProperty("unlocks").EnumerateArray().Select(u => u.GetString()));
    }

    [Fact]
    public async Task Code_that_fails_its_tests_never_reaches_the_bank()
    {
        var release = await ShipAsync("health", Catalog.Find("health")!.Starter);
        Assert.False(release.GetProperty("shipped").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/bank/health", Ct)).StatusCode);
    }

    [Fact]
    public async Task Reading_the_solution_costs_stars()
    {
        await PostAsync("/api/quests/health/solution", new { });
        var award = (await ShipAsync("health")).GetProperty("award");
        Assert.Equal(1, award.GetProperty("stars").GetInt32());
        Assert.Equal(40, award.GetProperty("xp").GetInt32());
    }

    [Fact]
    public async Task A_later_sprint_stays_closed_until_it_is_earned()
    {
        await PostAsync("/api/quests/transfers/ship", new { code = "" }, (HttpStatusCode)423);
        await ShipAsync("health");
        await ShipAsync("accounts");
        Assert.True((await ShipAsync("transfers")).GetProperty("shipped").GetBoolean());
    }

    [Fact]
    public async Task Searching_transactions_ignores_case_as_SQL_Server_does()
    {
        await ShipAsync("transactions");
        using var request = await AsNaledi(HttpMethod.Get, "/bank/accounts/1/transactions?search=truth");
        var page = await (await _http.SendAsync(request, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(page.GetProperty("total").GetInt32() > 0);
    }

    [Fact]
    public async Task A_busy_client_gives_the_analysts_one_alert_and_not_a_pile()
    {
        await PutUnlockAllAsync();
        await ShipAsync("payments");
        await ShipAsync("aml-rules");
        for (var i = 0; i < 14; i++)
        {
            using var request = await AsNaledi(HttpMethod.Post, "/bank/payments");
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            request.Content = JsonContent.Create(new { fromAccountId = 1, beneficiaryId = 1, amount = 10, reference = "Coffee", rail = "instant" });
            Assert.True((await _http.SendAsync(request, Ct)).IsSuccessStatusCode);
        }

        // The rules run in the background. The last payment is the one to wait for.
        JsonElement[] alerts = [];
        for (var i = 0; i < 50 && !alerts.Any(a => a.GetProperty("reason").GetString()!.Contains("14")); i++)
        {
            await Task.Delay(100, Ct);
            alerts = (await _http.GetFromJsonAsync<JsonElement[]>("/api/office/aml", Ct))!.Where(a => a.GetProperty("client").GetString() == "Naledi Dlamini").ToArray();
        }
        Assert.Equal("VELOCITY", Assert.Single(alerts).GetProperty("ruleCode").GetString());
        Assert.Contains("14", alerts[0].GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Another_website_cannot_use_the_studio()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/quests/health/check") { Content = JsonContent.Create(new { code = "" }), Headers = { { "Origin", "https://evil.example" } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(request, Ct)).StatusCode);

        using var rebound = new HttpRequestMessage(HttpMethod.Get, "/api/game") { Headers = { Host = "evil.example" } };
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(rebound, Ct)).StatusCode);
    }

    [Fact]
    public async Task Quest_details_do_not_give_the_answers_away()
    {
        await PutUnlockAllAsync();
        foreach (var quest in Catalog.Quests)
        {
            var text = await _http.GetStringAsync($"/api/quests/{quest.Id}", Ct);
            if (quest.Solution.Length > 0) Assert.DoesNotContain(JsonSerializer.Serialize(quest.Solution)[1..^1], text);
            if (quest.Hints.Count > 0) Assert.DoesNotContain(JsonSerializer.Serialize(quest.Hints[0], JsonSerializerOptions.Web)[1..^1], text);
            if (quest.Review is { } review) Assert.DoesNotContain(review.Findings[0].Title, text);
        }
    }

    private async Task PutUnlockAllAsync() => (await _http.PutAsJsonAsync("/api/game", new { unlockAll = true }, Ct)).EnsureSuccessStatusCode();
}
