using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace GoLive.Studio.Infra;

public static class YamlFile
{
    /// <summary>Reads every document in the file.</summary>
    public static IReadOnlyList<ConfigNode> Parse(string text)
    {
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            return [.. stream.Documents.Select(d => Convert(d.RootNode))];
        }
        catch (YamlException e)
        {
            throw new ConfigSyntaxException(e.InnerException?.Message ?? e.Message, (int)e.Start.Line);
        }
    }

    private static ConfigNode Convert(YamlNode node) => node switch
    {
        YamlMappingNode map => new ConfigNode { Map = map.Children.ToDictionary(p => p.Key.ToString(), p => Convert(p.Value)), Line = (int)node.Start.Line },
        YamlSequenceNode list => new ConfigNode { List = [.. list.Children.Select(Convert)], Line = (int)node.Start.Line },
        _ => new ConfigNode { Scalar = (node as YamlScalarNode)?.Value ?? "", Line = (int)node.Start.Line },
    };
}

public sealed record DockerInstruction(string Name, string Arguments, int Line);

public sealed record DockerStage(string Image, string? Alias, IReadOnlyList<DockerInstruction> Instructions)
{
    public IEnumerable<DockerInstruction> All(string name) => Instructions.Where(i => i.Name == name);
}

public static partial class DockerFile
{
    private static readonly HashSet<string> Known =
        ["FROM", "RUN", "COPY", "ADD", "WORKDIR", "USER", "EXPOSE", "ENV", "ARG", "ENTRYPOINT", "CMD", "HEALTHCHECK", "LABEL", "VOLUME", "SHELL", "STOPSIGNAL", "ONBUILD"];

    public static IReadOnlyList<DockerStage> Parse(string text)
    {
        var stages = new List<DockerStage>();
        List<DockerInstruction>? current = null;
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            var start = i + 1;
            if (line.Length == 0 || line[0] == '#') continue;
            while (line.EndsWith('\\') && i + 1 < lines.Length) line = line[..^1].TrimEnd() + " " + lines[++i].Trim();

            var split = line.IndexOf(' ');
            var name = (split < 0 ? line : line[..split]).ToUpperInvariant();
            var arguments = split < 0 ? "" : line[(split + 1)..].Trim();
            if (!Known.Contains(name)) throw new ConfigSyntaxException($"Unknown instruction: {name}", start);

            if (name == "FROM")
            {
                var match = From().Match(arguments);
                if (!match.Success) throw new ConfigSyntaxException("FROM needs an image, and optionally 'AS name'.", start);
                stages.Add(new DockerStage(match.Groups["image"].Value, match.Groups["alias"] is { Success: true } a ? a.Value : null, current = []));
            }
            else if (current is not null) current.Add(new DockerInstruction(name, arguments, start));
            else if (name != "ARG") throw new ConfigSyntaxException($"{name} appears before the first FROM.", start);
        }
        return stages.Count > 0 ? stages : throw new ConfigSyntaxException("There is no FROM instruction.", 1);
    }

    [GeneratedRegex(@"^(--\S+\s+)*(?<image>\S+)(\s+AS\s+(?<alias>\S+))?$", RegexOptions.IgnoreCase)] private static partial Regex From();
}

/// <summary>Reads the declarative subset of Bicep and Terraform the tickets use.</summary>
public sealed class BlockFile
{
    private readonly string _text;
    private readonly char _assign;
    private int _at;

    private BlockFile(string text, char assign) => (_text, _assign) = (text.ReplaceLineEndings("\n"), assign);

    public static IReadOnlyList<ConfigBlock> ParseBicep(string text) => new BlockFile(text, ':').Bicep();
    public static IReadOnlyList<ConfigBlock> ParseTerraform(string text) => new BlockFile(text, '=').Terraform();

    private int Line => _text.AsSpan(0, Math.Min(_at, _text.Length)).Count('\n') + 1;
    private bool End => _at >= _text.Length;
    private char Peek => End ? '\0' : _text[_at];
    private ConfigSyntaxException Error(string message) => new(message, Line);

    private List<ConfigBlock> Bicep()
    {
        var blocks = new List<ConfigBlock>();
        var decorators = new List<string>();
        for (SkipSpace(true); !End; SkipSpace(true))
        {
            var line = Line;
            if (Peek == '@') { decorators.Add(Expression()); continue; }
            var keyword = Word();
            if (keyword.Length == 0) throw Error($"Expected a declaration such as param, var, resource or output, but found '{Peek}'.");
            var header = new List<string>();
            var body = ConfigNode.Missing;
            while (true)
            {
                SkipSpace(false);
                if (End || Peek == '\n') break;
                if (Peek == '=')
                {
                    _at++;
                    SkipSpace(false);
                    if (_text.AsSpan(_at).StartsWith("if ") || _text.AsSpan(_at).StartsWith("if("))
                    {
                        while (!End && Peek != '{') _at++;
                    }
                    body = Value();
                    break;
                }
                header.Add(Peek is '\'' ? Quoted()[1..^1] : HeaderWord());
            }
            if (keyword is "resource" or "module" && body.Map is null) throw new ConfigSyntaxException($"'{keyword} {string.Join(' ', header)}' needs a body: = {{ ... }}", line);
            blocks.Add(new ConfigBlock(keyword, header, body, line, [.. decorators]));
            decorators.Clear();
        }
        return blocks;
    }

