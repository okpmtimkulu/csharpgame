using System.Text.RegularExpressions;
using GoLive.Studio.Infra;

namespace GoLive.Quests.Checks;

/// <summary>
/// Policy checks for infrastructure files. The same idea as Azure Policy, Checkov or Conftest: read the file, and ask questions of it.
/// </summary>
public static partial class InfraChecks
{
    public static CheckRun Run(string questId, string source)
    {
        var checks = new CheckList("Policy");
        try
        {
            IReadOnlyList<Fact> facts = questId switch
            {
                "dockerfile" => Docker(checks, source),
                "pipeline" => Pipeline(checks, source),
                "kubernetes" => Kubernetes(checks, source),
                "bicep" => Bicep(checks, source),
                "terraform" => Terraform(checks, source),
                "gitops" => GitOps(checks, source),
                _ => throw new ArgumentOutOfRangeException(nameof(questId), questId, "There are no infrastructure checks for this ticket."),
            };
            return new CheckRun([], checks.Outcomes) { Facts = facts };
        }
        catch (ConfigSyntaxException e) { return CheckRun.Unreadable(e.Message, e.Line); }
    }

    [GeneratedRegex("passw|pwd|secret|token|api_?key|connection_?string", RegexOptions.IgnoreCase)] private static partial Regex SecretName();
    [GeneratedRegex(@"(passw\w*|pwd|secret|token|api_?key)\s*[=:]\s*['""]?(?!\$|\{|<)[^\s'"";,]{4,}", RegexOptions.IgnoreCase)] private static partial Regex SecretValue();

    private static bool IsMain(string branch) => branch is "main" or "refs/heads/main";

    /// <summary>The tag of an image, or null when it has none. A digest counts as a tag.</summary>
    private static string? TagOf(string image)
    {
        if (image.Contains("@sha256:", StringComparison.Ordinal)) return "digest";
        var name = image[(image.LastIndexOf('/') + 1)..];
        return name.IndexOf(':') is var colon and >= 0 ? name[(colon + 1)..] : null;
    }

    // ---- Dockerfile ----

