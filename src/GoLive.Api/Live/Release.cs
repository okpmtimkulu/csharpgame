using System.Diagnostics;
using System.Security.Cryptography;
using GoLive.Api.Game;
using GoLive.Quests;
using GoLive.Quests.Checks;
using GoLive.Studio.Compilation;
using GoLive.Studio.Hosting;
using GoLive.Studio.Sql;
using GoLive.Studio.Testing;
using Microsoft.AspNetCore.SignalR;

namespace GoLive.Api.Live;

/// <param name="Status">waiting, running, passed, failed or skipped.</param>
public sealed record Stage(string Name, string Status, string? Detail = null, double Seconds = 0);

public sealed record PipelineUpdate(string Quest, IReadOnlyList<Stage> Stages, int CanaryPercent);

/// <summary>Results of a check that ran in the browser, for Angular and HTML tickets.</summary>
public sealed record BrowserCheck(string Name, bool Passed, bool Bonus, string? Message);

public sealed record CheckResult(bool Passed, IReadOnlyList<CodeIssue> Issues, IReadOnlyList<TestOutcome> Tests, QueryRun? Query = null, QueryRun? Baseline = null, IReadOnlyList<Fact>? Facts = null);

public sealed record ReleaseResult(bool Shipped, IReadOnlyList<Stage> Stages, CheckResult Checks, IReadOnlyList<TestOutcome> Regression, Award? Award, Badge? Badge);

/// <summary>Checks the player's work, and takes it to production one stage at a time.</summary>
public sealed class Release(LiveBank bank, GameService game, GameStore store, QuestCatalog catalog, CodeCompiler compiler, LiveMetrics metrics, IHubContext<GameHub> hub, ILogger<Release> log)
{
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public bool IsRunning => _oneAtATime.CurrentCount == 0;

    /// <summary>Runs the checks without releasing anything.</summary>
    public async Task<CheckResult> CheckAsync(Quest quest, string code, CancellationToken ct)
    {
        switch (quest.Kind)
        {
            case "csharp":
                var outcome = compiler.Compile(code, quest.Id, ct);
                if (outcome.Module is null) return new CheckResult(false, outcome.Issues, []);
                var tests = await TestRunner.RunAsync(CSharpChecks.All[quest.Id], [new LoadedModule(outcome.Module)], ct: ct);
                return new CheckResult(tests.All(t => t.Passed || t.Bonus), outcome.Issues, tests);
            case "sql":
                var sql = SqlChecks.Run(quest.Id, code);
                return new CheckResult(Passed(sql), sql.Issues, sql.Tests, sql.Query, sql.Baseline, sql.Facts);
            case "infra":
                var infra = InfraChecks.Run(quest.Id, code);
                return new CheckResult(Passed(infra), infra.Issues, infra.Tests, Facts: infra.Facts);
            default:
                throw new InvalidOperationException($"'{quest.Id}' is not checked on the server.");
        }

        static bool Passed(CheckRun run) => run.Issues.Count == 0 && run.Tests.Count > 0 && run.Tests.All(t => t.Passed || t.Bonus);
    }

    public async Task<ReleaseResult> ShipAsync(Quest quest, string code, string? script, IReadOnlyList<BrowserCheck>? browserChecks, CancellationToken ct)
    {
        await _oneAtATime.WaitAsync(ct);
        try
        {
            return quest.Kind switch
            {
                "csharp" => await ShipCSharpAsync(quest, code, ct),
                "angular" or "web" => await ShipWebAsync(quest, code, script, browserChecks ?? [], ct),
                _ => await ShipFileAsync(quest, code, ct),
            };
        }
        finally { _oneAtATime.Release(); }
    }

