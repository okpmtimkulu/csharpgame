using System.Globalization;

namespace GoLive.Studio.Infra;

/// <summary>The file could not be read. Carries the line so the editor can point at it.</summary>
public sealed class ConfigSyntaxException(string message, int line) : Exception(message)
{
    public int Line { get; } = Math.Max(1, line);
}

/// <summary>
/// One value in a configuration file: a map, a list or a scalar. YAML, Bicep and Terraform all read into this shape,
/// so a check asks the same question of any of them, for example <c>Get("spec.replicas")</c>.
/// </summary>
public sealed class ConfigNode
{
    public static readonly ConfigNode Missing = new();

    public Dictionary<string, ConfigNode>? Map { get; init; }
    public List<ConfigNode>? List { get; init; }
    public string? Scalar { get; init; }
    public int Line { get; init; }
    /// <summary>The label of a nested Terraform block, such as <c>azurerm</c> in <c>backend "azurerm" { … }</c>.</summary>
    public string? Label { get; init; }

    public bool Exists => Map is not null || List is not null || Scalar is not null;
    public string Text => Scalar ?? "";

    /// <summary>The scalar with any surrounding quotes removed.</summary>
    public string Value => Scalar is { Length: >= 2 } s && s[0] == s[^1] && s[0] is '\'' or '"' ? Scalar![1..^1] : Text;

    public int? Int => int.TryParse(Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
    public bool IsTrue => string.Equals(Value, "true", StringComparison.OrdinalIgnoreCase);
    public bool IsFalse => string.Equals(Value, "false", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<ConfigNode> Items => List ?? (IReadOnlyList<ConfigNode>)(Exists ? [this] : []);

    /// <summary>Follows a dotted path. Returns <see cref="Missing"/> when any step is absent.</summary>
    public ConfigNode Get(string path)
    {
        var node = this;
        foreach (var part in path.Split('.'))
        {
            if (node.Map?.TryGetValue(part, out var child) == true) node = child;
            else if (node.List is { } list && int.TryParse(part, out var i) && i < list.Count) node = list[i];
            else return Missing;
        }
        return node;
    }

    /// <summary>This node and everything beneath it.</summary>
    public IEnumerable<ConfigNode> All()
    {
        yield return this;
        foreach (var child in (Map?.Values ?? Enumerable.Empty<ConfigNode>()).Concat(List ?? []))
            foreach (var node in child.All()) yield return node;
    }

    /// <summary>Every value stored under a key with this name, at any depth.</summary>
    public IEnumerable<ConfigNode> Named(string key) => All().Select(n => n.Map?.GetValueOrDefault(key)).OfType<ConfigNode>();
}

/// <summary>A declaration such as <c>resource "azurerm_key_vault" "main" { … }</c> or <c>resource app 'Microsoft.Web/sites@…' = { … }</c>.</summary>
public sealed record ConfigBlock(string Keyword, IReadOnlyList<string> Labels, ConfigNode Body, int Line, IReadOnlyList<string> Decorators)
{
    public ConfigNode Get(string path) => Body.Get(path);
}