    private static List<Fact> Docker(CheckList checks, string source)
    {
        var stages = DockerFile.Parse(source);
        var final = stages[^1];
        var aliases = stages.Select(s => s.Alias).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var build = stages.FirstOrDefault(s => s.Image.Contains("dotnet/sdk", StringComparison.Ordinal));
        var baseImage = final.Image;
        while (stages.FirstOrDefault(s => string.Equals(s.Alias, baseImage, StringComparison.OrdinalIgnoreCase)) is { } parent && parent != final) baseImage = parent.Image;

        checks.Add("Build and run are separate stages", false,
            (stages.Count < 2, "There is one stage, so everything the build needed also goes to production. Add a second FROM."),
            (build is null, "No stage uses the .NET SDK image, so nothing can compile the code."),
            (!baseImage.Contains("dotnet/aspnet", StringComparison.Ordinal), $"The last stage is what ships, and it is built on {baseImage}. Use mcr.microsoft.com/dotnet/aspnet."),
            (!final.All("COPY").Any(c => c.Arguments.StartsWith("--from=", StringComparison.Ordinal)), "The last stage never copies the published app from the build stage. Use COPY --from=build."),
            (!stages.Any(s => s.All("RUN").Any(r => r.Arguments.Contains("dotnet publish", StringComparison.Ordinal))), "Nothing runs dotnet publish."));

        var untagged = stages.FirstOrDefault(s => !aliases.Contains(s.Image) && TagOf(s.Image) is null or "latest" or "");
        checks.Add("Every image has a version tag", untagged is null ? null : $"{untagged.Image} means 'whatever is newest today'. The same Dockerfile could build something else tomorrow.");

        var steps = build?.Instructions.ToList() ?? [];
        var restore = steps.FindIndex(i => i.Name == "RUN" && i.Arguments.Contains("dotnet restore", StringComparison.Ordinal));
        var copyAll = steps.FindIndex(i => i.Name is "COPY" or "ADD" && i.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [.., "." or "./", _]);
        var copyProject = steps.FindIndex(i => i.Name is "COPY" && i.Arguments.Contains(".csproj", StringComparison.Ordinal));
        checks.Add("Packages are restored before the source is copied", false,
            (restore < 0, "There is no separate RUN dotnet restore."),
            (copyProject < 0 || copyProject > restore, "Copy the .csproj file before you restore. It lists the packages."),
            (copyAll >= 0 && copyAll < restore, "COPY . . comes before the restore, so any change to any file throws the package layer away."));

        var users = final.All("USER").Select(u => u.Arguments).ToList();
        var rootless = baseImage.Contains("chiseled", StringComparison.Ordinal) || baseImage.Contains("distroless", StringComparison.Ordinal);
        checks.Add("It does not run as root", false,
            (users is [.., "root" or "0" or "0:0" or "root:root"], "The last USER instruction is root."),
            (users.Count == 0 && !rootless, "There is no USER instruction in the last stage, so the app runs as root. Add USER $APP_UID."));

        var secret = stages.SelectMany(s => s.Instructions).FirstOrDefault(i =>
            (i.Name is "ENV" or "ARG" or "LABEL" && SecretName().IsMatch(i.Arguments)) || (i.Name == "RUN" && SecretValue().IsMatch(i.Arguments)));
        checks.Add("No secrets in the file", secret is null ? null : $"Line {secret.Line} puts a secret into the image. Anyone who can pull the image can read it with docker history.");

        var entry = final.Instructions.LastOrDefault(i => i.Name == "ENTRYPOINT") ?? final.Instructions.LastOrDefault(i => i.Name == "CMD");
        checks.Add("The app receives the stop signal", false,
            (entry is null, "There is no ENTRYPOINT, so the container does not know what to run."),
            (entry is not null && !entry.Arguments.StartsWith('['), "This form starts a shell, and the shell starts your app. Kubernetes tells the shell to stop, and your app never hears about it. Use [\"dotnet\", \"Kestrel.Bank.dll\"]."),
            (entry is not null && !entry.Arguments.Contains("Kestrel.Bank", StringComparison.Ordinal), "The entry point should start Kestrel.Bank.dll."));

        checks.Add("No shell in the image, and SQL Server still works", true,
            (!rootless, "Use a tag with 'chiseled', such as 10.0-noble-chiseled-extra."),
            (!baseImage.Contains("extra", StringComparison.Ordinal), "The plain chiseled image has no ICU, the culture data. The SQL Server driver throws 'Globalization Invariant Mode is not supported' at the first connection. Use 10.0-noble-chiseled-extra."));

        var size = baseImage.Contains("/sdk", StringComparison.Ordinal) ? "about 1.3 GB" : baseImage.Contains("extra", StringComparison.Ordinal) ? "about 240 MB" : rootless || baseImage.Contains("alpine", StringComparison.Ordinal) ? "about 180 MB" : "about 340 MB";
        return [new Fact("Image size", size, "about 1.3 GB"), new Fact("Runs as", users is [.., "root"] || (users.Count == 0 && !rootless) ? "root" : "app", "root"), new Fact("Stages", stages.Count.ToString(), "1")];
    }

    // ---- Azure Pipelines ----

    private sealed record PipelineStep(ConfigNode Node, string Stage, string Job, bool JobWaits)
    {
        public string Task => Node.Get("task").Text;
        public string Script => Node.Get("script").Exists ? Node.Get("script").Text : Node.Get("bash").Exists ? Node.Get("bash").Text : Node.Get("pwsh").Text;
        public bool Is(string task) => Task.StartsWith(task + "@", StringComparison.OrdinalIgnoreCase);
        public string Input(string name) => Node.Get("inputs").Map?.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value?.Text ?? "";
    }