    private async Task<ReleaseResult> ShipCSharpAsync(Quest quest, string code, CancellationToken ct)
    {
        var run = new Run(quest.Id, hub, "Build", "Quality gate", "Tests", "Regression", "Image", "Deploy");
        var none = new CheckResult(false, [], []);

        // Build
        await run.StartAsync("Build");
        var outcome = compiler.Compile(code, quest.Id, ct);
        var errors = outcome.Issues.Count(i => i.Severity == "error" && i.Source != "quality");
        if (outcome.Module is null)
        {
            await run.FailAsync("Build", $"{errors} error{(errors == 1 ? "" : "s")}");
            return run.Stopped(none with { Issues = outcome.Issues });
        }
        await run.PassAsync("Build", $"{outcome.Module.Assembly.Length / 1024.0:0.0} KB assembly");

        // Quality gate
        await run.StartAsync("Quality gate");
        var blocking = outcome.Issues.Where(i => i is { Source: "quality", Severity: "error" }).ToList();
        var warnings = outcome.Issues.Count(i => i.Severity == "warning");
        if (blocking.Count > 0)
        {
            await run.FailAsync("Quality gate", $"{blocking[0].Code}: {blocking[0].Message}");
            return run.Stopped(none with { Issues = outcome.Issues }, game.Earn("safety-net"));
        }
        await run.PassAsync("Quality gate", warnings == 0 ? "Nothing to report" : $"{warnings} warning{(warnings == 1 ? "" : "s")}, not blocking");

        // Tests
        var module = new LoadedModule(outcome.Module);
        await run.StartAsync("Tests");
        var tests = await TestRunner.RunAsync(CSharpChecks.All[quest.Id], [module], ct: ct);
        var checks = new CheckResult(tests.All(t => t.Passed || t.Bonus), outcome.Issues, tests);
        if (!checks.Passed)
        {
            await run.FailAsync("Tests", $"{tests.Count(t => !t.Passed && !t.Bonus)} of {tests.Count(t => !t.Bonus)} failed");
            return run.Stopped(checks);
        }
        await run.PassAsync("Tests", $"{tests.Count(t => t.Passed)} passed");

        // Regression: everything that already works must still work with the new code beside it.
        var modules = new Dictionary<string, LoadedModule>(bank.Modules) { [quest.Id] = module };
        var older = bank.Modules.Keys.Where(id => id != quest.Id && id is not (BankHost.LabName or "unit-tests") && CSharpChecks.All.ContainsKey(id)).ToList();
        if (older.Count == 0) await run.SkipAsync("Regression", "Nothing else has shipped yet");
        else
        {
            await run.StartAsync("Regression", $"{older.Count} older ticket{(older.Count == 1 ? "" : "s")}");
            var (suite, all) = SelectRegression(older, store.Read(g => g.Builds));
            var regression = await TestRunner.RunAsync(suite, [.. modules.Where(m => m.Key != BankHost.LabName).Select(m => m.Value)], ct: ct);
            var broken = regression.Where(t => !t.Passed).ToList();
            if (broken.Count > 0)
            {
                await run.FailAsync("Regression", $"{broken.Count} test{(broken.Count == 1 ? "" : "s")} that used to pass now fail{(broken.Count == 1 ? "s" : "")}");
                return run.Stopped(checks, game.Earn("safety-net")) with { Regression = broken };
            }
            await run.PassAsync("Regression", regression.Count == all ? $"{regression.Count} passed" : $"{regression.Count} of {all} tests ran, all passed");
        }

        // Image
        await run.StartAsync("Image");
        var build = store.Update(g => ++g.Builds);
        var digest = Convert.ToHexStringLower(SHA256.HashData(outcome.Module.Assembly))[..12];
        var image = $"kestrel-bank:{build}";
        await run.PassAsync("Image", ImageDetail(image, digest));

        // Deploy
        var deployed = await DeployAsync(run, modules, bank.Statement, build, quest, image, ct);
        if (deployed is not null) return run.Stopped(checks);

        var clean = warnings == 0 && tests.All(t => t.Passed);
        var award = game.Complete(quest, clean, change: p => (p.Shipped, p.Draft) = (code, code));
        return run.Shipped(checks, award);
    }

