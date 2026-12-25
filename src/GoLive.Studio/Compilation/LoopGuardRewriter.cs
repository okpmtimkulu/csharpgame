using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace GoLive.Studio.Compilation;

/// <summary>
/// Weaves <c>Guard.Tick()</c> into loops and <c>Guard.Enter()</c> into methods. Nothing it adds contains a line
/// break, so line numbers in stack traces still match what the player sees.
/// </summary>
internal sealed class LoopGuardRewriter : CSharpSyntaxRewriter
{
    private static StatementSyntax Call(string method) => ParseStatement($"global::Kestrel.Bank.Runtime.Guard.{method}();");

    private static StatementSyntax Guarded(StatementSyntax body) => body is BlockSyntax block
        ? block.WithStatements(block.Statements.Insert(0, Call("Tick")))
        : Block(Call("Tick"), body);

    public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node)
    {
        node = (WhileStatementSyntax)base.VisitWhileStatement(node)!;
        return node.WithStatement(Guarded(node.Statement));
    }

    public override SyntaxNode? VisitDoStatement(DoStatementSyntax node)
    {
        node = (DoStatementSyntax)base.VisitDoStatement(node)!;
        return node.WithStatement(Guarded(node.Statement));
    }

    public override SyntaxNode? VisitForStatement(ForStatementSyntax node)
    {
        node = (ForStatementSyntax)base.VisitForStatement(node)!;
        return node.WithStatement(Guarded(node.Statement));
    }

    public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node)
    {
        node = (ForEachStatementSyntax)base.VisitForEachStatement(node)!;
        return node.WithStatement(Guarded(node.Statement));
    }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        node = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
        if (node.Body is not null) return node.WithBody(Entered(node.Body));
        if (node.ExpressionBody is null) return node;
        return node.WithBody(ToBlock(node.ExpressionBody, node.ReturnType, node.Modifiers)).WithExpressionBody(null).WithSemicolonToken(default);
    }

    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
    {
        node = (LocalFunctionStatementSyntax)base.VisitLocalFunctionStatement(node)!;
        if (node.Body is not null) return node.WithBody(Entered(node.Body));
        if (node.ExpressionBody is null) return node;
        return node.WithBody(ToBlock(node.ExpressionBody, node.ReturnType, node.Modifiers)).WithExpressionBody(null).WithSemicolonToken(default);
    }

    private static BlockSyntax Entered(BlockSyntax body) => body.WithStatements(body.Statements.Insert(0, Call("Enter")));

    private static BlockSyntax ToBlock(ArrowExpressionClauseSyntax arrow, TypeSyntax returnType, SyntaxTokenList modifiers)
    {
        var expression = arrow.Expression;
        if (expression is ThrowExpressionSyntax thrown)
            return Block(Call("Enter"), ThrowStatement(Token(SyntaxKind.ThrowKeyword).WithTrailingTrivia(Space), thrown.Expression, Token(SyntaxKind.SemicolonToken)));

        var text = returnType.ToString();
        var isAsync = modifiers.Any(SyntaxKind.AsyncKeyword);
        var returnsNothing = text == "void" || (isAsync && (text is "Task" or "ValueTask" || text.EndsWith(".Task", StringComparison.Ordinal) || text.EndsWith(".ValueTask", StringComparison.Ordinal)));
        StatementSyntax statement = returnsNothing
            ? ExpressionStatement(expression)
            : ReturnStatement(Token(SyntaxKind.ReturnKeyword).WithTrailingTrivia(Space), expression, Token(SyntaxKind.SemicolonToken));
        return Block(Call("Enter"), statement);
    }
}