    private static List<Fact> Pipeline(CheckList checks, string source)
    {
        var root = YamlFile.Parse(source) is [var first, ..] ? first : ConfigNode.Missing;
        var stages = root.Get("stages").Items.Where(s => s.Get("stage").Exists).ToList();
        if (stages.Count == 0) throw new ConfigSyntaxException("The file has no stages.", 1);

        var steps = stages.SelectMany(s => s.Get("jobs").Items.SelectMany(j => j.Named("steps").SelectMany(list => list.Items)
            .Select(step => new PipelineStep(step, s.Get("stage").Text, (j.Get("job").Exists ? j.Get("job") : j.Get("deployment")).Text, j.Get("dependsOn").Exists)))).ToList();

        var trigger = root.Get("trigger");
        var branches = (trigger.Get("branches.include") is { Exists: true } include ? include : trigger).Items.Select(i => i.Text).ToList();
        checks.Add("It runs when main changes, and only then", false,
            (branches.Count == 0 || branches is ["none"], "Nothing starts this pipeline. Add main to the trigger."),
            (!branches.All(IsMain), $"It runs for {string.Join(", ", branches.Where(b => !IsMain(b)).Select(b => $"'{b}'"))}. Only main should reach production."));

        var package = steps.FindIndex(s => (s.Is("Docker") && s.Input("command").Contains("push", StringComparison.OrdinalIgnoreCase)) || s.Script.Contains("docker push", StringComparison.Ordinal));
        checks.Add("The .NET tests run before anything is packaged", TestProblem(
            s => (s.Is("DotNetCoreCLI") && s.Input("command").Equals("test", StringComparison.OrdinalIgnoreCase)) || s.Script.Contains("dotnet test", StringComparison.Ordinal), "dotnet test"));
        checks.Add("The Angular tests run before anything is packaged", TestProblem(
            s => Regex.IsMatch(s.Script, @"npm (run )?test|ng test") || (s.Is("Npm") && s.Input("customCommand").Contains("test", StringComparison.Ordinal)), "npm test"));

        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var groups = new List<string>();
        foreach (var node in root.Named("variables"))
        {
            foreach (var (name, value) in node.Map ?? []) variables[name] = value.Text;
            foreach (var item in node.List ?? [])
            {
                if (item.Get("group").Exists) groups.Add(item.Get("group").Text);
                if (item.Get("name").Exists) variables[item.Get("name").Text] = item.Get("value").Text;
            }
        }
        var tags = package < 0 ? "" : Expand(steps[package].Input("tags") + steps[package].Script, variables);
        checks.Add("The image is tagged with the build id", false,
            (package < 0, "Nothing builds and pushes an image."),
            (!tags.Contains("$(Build.BuildId)", StringComparison.OrdinalIgnoreCase), "Set tags to $(Build.BuildId), so you can always tell which build is running."),
            (Regex.IsMatch(Expand(source, variables), @"(tags:\s*|:)latest\b"), "'latest' is still in the file. After two deployments nobody knows which one it means."));

        var deploy = stages.Find(s => s.Named("deployment").Any()) ?? (stages.Count > 1 ? stages[^1] : null);
        var buildStage = package < 0 ? stages[0].Get("stage").Text : steps[package].Stage;
        var dependsOn = deploy?.Get("dependsOn");
        var condition = deploy?.Get("condition").Text ?? "";
        checks.Add("The Deploy stage waits for Build, and only runs for main", false,
            (deploy is null || deploy.Get("stage").Text == buildStage, "Deploying needs a stage of its own."),
            (dependsOn is { Exists: true } d && !d.Items.Any(i => i.Text == buildStage), $"dependsOn does not mention '{buildStage}'."),
            (!condition.Contains("Build.SourceBranch", StringComparison.OrdinalIgnoreCase) || !condition.Contains("main", StringComparison.Ordinal), "Someone can start this pipeline by hand for any branch. Add a condition on Build.SourceBranch."),
            (!condition.Contains("succeeded()", StringComparison.OrdinalIgnoreCase), "Your own condition replaces the standard one, so this stage now runs even when Build failed. Wrap it: and(succeeded(), ...)."));

        var deployment = deploy?.Named("jobs").SelectMany(j => j.Items).FirstOrDefault(j => j.Get("deployment").Exists);
        checks.Add("Deploying can ask for approval", false,
            (deployment is null, "This is an ordinary job. Use 'deployment: Production', which knows about environments and keeps a history."),
            (deployment is not null && !deployment.Get("environment").Exists, "The deployment job has no environment. Approvals are set up on the environment."),
            (deployment is not null && !deployment.Get("strategy").Exists, "A deployment job needs a strategy, such as runOnce."));

        var leaked = variables.FirstOrDefault(v => SecretName().IsMatch(v.Key) && v.Value.Length > 0 && !v.Value.StartsWith('$')).Key;
        checks.Add("Secrets come from a variable group", false,
            (leaked is not null, $"'{leaked}' is written in the file, and so in the history of the repository."),
            (SecretValue().IsMatch(source), "There is still a secret written in the file."),
            (groups.Count == 0, "Link a variable group with '- group: kestrel-production'."));

        checks.Add("Code coverage is published", steps.Any(s => s.Is("PublishCodeCoverageResults")) ? null : "Add the PublishCodeCoverageResults@2 task after the tests.", bonus: true);
        return [new Fact("Stages", string.Join(" → ", stages.Select(s => s.Get("stage").Text))), new Fact("Steps", steps.Count.ToString(), "3"), new Fact("Approval", deployment?.Get("environment").Exists == true ? "Can be required" : "None", "None")];

        string? TestProblem(Func<PipelineStep, bool> isTest, string command)
        {
            var at = steps.FindIndex(s => isTest(s));
            if (at < 0) return $"Nothing runs {command}.";
            if (package < 0) return null;
            if (at > package) return $"{command} runs after the image has been pushed. By then it is too late to stop it.";
            return steps[at].Stage == steps[package].Stage && steps[at].Job != steps[package].Job && !steps[package].JobWaits
                ? $"The jobs '{steps[at].Job}' and '{steps[package].Job}' run side by side. Add dependsOn, or put the steps in one job." : null;
        }
    }