    /// <summary>
    /// Every older ticket gets its main scenario tested. The rest of the time budget goes to the other tests, taking
    /// turns from one release to the next, so the pipeline stays quick when the bank has grown.
    /// </summary>
    private (IReadOnlyList<BankTestCase> Selected, int All) SelectRegression(IReadOnlyList<string> tickets, int turn)
    {
        const int budget = 36;
        var suites = tickets.Select(id => CSharpChecks.All[id].Where(t => !t.Bonus && t.Kind == TestKind.Integration)
            .Select(t => t with { Name = $"{catalog.Find(id)?.Title}: {t.Name}" }).ToList()).Where(s => s.Count > 0).ToList();
        var main = suites.Select(s => s[0]).ToList();
        var others = suites.SelectMany(s => s.Skip(1)).ToList();
        var room = Math.Clamp(budget - main.Count, 0, others.Count);
        var chosen = Enumerable.Range(0, room).Select(i => others[(turn * budget + i) % others.Count]);
        return ([.. main, .. chosen], main.Count + others.Count);
    }

    /// <summary>What the image stage does depends on whether the player has written a Dockerfile yet.</summary>
    private string ImageDetail(string image, string digest)
    {
        if (ShippedCode("dockerfile") is not { } file) return $"{image}, sha {digest}";
        var size = InfraChecks.Run("dockerfile", file).Facts.FirstOrDefault(f => f.Label == "Image size")?.Value;
        return $"{image}, sha {digest}, {size}";
    }

    private string? ShippedCode(string quest) => store.Read(g => g.Quests.GetValueOrDefault(quest)?.Shipped);

    public int Pods => ShippedCode("kubernetes") is { } yaml ? InfraChecks.Replicas(yaml) : 1;

    /// <summary>Builds the new version beside the old one, tries it, and moves traffic across. Returns the problem, if there is one.</summary>
    private async Task<string?> DeployAsync(Run run, IReadOnlyDictionary<string, LoadedModule> modules, StatementQuery? statement, int build, Quest quest, string image, CancellationToken ct)
    {
        await run.StartAsync("Deploy", "Starting the new version");
        BankHost next;
        try { next = await bank.BuildAsync(modules.Values, statement, build.ToString(System.Globalization.CultureInfo.InvariantCulture), ct); }
        catch (Exception e)
        {
            var problem = $"The new version did not start. {BankHost.Explain(e)}";
            await run.FailAsync("Deploy", problem);
            Record(build, quest, image, "stopped", run.Seconds, problem);
            return problem;
        }

        var failure = await SmokeTestAsync(next, ct);
        foreach (var percent in failure is null && ShippedCode("gitops") is { } yaml ? InfraChecks.CanaryWeights(yaml) : [])
        {
            bank.StartCanary(next, percent);
            await run.StartAsync("Deploy", $"{percent}% of clients on build {build}", percent);
            await Task.Delay(1200, ct);
            failure = await SmokeTestAsync(next, ct);
            var health = metrics.Summary(next.Version);
            if (failure is null && health.Requests > 0 && health.Failures * 5 > health.Requests) failure = $"{health.Failures} of {health.Requests} requests failed.";
            if (failure is not null) break;
        }

        if (failure is not null)
        {
            bank.Abandon(next);
            await run.FailAsync("Deploy", $"Rolled back. {failure}");
            Record(build, quest, image, "rolledBack", run.Seconds, failure);
            return failure;
        }

        bank.Promote(next, modules, statement);
        var pods = Pods;
        await run.PassAsync("Deploy", $"Build {build} is live{(pods > 1 ? $" on {pods} pods" : "")}");
        Record(build, quest, image, "live", run.Seconds);
        return null;
    }