    private List<ConfigBlock> Terraform()
    {
        var blocks = new List<ConfigBlock>();
        for (SkipSpace(true); !End; SkipSpace(true))
        {
            var line = Line;
            var keyword = Word();
            if (keyword.Length == 0) throw Error($"Expected a block such as resource, variable or output, but found '{Peek}'.");
            var labels = Labels();
            if (Peek != '{') throw Error($"'{keyword}' should be followed by {{.");
            blocks.Add(new ConfigBlock(keyword, labels, Object(), line, []));
        }
        return blocks;
    }

    private List<string> Labels()
    {
        var labels = new List<string>();
        for (SkipSpace(false); Peek == '"'; SkipSpace(false)) labels.Add(Quoted()[1..^1]);
        return labels;
    }

    private ConfigNode Value()
    {
        SkipSpace(false);
        return Peek switch
        {
            '{' => Object(),
            '[' => Array(),
            _ => Scalar(),
        };
    }

    private ConfigNode Scalar()
    {
        var line = Line;
        var text = Expression();
        return text.Length > 0 ? new ConfigNode { Scalar = text, Line = line } : throw Error("A value is missing here.");
    }

    private ConfigNode Object(string? label = null)
    {
        var line = Line;
        _at++;
        var map = new Dictionary<string, ConfigNode>();
        while (true)
        {
            SkipSpace(true);
            if (Peek == ',') { _at++; continue; }
            if (End) throw new ConfigSyntaxException("This { is never closed.", line);
            if (Peek == '}') { _at++; return new ConfigNode { Map = map, Line = line, Label = label }; }

            var key = Peek is '\'' or '"' ? Quoted()[1..^1] : Word();
            if (key.Length == 0) throw Error($"Expected a property name, but found '{Peek}'.");
            SkipSpace(false);
            ConfigNode value;
            if (Peek == _assign || (_assign == '=' && Peek == ':')) { _at++; value = Value(); }
            else if (_assign == '=')
            {
                var name = Labels().FirstOrDefault();
                if (Peek != '{') throw Error($"'{key}' needs = and a value, or a {{ block }}.");
                value = Object(name);
            }
            else throw Error($"'{key}' needs a colon and a value.");

            // Repeated Terraform blocks collect into a list.
            if (map.TryGetValue(key, out var existing) && _assign == '=')
                map[key] = new ConfigNode { List = [.. existing.Items, value], Line = existing.Line };
            else map[key] = value;
        }
    }

    private ConfigNode Array()
    {
        var line = Line;
        _at++;
        var items = new List<ConfigNode>();
        while (true)
        {
            SkipSpace(true);
            if (Peek == ',') { _at++; continue; }
            if (End) throw new ConfigSyntaxException("This [ is never closed.", line);
            if (Peek == ']') { _at++; return new ConfigNode { List = items, Line = line }; }
            items.Add(Value());
        }
    }

    /// <summary>Reads to the end of the expression, respecting quotes and brackets.</summary>
    private string Expression()
    {
        var start = _at;
        var depth = 0;
        while (!End)
        {
            var c = Peek;
            if (c is '\'' or '"') { Quoted(); continue; }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') { if (depth == 0) break; depth--; }
            else if (depth == 0 && (c is '\n' or ',' or '#' || (c == '/' && _at + 1 < _text.Length && _text[_at + 1] == '/'))) break;
            _at++;
        }
        return _text[start.._at].Trim();
    }

    private string Quoted()
    {
        var (quote, start) = (Peek, _at++);
        while (!End && Peek != quote)
        {
            if (Peek == '\n') throw Error("This string is never closed.");
            _at += Peek == '\\' ? 2 : 1;
        }
        if (End) throw Error("This string is never closed.");
        return _text[start..++_at];
    }

    private string Word()
    {
        var start = _at;
        while (!End && (char.IsLetterOrDigit(Peek) || Peek is '_' or '-')) _at++;
        return _text[start.._at];
    }

    private string HeaderWord()
    {
        var start = _at;
        while (!End && !char.IsWhiteSpace(Peek) && Peek != '=') _at++;
        return _text[start.._at];
    }

    private void SkipSpace(bool newlines)
    {
        while (!End)
        {
            if (Peek == '\n' ? newlines : char.IsWhiteSpace(Peek)) _at++;
            else if ((Peek == '#' && _assign == '=') || _text.AsSpan(_at).StartsWith("//")) { while (!End && Peek != '\n') _at++; }
            else if (_text.AsSpan(_at).StartsWith("/*"))
            {
                var close = _text.IndexOf("*/", _at, StringComparison.Ordinal);
                _at = close < 0 ? _text.Length : close + 2;
            }
            else return;
        }
    }
}