    private static string Expand(string text, Dictionary<string, string> variables)
    {
        foreach (var (name, value) in variables) text = text.Replace($"$({name})", value, StringComparison.OrdinalIgnoreCase);
        return text;
    }

    // ---- Kubernetes ----

    private static List<Fact> Kubernetes(CheckList checks, string source)
    {
        var deployment = YamlFile.Parse(source).FirstOrDefault(d => d.Get("kind").Text == "Deployment")
            ?? throw new ConfigSyntaxException("There is no document with kind: Deployment.", 1);
        var spec = deployment.Get("spec");
        var pod = spec.Get("template.spec");
        var container = pod.Get("containers.0");
        if (!container.Exists) throw new ConfigSyntaxException("spec.template.spec.containers is empty.", deployment.Line);

        var labels = spec.Get("template.metadata.labels").Map ?? [];
        var selector = spec.Get("selector.matchLabels").Map ?? [];
        checks.Add("The deployment finds its own pods", false,
            (deployment.Get("apiVersion").Text != "apps/v1", "A Deployment belongs to apiVersion apps/v1."),
            (selector.Count == 0 || selector.Any(s => labels.GetValueOrDefault(s.Key)?.Text != s.Value.Text), "selector.matchLabels must match the labels in the template."));

        var replicas = spec.Get("replicas").Int ?? 1;
        checks.Add("At least 3 replicas", replicas >= 3 ? null : $"There {(replicas == 1 ? "is 1 replica. One restart, and the bank is closed" : $"are {replicas} replicas. With one down for an update, a second failure closes the bank")}.");

        checks.Add("Kubernetes knows when a pod is ready", Probe("readinessProbe"));
        checks.Add("Kubernetes knows when a pod is stuck", Probe("livenessProbe"));

        var resources = container.Get("resources");
        checks.Add("It asks for what it needs, and stops there", false,
            (!resources.Get("requests.cpu").Exists || !resources.Get("requests.memory").Exists, "Without requests for cpu and memory, Kubernetes guesses where the pod fits."),
            (!resources.Get("limits.memory").Exists, "Without a memory limit, one leak can take every other app on the machine down."));

        var update = spec.Get("strategy.rollingUpdate");
        checks.Add("A deployment never reduces capacity", false,
            (spec.Get("strategy.type").Text == "Recreate", "Recreate stops every old pod before it starts a new one."),
            (update.Get("maxUnavailable").Value is not ("0" or "0%"), "Set maxUnavailable to 0. The default lets a quarter of your pods go missing during an update."),
            (update.Get("maxSurge").Value is "0" or "0%", "maxSurge and maxUnavailable cannot both be 0, because then nothing can move."));

        var env = container.Get("env").Items;
        var literal = env.FirstOrDefault(e => SecretName().IsMatch(e.Get("name").Text) && e.Get("value").Exists);
        var reference = env.FirstOrDefault(e => SecretName().IsMatch(e.Get("name").Text))?.Get("valueFrom.secretKeyRef");
        var bulk = container.Get("envFrom").Items.Any(e => e.Get("secretRef.name").Exists);
        checks.Add("The password comes from a Secret", false,
            (literal is not null, $"{literal?.Get("name").Text} has its value written in the file. Use valueFrom.secretKeyRef."),
            (!bulk && reference is null, "The app still needs Database__Password. Read it from a Secret."),
            (!bulk && reference is not null && !(reference.Get("name").Exists && reference.Get("key").Exists), "secretKeyRef needs a name and a key."));

        checks.Add("The container has no special rights", false,
            (!Setting("runAsNonRoot").IsTrue, "Set runAsNonRoot: true. Kubernetes then refuses to start an image that runs as root."),
            (!container.Get("securityContext.allowPrivilegeEscalation").IsFalse, "Set allowPrivilegeEscalation: false on the container."),
            (container.Get("securityContext.privileged").IsTrue, "privileged: true gives the container the whole machine."));

        var image = container.Get("image").Text;
        checks.Add("The image has an exact tag", TagOf(image) is not (null or "" or "latest") ? null : $"{image} can be a different version on each machine.");

        checks.Add("Read-only disk, and spread over zones", true,
            (!container.Get("securityContext.readOnlyRootFilesystem").IsTrue, "Set readOnlyRootFilesystem: true, so an attacker has nowhere to put a file."),
            (!pod.Get("topologySpreadConstraints").Exists && !pod.Get("affinity.podAntiAffinity").Exists, "All replicas may land in the same zone. Add topologySpreadConstraints."));
        return
        [
            new Fact("Pods", replicas.ToString(), "1"),
            new Fact("Memory limit", resources.Get("limits.memory") is { Exists: true } m ? m.Text : "none", "none"),
            new Fact("Missing during an update", update.Get("maxUnavailable") is { Exists: true } u ? u.Text : "up to 25%", "all of them"),
        ];

        ConfigNode Setting(string name) => container.Get($"securityContext.{name}") is { Exists: true } own ? own : pod.Get($"securityContext.{name}");

        string? Probe(string name)
        {
            var probe = container.Get(name);
            if (!probe.Exists) return $"There is no {name}.";
            var get = probe.Get("httpGet");
            if (!get.Exists) return $"The {name} should call the app over HTTP, with httpGet.";
            if (get.Get("path").Text != "/health") return $"The {name} calls '{get.Get("path").Text}'. Your health endpoint is /health.";
            var port = get.Get("port").Text;
            var named = container.Get("ports").Items.Any(p => p.Get("name").Text == port && p.Get("containerPort").Int == 8080);
            return port == "8080" || named ? null : $"The {name} uses port {port}, and the app listens on 8080.";
        }
    }