    /// <summary>Calls every endpoint that needs no input. A crash here means nobody else gets to see it.</summary>
    private static async Task<string?> SmokeTestAsync(BankHost host, CancellationToken ct)
    {
        using var http = host.CreateClient(Persona.Crowd(0));
        foreach (var route in host.Routes.Where(r => r is { Method: "GET" } && !r.Pattern.Contains('{') && r.Module != BankHost.LabName))
        {
            using var response = await http.GetAsync(route.Pattern.TrimStart('/'), ct);
            if ((int)response.StatusCode == 500) return $"GET {route.Pattern} crashed in the smoke test.";
        }
        return null;
    }

    private void Record(int build, Quest quest, string image, string status, double seconds, string? note = null) => store.Update(g =>
    {
        if (status == "live") g.Deployments = [.. g.Deployments.Select(d => d.Status == "live" ? d with { Status = "retired" } : d)];
        g.Deployments.Insert(0, new Deployment(build, quest.Id, quest.Title, image, DateTime.UtcNow, status, Math.Round(seconds, 1), note));
        if (g.Deployments.Count > 40) g.Deployments.RemoveRange(40, g.Deployments.Count - 40);
    });

    private async Task<ReleaseResult> ShipWebAsync(Quest quest, string code, string? script, IReadOnlyList<BrowserCheck> browserChecks, CancellationToken ct)
    {
        var run = new Run(quest.Id, hub, "Build", "Browser tests", "Publish");
        await run.StartAsync("Build");
        await run.PassAsync("Build", quest.Kind == "angular" ? $"{(script ?? "").Length / 1024.0:0.0} KB of JavaScript" : $"{code.Length / 1024.0:0.0} KB of HTML and CSS");

        await run.StartAsync("Browser tests");
        var tests = browserChecks.Select(c => new TestOutcome(c.Name, "Browser", c.Passed, c.Bonus, c.Message, 0, [], [])).ToList();
        var checks = new CheckResult(tests.Count > 0 && tests.All(t => t.Passed || t.Bonus), [], tests);
        if (!checks.Passed)
        {
            await run.FailAsync("Browser tests", $"{tests.Count(t => !t.Passed && !t.Bonus)} failed");
            return run.Stopped(checks);
        }
        await run.PassAsync("Browser tests", $"{tests.Count(t => t.Passed)} passed");

        await run.StartAsync("Publish");
        var build = store.Update(g => ++g.Builds);
        Record(build, quest, $"kestrel-web:{build}", "live", run.Seconds);
        await run.PassAsync("Publish", $"kestrel-web:{build} is live");
        var award = game.Complete(quest, tests.All(t => t.Passed), change: p => (p.Shipped, p.Draft, p.Script) = (code, code, script));
        return run.Shipped(checks, award);
    }

    private async Task<ReleaseResult> ShipFileAsync(Quest quest, string code, CancellationToken ct)
    {
        var last = quest.Kind == "sql" ? "Migrate" : "Apply";
        var run = new Run(quest.Id, hub, "Parse", quest.Kind == "sql" ? "Tests" : "Policy checks", last);
        var second = run.Stages[1].Name;

        await run.StartAsync("Parse");
        var checks = await CheckAsync(quest, code, ct);
        if (checks.Issues.Count > 0)
        {
            await run.FailAsync("Parse", $"Line {checks.Issues[0].Line}: {checks.Issues[0].Message}");
            return run.Stopped(checks);
        }
        await run.PassAsync("Parse", quest.File);

        await run.StartAsync(second);
        if (!checks.Passed)
        {
            await run.FailAsync(second, $"{checks.Tests.Count(t => !t.Passed && !t.Bonus)} failed");
            return run.Stopped(checks);
        }
        await run.PassAsync(second, $"{checks.Tests.Count(t => t.Passed)} passed");

        await run.StartAsync(last);
        try
        {
            if (quest.Id == "sql-statement")
            {
                var build = store.Update(g => ++g.Builds);
                if (await DeployAsync(new Run(quest.Id, hub, "Deploy") { Silent = true }, bank.Modules, SqlLab.ToStatement(code), build, quest, $"kestrel-bank:{build}", ct) is { } problem)
                {
                    await run.FailAsync(last, problem);
                    return run.Stopped(checks);
                }
            }
            else if (quest.Kind == "sql") await bank.MigrateAsync(code, ct);
        }
        catch (Exception e) when (e is System.Data.Common.DbException)
        {
            log.LogWarning(e, "The migration for {Ticket} failed", quest.Id);
            await run.FailAsync(last, e.Message);
            return run.Stopped(checks);
        }
        await run.PassAsync(last, quest.Kind == "sql" ? $"Applied to {bank.DatabaseName}" : "Desired state recorded");
        var award = game.Complete(quest, checks.Tests.All(t => t.Passed), change: p => (p.Shipped, p.Draft) = (code, code));
        return run.Shipped(checks, award);
    }

