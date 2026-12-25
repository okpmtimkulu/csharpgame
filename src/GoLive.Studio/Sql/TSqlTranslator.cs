using System.Text;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace GoLive.Studio.Sql;

/// <summary>
/// Rewrites a useful slice of T-SQL so the embedded SQLite engine can run it. The player writes real T-SQL, parsed by
/// Microsoft's own parser. Only the spelling changes here, never the meaning.
/// </summary>
internal sealed class TSqlTranslator : TSqlFragmentVisitor
{
    private readonly string _source;
    private readonly List<(int Start, int Length, string Text)> _edits = [];

    private TSqlTranslator(string source) => _source = source;

    public static string Translate(TSqlStatement statement, string source)
    {
        if (statement is CreateIndexStatement index) return CreateIndex(index, source);

        var translator = new TSqlTranslator(source);
        statement.Accept(translator);
        foreach (var token in statement.ScriptTokenStream.Skip(statement.FirstTokenIndex).Take(statement.LastTokenIndex - statement.FirstTokenIndex + 1))
            if (token.TokenType is TSqlTokenType.Clustered or TSqlTokenType.NonClustered) translator.Replace(token.Offset, token.Text.Length, "");

        return translator.Apply(statement.StartOffset, statement.FragmentLength).TrimEnd(';', ' ', '\n', '\r');
    }

    private static string CreateIndex(CreateIndexStatement index, string source)
    {
        // SQLite has no INCLUDE, but trailing key columns make an index cover a query in the same way.
        var columns = index.Columns.Select(c => Quote(c.Column.MultiPartIdentifier.Identifiers[^1].Value) + (c.SortOrder == SortOrder.Descending ? " DESC" : ""))
            .Concat(index.IncludeColumns.Select(c => Quote(c.MultiPartIdentifier.Identifiers[^1].Value)));
        var filter = index.FilterPredicate is { } f ? $" WHERE {source.Substring(f.StartOffset, f.FragmentLength)}" : "";
        return $"CREATE {(index.Unique ? "UNIQUE " : "")}INDEX {Quote(index.Name.Value)} ON {Quote(index.OnName.BaseIdentifier.Value)} ({string.Join(", ", columns)}){filter}";
    }