    // ---- Bicep ----

    private static List<Fact> Bicep(CheckList checks, string source)
    {
        var blocks = BlockFile.ParseBicep(source);
        var resources = blocks.Where(b => b.Keyword == "resource" && b.Labels.Count >= 2).ToList();
        var app = Find("Microsoft.Web/sites");
        var sql = Find("Microsoft.Sql/servers");
        var db = Find("Microsoft.Sql/servers/databases");
        if (app is null) throw new ConfigSyntaxException("There is no Microsoft.Web/sites resource. The bank needs its web app.", 1);
        if (sql is null) throw new ConfigSyntaxException("There is no Microsoft.Sql/servers resource. The bank needs its database server.", 1);

        var site = app.Get("properties.siteConfig");
        checks.Add("The web app only speaks modern HTTPS", false,
            (!app.Get("properties.httpsOnly").IsTrue, "Add httpsOnly: true to the properties of the web app."),
            (site.Get("minTlsVersion").Value is not ("1.2" or "1.3"), "Set minTlsVersion to '1.2' in siteConfig."),
            (site.Get("ftpsState").Value != "Disabled", "FTP is still open for uploading files. Set ftpsState to 'Disabled'."));
        checks.Add("The web app has an identity of its own", false,
            (app.Get("properties.identity").Exists, "identity goes next to properties, not inside it."),
            (!app.Get("identity.type").Value.Contains("SystemAssigned", StringComparison.Ordinal), "Add identity: { type: 'SystemAssigned' }, and it can sign in to the database without a password."));
        checks.Add("Azure checks its health", site.Get("healthCheckPath").Value == "/health" ? null : "Set healthCheckPath to '/health'. Azure then takes an instance that stops answering out of rotation.");

        var admin = sql.Get("properties.administrators");
        checks.Add("The database server is not on the public internet", false,
            (sql.Get("properties.publicNetworkAccess").Value != "Disabled", "Set publicNetworkAccess to 'Disabled'. The default lets the whole internet knock."),
            (sql.Get("properties.minimalTlsVersion").Value is not ("1.2" or "1.3"), "Set minimalTlsVersion to '1.2'."));
        checks.Add("Only Microsoft Entra sign-ins", false,
            (sql.Get("properties.administratorLoginPassword").Exists || sql.Get("properties.administratorLogin").Exists, "The server still has a SQL login with a password. Remove both properties."),
            (!admin.Exists, "Add an administrators block that names an Entra group."),
            (!admin.Get("azureADOnlyAuthentication").IsTrue, "Set azureADOnlyAuthentication: true, so nobody can add a password later."));
        checks.Add("The database belongs to the server", false,
            (db is null, "There is a server and no database. Add a Microsoft.Sql/servers/databases resource."),
            (db is not null && db.Get("parent").Text != sql.Labels[0], $"Set parent: {sql.Labels[0]}, so Bicep creates the server first."));

        var parameters = blocks.Where(b => b.Keyword == "param").Select(b => b.Labels.FirstOrDefault() ?? "").ToHashSet();
        var fixedPlace = resources.FirstOrDefault(r => r.Get("location").Exists && !parameters.Contains(r.Get("location").Text));
        checks.Add("The region is a parameter", false,
            (!parameters.Contains("location"), "Add param location string = resourceGroup().location."),
            (fixedPlace is not null, $"'{fixedPlace?.Labels[0]}' still has its region written in: {fixedPlace?.Get("location").Text}."));
        checks.Add("No password in the file", SecretValue().IsMatch(source) ? "There is a password in the file." : null);
        checks.Add("One instance may fail", Find("Microsoft.Web/serverfarms")?.Get("sku.capacity").Int >= 2 ? null : "Give the plan a capacity of 2 or more.", bonus: true);
        return
        [
            new Fact("Resources", resources.Count.ToString(), "3"),
            new Fact("Passwords", SecretValue().IsMatch(source) ? "1" : "0", "1"),
            new Fact("Database reachable from the internet", sql.Get("properties.publicNetworkAccess").Value == "Disabled" ? "No" : "Yes", "Yes"),
        ];

        ConfigBlock? Find(string type) => resources.FirstOrDefault(r => r.Labels[1].Split('@')[0].Equals(type, StringComparison.OrdinalIgnoreCase));
    }