    /// <summary>Puts the player's scratch module online under /lab.</summary>
    public async Task<CheckResult> DeployLabAsync(string code, CancellationToken ct)
    {
        await _oneAtATime.WaitAsync(ct);
        try
        {
            var outcome = compiler.Compile(code, BankHost.LabName, ct);
            if (outcome.Module is null) return new CheckResult(false, outcome.Issues, []);
            var modules = new Dictionary<string, LoadedModule>(bank.Modules) { [BankHost.LabName] = new LoadedModule(outcome.Module) };
            try
            {
                var next = await bank.BuildAsync(modules.Values, bank.Statement, bank.Version, ct);
                bank.Promote(next, modules, bank.Statement);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return new CheckResult(false, [.. outcome.Issues, new CodeIssue("error", "compiler", "START", $"The bank did not start with this module. {BankHost.Explain(e)}", 1, 1, 1, 2)], []);
            }
            store.Update(g => (g.Lab, g.LabDeployed) = (code, true));
            return new CheckResult(true, outcome.Issues, []);
        }
        finally { _oneAtATime.Release(); }
    }

    /// <summary>Follows the stages of one release and tells the browser about each step.</summary>
    private sealed class Run(string quest, IHubContext<GameHub> hub, params string[] names)
    {
        // Fast stages would flash past. A short rest makes the pipeline readable.
        private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(260);
        private readonly Stage[] _stages = [.. names.Select(n => new Stage(n, "waiting"))];
        private readonly Stopwatch _total = Stopwatch.StartNew();
        private long _started;
        private int _canary;

        public bool Silent { get; init; }
        public IReadOnlyList<Stage> Stages => _stages;
        public double Seconds => _total.Elapsed.TotalSeconds;

        public Task StartAsync(string name, string? detail = null, int canary = 0)
        {
            if (Current(name).Status != "running") _started = Stopwatch.GetTimestamp();
            _canary = canary;
            return SetAsync(name, "running", detail, 0);
        }

        public async Task PassAsync(string name, string detail)
        {
            var spent = Stopwatch.GetElapsedTime(_started);
            _canary = 0;
            if (!Silent && spent < Beat) await Task.Delay(Beat - spent);
            await SetAsync(name, "passed", detail, spent.TotalSeconds);
        }

        public Task FailAsync(string name, string detail) { _canary = 0; return SetAsync(name, "failed", detail, Stopwatch.GetElapsedTime(_started).TotalSeconds); }
        public Task SkipAsync(string name, string detail) => SetAsync(name, "skipped", detail, 0);

        public ReleaseResult Stopped(CheckResult checks, Badge? badge = null) => new(false, [.. _stages], checks, [], null, badge);
        public ReleaseResult Shipped(CheckResult checks, Award award) => new(true, [.. _stages], checks, [], award, null);

        private Stage Current(string name) => _stages.First(s => s.Name == name);

        private Task SetAsync(string name, string status, string? detail, double seconds)
        {
            var i = Array.FindIndex(_stages, s => s.Name == name);
            _stages[i] = new Stage(name, status, detail, Math.Round(seconds, 2));
            return Silent ? Task.CompletedTask : hub.Clients.All.SendAsync("pipeline", new PipelineUpdate(quest, [.. _stages], _canary));
        }
    }
}
