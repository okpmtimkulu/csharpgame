using System.Net;
using System.Text.Json;

namespace GoLive.Studio.Testing;

/// <summary>One request a test sent and what came back. Shown next to a failing test.</summary>
public sealed record Exchange(string Caller, string Method, string Path, string? RequestBody, int Status, string ResponseBody);

/// <summary>A response, with checks that explain themselves when they fail.</summary>
public sealed class Reply(Exchange exchange, HttpResponseMessage response)
{
    private JsonElement? _json;

    public Exchange Exchange { get; } = exchange;
    public int Status { get; } = (int)response.StatusCode;
    public string Body => Exchange.ResponseBody;
    public string? Location { get; } = response.Headers.Location?.ToString();
    public bool HasRetryAfter { get; } = response.Headers.RetryAfter is not null;

    public JsonElement Json
    {
        get
        {
            if (_json is { } parsed) return parsed;
            if (string.IsNullOrWhiteSpace(Body)) throw new CheckFailedException($"{Name} answered {Describe(Status)} with an empty body. The test expected JSON.");
            try { return (_json = JsonDocument.Parse(Body).RootElement.Clone()).Value; }
            catch (JsonException) { throw new CheckFailedException($"{Name} did not return JSON. It returned: {Short(Body)}"); }
        }
    }

    private string Name => $"{Exchange.Method} {Exchange.Path}";

    public Reply MustBe(int status, string? because = null)
    {
        if (Status == status) return this;
        var hint = Status switch
        {
            404 when Body.Length == 0 => " No endpoint matches that method and path, or it returned Results.NotFound().",
            405 => " The path exists but not for this HTTP method.",
            >= 500 => $" {Detail()}",
            400 when status != 400 => $" {Detail()}",
            _ => "",
        };
        throw new CheckFailedException($"{(because is null ? "" : because.TrimEnd('.') + ". ")}{Name} as {Exchange.Caller} should answer {Describe(status)}, but it answered {Describe(Status)}.{hint}");
    }

    public Reply MustNotContain(string text, string because)
    {
        if (Body.Contains(text, StringComparison.OrdinalIgnoreCase)) throw new CheckFailedException($"{because} The response to {Name} contains \"{text}\".");
        return this;
    }

    /// <summary>Reads a property, given as a dotted path such as <c>banker.name</c>.</summary>
    public JsonElement At(string path) => At(Json, path);

    public JsonElement At(JsonElement from, string path)
    {
        var current = from;
        foreach (var part in path.Split('.'))
        {
            if (current.ValueKind == JsonValueKind.Array && int.TryParse(part, out var index) && index < current.GetArrayLength()) { current = current[index]; continue; }
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(part, out var next))
                throw new CheckFailedException($"The response to {Name} has no \"{path}\". It looks like this: {Short(from.GetRawText())}");
            current = next;
        }
        return current;
    }

    public decimal Number(string path) => At(path) is { ValueKind: JsonValueKind.Number } n ? n.GetDecimal() : throw new CheckFailedException($"\"{path}\" in the response to {Name} should be a number.");
    public string Text(string path) => At(path).ToString();

    public IReadOnlyList<JsonElement> Items(string? path = null)
    {
        var list = path is null ? Json : At(path);
        if (list.ValueKind != JsonValueKind.Array) throw new CheckFailedException($"{(path is null ? $"The response to {Name}" : $"\"{path}\"")} should be a JSON array.");
        return [.. list.EnumerateArray()];
    }

    private string Detail()
    {
        try
        {
            if (Json.TryGetProperty("detail", out var detail)) return detail.ToString();
            if (Json.TryGetProperty("errors", out var errors)) return errors.ToString();
        }
        catch (CheckFailedException) { }
        return Short(Body);
    }

    public static string Describe(int status) => $"{status} {System.Text.RegularExpressions.Regex.Replace(((HttpStatusCode)status).ToString(), "(?<=[a-z])(?=[A-Z])", " ")}";

    private static string Short(string text) => text.Length <= 260 ? text : text[..260] + " …";
}