    // ---- Terraform ----

    private static List<Fact> Terraform(CheckList checks, string source)
    {
        var blocks = BlockFile.ParseTerraform(source);
        var settings = blocks.FirstOrDefault(b => b.Keyword == "terraform");
        var provider = settings?.Get("required_providers.azurerm");
        checks.Add("The provider is pinned to a version", false,
            (provider is not { Exists: true }, "Add a terraform block with required_providers, and azurerm in it."),
            (provider?.Get("source").Value != "hashicorp/azurerm", "Set source to \"hashicorp/azurerm\"."),
            (provider?.Get("version").Exists != true, "Add a version such as \"~> 4.0\". Otherwise a new major version can break the next run."));
        var backend = settings?.Get("backend");
        checks.Add("State is shared and locked", backend is { Exists: true, Label: "azurerm" } ? null : "State still lives in a file on the laptop that runs this. Add backend \"azurerm\" inside the terraform block.");

        var bus = Find("azurerm_servicebus_namespace") ?? throw new ConfigSyntaxException("There is no azurerm_servicebus_namespace resource.", 1);
        checks.Add("The Service Bus namespace supports topics", false,
            (bus.Get("sku").Value is not ("Standard" or "Premium"), $"The {bus.Get("sku").Value} tier only has queues. Topics start at Standard."),
            (bus.Get("minimum_tls_version") is { Exists: true } tls && tls.Value is not ("1.2" or "1.3"), "minimum_tls_version should be \"1.2\"."));

        var topic = blocks.FirstOrDefault(b => b.Labels is ["azurerm_servicebus_topic", ..] && b.Get("name").Value == "card-transactions");
        var subscription = blocks.FirstOrDefault(b => b.Labels is ["azurerm_servicebus_subscription", ..] && b.Get("name").Value == "rewards");
        checks.Add("There is a card-transactions topic", false,
            (topic is null, "Add an azurerm_servicebus_topic with the name \"card-transactions\"."),
            (topic is not null && topic.Get("namespace_id").Text != $"azurerm_servicebus_namespace.{bus.Labels[1]}.id", "namespace_id should refer to the namespace in this file, so Terraform knows the order."));
        checks.Add("The rewards function has a subscription", false,
            (subscription is null, "Add an azurerm_servicebus_subscription with the name \"rewards\"."),
            (subscription is not null && topic is not null && subscription.Get("topic_id").Text != $"azurerm_servicebus_topic.{topic.Labels[1]}.id", "topic_id should refer to the topic in this file."));
        checks.Add("A bad message ends up in the dead-letter queue", false,
            (subscription is null, "There is no subscription yet."),
            (subscription?.Get("max_delivery_count").Int is not (>= 1 and <= 10), "Set max_delivery_count to 10 or fewer. After that many tries, the message moves aside."),
            (subscription?.Get("dead_lettering_on_message_expiration").IsTrue != true, "Set dead_lettering_on_message_expiration = true, or old messages vanish without a trace."));

        var vault = Find("azurerm_key_vault");
        checks.Add("The key vault is hard to lose and easy to audit", false,
            (vault is null, "The key vault is gone. Put it back."),
            (vault?.Get("purge_protection_enabled").IsTrue != true, "Set purge_protection_enabled = true. Without it, one wrong click deletes every secret for good."),
            (vault?.Get("rbac_authorization_enabled").IsTrue != true && vault?.Get("enable_rbac_authorization").IsTrue != true, "Set rbac_authorization_enabled = true, so access is managed in one place with everything else."));

        var hasVariable = blocks.Any(b => b.Keyword == "variable" && b.Labels is ["location"]);
        var fixedPlace = blocks.FirstOrDefault(b => b.Keyword == "resource" && b.Get("location") is { Exists: true } l && l.Text != "var.location");
        checks.Add("The region is a variable", false,
            (!hasVariable, "Add variable \"location\" { type = string }."),
            (fixedPlace is not null, $"{fixedPlace?.Labels[0]} still has its region written in: {fixedPlace?.Get("location").Text}."));
        checks.Add("Only managed identities can connect", bus.Get("local_auth_enabled").IsFalse ? null : "Set local_auth_enabled = false on the namespace. Connection strings with a shared key stop working, and nobody can leak one.", bonus: true);
        return
        [
            new Fact("Resources", blocks.Count(b => b.Keyword == "resource").ToString(), "2"),
            new Fact("State", backend is { Exists: true } ? "Azure Storage" : "one laptop", "one laptop"),
            new Fact("Tries before dead-letter", subscription?.Get("max_delivery_count").Text is { Length: > 0 } n ? n : "none"),
        ];

        ConfigBlock? Find(string type) => blocks.FirstOrDefault(b => b.Keyword == "resource" && b.Labels.Count == 2 && b.Labels[0] == type);
    }