    private static string Quote(string name) => $"\"{name.Replace("\"", "\"\"")}\"";

    private void Replace(int start, int length, string text) => _edits.Add((start, length, text));
    private void ReplaceBetween(int start, int end, string text) => Replace(start, end - start, text);
    private static int End(TSqlFragment fragment) => fragment.StartOffset + fragment.FragmentLength;

    private string Apply(int start, int length)
    {
        var result = new StringBuilder();
        var position = start;
        foreach (var edit in _edits.OrderBy(e => e.Start).ThenBy(e => e.Length))
        {
            if (edit.Start < position) continue;
            result.Append(_source, position, edit.Start - position).Append(edit.Text);
            position = edit.Start + edit.Length;
        }
        return result.Append(_source, position, start + length - position).ToString();
    }

    public override void Visit(SchemaObjectName node)
    {
        if (node.SchemaIdentifier is not null) Replace(node.StartOffset, node.FragmentLength, Quote(node.BaseIdentifier.Value));
    }

    public override void Visit(StringLiteral node)
    {
        if (node.IsNational) Replace(node.StartOffset, 1, "");
    }

    public override void Visit(NamedTableReference node)
    {
        foreach (var hint in node.TableHints) Replace(hint.StartOffset, hint.FragmentLength, "");
    }

    public override void Visit(QuerySpecification node)
    {
        if (node.TopRowFilter is not { } top) return;
        Replace(top.StartOffset, top.FragmentLength, "");
        Replace(End(node), 0, $" LIMIT {_source.Substring(top.Expression.StartOffset, top.Expression.FragmentLength)}");
    }

    public override void Visit(OffsetClause node)
    {
        var offset = _source.Substring(node.OffsetExpression.StartOffset, node.OffsetExpression.FragmentLength);
        var fetch = node.FetchExpression is { } f ? _source.Substring(f.StartOffset, f.FragmentLength) : "-1";
        Replace(node.StartOffset, node.FragmentLength, $"LIMIT {fetch} OFFSET {offset}");
    }

    public override void Visit(CastCall node) => Cast(node.StartOffset, node.Parameter, End(node), node.DataType);

    public override void Visit(ConvertCall node) => Cast(node.StartOffset, node.Parameter, End(node), node.DataType);

    private void Cast(int start, ScalarExpression value, int end, DataTypeReference type)
    {
        var name = type.Name?.BaseIdentifier.Value.ToLowerInvariant() ?? "";
        var parameters = (type as ParameterizedDataTypeReference)?.Parameters;
        var (open, close) = name switch
        {
            "date" => ("date(", ")"),
            "datetime" or "datetime2" => ("datetime(", ")"),
            "decimal" or "numeric" or "money" => ("round(", $", {(name == "money" ? "4" : parameters is { Count: 2 } ? parameters[1].Value : "0")})"),
            "int" or "bigint" or "smallint" or "tinyint" or "bit" => ("CAST(", " AS INTEGER)"),
            "float" or "real" => ("CAST(", " AS REAL)"),
            _ => ("CAST(", " AS TEXT)"),
        };
        ReplaceBetween(start, value.StartOffset, open);
        ReplaceBetween(End(value), end, close);
    }

    public override void Visit(FunctionCall node)
    {
        var name = node.FunctionName.Value.ToUpperInvariant();
        switch (name)
        {
            case "ISNULL": Replace(node.FunctionName.StartOffset, node.FunctionName.FragmentLength, "IFNULL"); break;
            case "LEN": Replace(node.FunctionName.StartOffset, node.FunctionName.FragmentLength, "length"); break;
            case "DATEADD" or "DATEDIFF" or "DATEPART" or "DATENAME" or "DATETRUNC" when node.Parameters is [ColumnReferenceExpression part, ..]:
                Replace(part.StartOffset, part.FragmentLength, $"'{_source.Substring(part.StartOffset, part.FragmentLength).ToLowerInvariant()}'");
                break;
        }
    }

    public override void Visit(ColumnDefinition node)
    {
        if (node.IdentityOptions is { } identity)
        {
            if (node.DataType is { } type) Replace(type.StartOffset, type.FragmentLength, "INTEGER");
            Replace(identity.StartOffset, identity.FragmentLength, "");
        }
        else if (node.DataType is SqlDataTypeReference { Parameters: [MaxLiteral, ..] } max)
        {
            Replace(max.StartOffset, max.FragmentLength, "TEXT");
        }
    }

    // SQLite wants brackets around a default that is more than a literal.
    public override void Visit(DefaultConstraintDefinition node)
    {
        if (node.Expression is Literal or ParenthesisExpression) return;
        Replace(node.Expression.StartOffset, 0, "(");
        Replace(End(node.Expression), 0, ")");
    }

    // On a column, T-SQL allows FOREIGN KEY before REFERENCES. SQLite does not.
    public override void Visit(ForeignKeyConstraintDefinition node)
    {
        if (node.Columns.Count > 0) return;
        for (var i = node.FirstTokenIndex; i <= node.LastTokenIndex && node.ScriptTokenStream[i].TokenType != TSqlTokenType.References; i++)
            if (node.ScriptTokenStream[i] is { TokenType: TSqlTokenType.Foreign or TSqlTokenType.Key } token) Replace(token.Offset, token.Text.Length, "");
    }

    // SQLite has no indexes inside CREATE TABLE. They only affect speed, so the table means the same without them.
    public override void Visit(TableDefinition node)
    {
        foreach (var index in node.Indexes)
        {
            var i = index.FirstTokenIndex;
            while (i > 0 && node.ScriptTokenStream[i].TokenType != TSqlTokenType.Comma) i--;
            ReplaceBetween(node.ScriptTokenStream[i].Offset, End(index), "");
        }
    }
}