    // ---- GitOps ----

    private static List<Fact> GitOps(CheckList checks, string source)
    {
        var documents = YamlFile.Parse(source);
        var application = documents.FirstOrDefault(d => d.Get("kind").Text == "Application") ?? throw new ConfigSyntaxException("There is no document with kind: Application.", 1);
        var git = application.Get("spec.source");
        checks.Add("Production follows the main branch", false,
            (!IsMain(git.Get("targetRevision").Text), $"targetRevision is '{git.Get("targetRevision").Text}'. Name the branch: main."),
            (git.Get("path").Text.Trim('/') != "k8s/overlays/production", $"The path is '{git.Get("path").Text}', which also holds the files for test. Use k8s/overlays/production."));
        var automated = application.Get("spec.syncPolicy.automated");
        checks.Add("Git wins, on its own", false,
            (!automated.Exists, "Someone still has to press Sync. Add syncPolicy: automated."),
            (!automated.Get("prune").IsTrue, "Set prune: true. Otherwise something you delete in Git keeps running."),
            (!automated.Get("selfHeal").IsTrue, "Set selfHeal: true. Otherwise a change made by hand stays."));

        var rollout = documents.FirstOrDefault(d => d.Get("kind").Text == "Rollout");
        var steps = rollout?.Get("spec.strategy.canary.steps").Items ?? [];
        var weights = steps.Select(s => s.Get("setWeight").Int).OfType<int>().ToList();
        checks.Add("There is a canary rollout", false,
            (rollout is null, "Add a second document with kind: Rollout."),
            (rollout is not null && !rollout.Get("apiVersion").Text.StartsWith("argoproj.io/", StringComparison.Ordinal), "A Rollout belongs to apiVersion argoproj.io/v1alpha1."),
            (steps.Count == 0, "The rollout has no spec.strategy.canary.steps."));
        checks.Add("A few clients go first", false,
            (weights.Count == 0, "No step sets a weight."),
            (weights is [> 20, ..], $"The first step sends {weights.FirstOrDefault()}% of clients to the new version. Start with 20 or less."),
            (weights.Count < 2, "There is one step, and then everybody gets it. Add one in between."),
            (!weights.SequenceEqual(weights.Order()), "The weights should go up."));
        var firstWeight = steps.ToList().FindIndex(s => s.Get("setWeight").Exists);
        checks.Add("It waits before it goes further", firstWeight >= 0 && steps.Skip(firstWeight + 1).TakeWhile(s => !s.Get("setWeight").Exists).Any(s => s.Get("pause").Exists || s.Map?.ContainsKey("pause") == true)
            ? null : "There is no pause after the first step, so nobody has time to notice a problem.");
        checks.Add("A bad release stops itself", rollout?.Named("analysis").Any() == true || rollout?.Named("backgroundAnalysis").Any() == true ? null : "Add an analysis step that checks the error rate.", bonus: true);
        return [new Fact("Traffic", weights.Count > 0 ? string.Join(" → ", weights.Append(100).Distinct().Select(w => $"{w}%")) : "100% at once", "100% at once"), new Fact("Changes by hand", automated.Get("selfHeal").IsTrue ? "Reverted" : "Stay", "Stay")];
    }

    /// <summary>The canary weights in a GitOps file, used by the live pipeline.</summary>
    public static IReadOnlyList<int> CanaryWeights(string source)
    {
        try
        {
            return [.. YamlFile.Parse(source).Where(d => d.Get("kind").Text == "Rollout").SelectMany(d => d.Get("spec.strategy.canary.steps").Items).Select(s => s.Get("setWeight").Int).OfType<int>()];
        }
        catch (ConfigSyntaxException) { return []; }
    }

    public static int Replicas(string source)
    {
        try { return YamlFile.Parse(source).FirstOrDefault(d => d.Get("kind").Text == "Deployment")?.Get("spec.replicas").Int ?? 1; }
        catch (ConfigSyntaxException) { return 1; }
    }
}
