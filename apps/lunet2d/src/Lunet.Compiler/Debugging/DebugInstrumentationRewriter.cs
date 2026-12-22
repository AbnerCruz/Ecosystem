using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Lunet.Compiler.Debugging;

/// <summary>
/// Reescreve árvores de usuário para o MVP síncrono: sondas de passo/breakpoint, backedge em loops
/// e diretivas <c>#line</c> que preservam linhas originais (evita ocultar código pré-<c>#line hidden</c>,
/// ver dotnet/roslyn#68275). Nunca altera as árvores brutas do cache do <c>GameCompiler</c>.
/// </summary>
public sealed class DebugInstrumentationRewriter : CSharpSyntaxRewriter
{
    private readonly string _path;
    private int _depth;

    public DebugInstrumentationRewriter(string path) : base(visitIntoStructuredTrivia: false) =>
        _path = path ?? throw new ArgumentNullException(nameof(path));

    public static SyntaxTree Instrument(SyntaxTree original)
    {
        var path = string.IsNullOrEmpty(original.FilePath) ? "source.cs" : original.FilePath;
        var root = (CompilationUnitSyntax)original.GetRoot();
        var rewritten = (CompilationUnitSyntax)new DebugInstrumentationRewriter(path).Visit(root)!;
        rewritten = PrependFileLineDirective(rewritten, path);
        return original.WithRootAndOptions(rewritten.NormalizeWhitespace(eol: "\n"), original.Options);
    }

    private static CompilationUnitSyntax PrependFileLineDirective(CompilationUnitSyntax root, string path)
    {
        // #line 1 "path" no topo — mapeia o arquivo inteiro antes de qualquer #line hidden injetado.
        var directive = Trivia(LineDirectiveTrivia(Literal(1), Literal(path), true)
            .WithEndOfDirectiveToken(Token(SyntaxKind.EndOfDirectiveToken))
            .NormalizeWhitespace());
        var leading = TriviaList(directive, ElasticCarriageReturnLineFeed);
        if (root.HasLeadingTrivia)
            leading = leading.AddRange(root.GetLeadingTrivia());
        return root.WithLeadingTrivia(leading);
    }

    public override SyntaxNode? Visit(SyntaxNode? node)
    {
        if (node is null) return null;
        _depth++;
        try
        {
            if (_depth > DebugLimitationScanner.MaxSyntaxDepth)
                return node;
            return base.Visit(node);
        }
        finally { _depth--; }
    }

    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var statements = new List<StatementSyntax>();
        var locals = new List<string>();

        foreach (var raw in node.Statements)
        {
            switch (raw)
            {
                case ForStatementSyntax forStmt:
                    statements.Add(InstrumentFor(forStmt, locals));
                    break;
                case ForEachStatementSyntax foreachStmt:
                    statements.Add(InstrumentForEach(foreachStmt, locals));
                    break;
                case ForEachVariableStatementSyntax foreachVar:
                    statements.Add(InstrumentForEachVar(foreachVar, locals));
                    break;
                case WhileStatementSyntax whileStmt:
                    statements.Add(InstrumentWhile(whileStmt, locals));
                    break;
                case DoStatementSyntax doStmt:
                    statements.Add(InstrumentDo(doStmt, locals));
                    break;
                default:
                {
                    var stmt = (StatementSyntax)Visit(raw)!;
                    // Sonda e statement como irmãos no mesmo bloco — Block aninhado quebraria o escopo dos locais.
                    statements.Add(ProbeStatement(LineOf(raw), locals));
                    statements.Add(RestoreLine(stmt, LineOf(raw)));
                    CollectLocals(raw, locals);
                    break;
                }
            }
        }

        return node.WithStatements(List(statements));
    }

    private ForStatementSyntax InstrumentFor(ForStatementSyntax node, List<string> locals)
    {
        var declaration = node.Declaration is null ? null : (VariableDeclarationSyntax)Visit(node.Declaration)!;
        var initializers = SeparatedList(node.Initializers.Select(e => (ExpressionSyntax)Visit(e)!));
        var condition = node.Condition is null ? null : (ExpressionSyntax)Visit(node.Condition)!;
        var incrementors = SeparatedList(node.Incrementors.Select(e => (ExpressionSyntax)Visit(e)!));
        return node.Update(
            node.ForKeyword,
            node.OpenParenToken,
            declaration,
            initializers,
            node.FirstSemicolonToken,
            condition,
            node.SecondSemicolonToken,
            incrementors,
            node.CloseParenToken,
            InstrumentLoopBody(node.Statement, locals, LineOf(node)));
    }

    private ForEachStatementSyntax InstrumentForEach(ForEachStatementSyntax node, List<string> locals)
    {
        var type = (TypeSyntax)Visit(node.Type)!;
        var expression = (ExpressionSyntax)Visit(node.Expression)!;
        return node.Update(
            node.AttributeLists,
            node.AwaitKeyword,
            node.ForEachKeyword,
            node.OpenParenToken,
            type,
            node.Identifier,
            node.InKeyword,
            expression,
            node.CloseParenToken,
            InstrumentLoopBody(node.Statement, locals, LineOf(node)));
    }

    private ForEachVariableStatementSyntax InstrumentForEachVar(ForEachVariableStatementSyntax node, List<string> locals)
    {
        var variable = (ExpressionSyntax)Visit(node.Variable)!;
        var expression = (ExpressionSyntax)Visit(node.Expression)!;
        return node.Update(
            node.AttributeLists,
            node.AwaitKeyword,
            node.ForEachKeyword,
            node.OpenParenToken,
            variable,
            node.InKeyword,
            expression,
            node.CloseParenToken,
            InstrumentLoopBody(node.Statement, locals, LineOf(node)));
    }

    private WhileStatementSyntax InstrumentWhile(WhileStatementSyntax node, List<string> locals)
    {
        var condition = (ExpressionSyntax)Visit(node.Condition)!;
        return node.Update(
            node.WhileKeyword,
            node.OpenParenToken,
            condition,
            node.CloseParenToken,
            InstrumentLoopBody(node.Statement, locals, LineOf(node)));
    }

    private DoStatementSyntax InstrumentDo(DoStatementSyntax node, List<string> locals)
    {
        var condition = (ExpressionSyntax)Visit(node.Condition)!;
        return node.Update(
            node.DoKeyword,
            InstrumentLoopBody(node.Statement, locals, LineOf(node)),
            node.WhileKeyword,
            node.OpenParenToken,
            condition,
            node.CloseParenToken,
            node.SemicolonToken);
    }

    private StatementSyntax InstrumentLoopBody(StatementSyntax body, List<string> outerLocals, int loopLine)
    {
        var check = HiddenCall("global::Lunet.Debugging.DebugProbe.Check();");
        var probe = ProbeStatement(loopLine, outerLocals);

        if (body is BlockSyntax block)
        {
            // Reentra em VisitBlock para instrumentar o interior uma única vez.
            var instrumented = (BlockSyntax)VisitBlock(block)!;
            var inner = new List<StatementSyntax> { check, probe };
            inner.AddRange(instrumented.Statements);
            return block.WithStatements(List(inner));
        }

        var visited = (StatementSyntax)Visit(body)!;
        return Block(
            check,
            probe,
            ProbeStatement(LineOf(body), outerLocals),
            RestoreLine(visited, LineOf(body)));
    }

    private StatementSyntax ProbeStatement(int line, List<string> locals)
    {
        string call;
        if (locals.Count == 0)
            call = $"global::Lunet.Debugging.DebugProbe.Probe({StringLiteral(_path)}, {line});";
        else
        {
            var values = string.Join(", ", locals.Select(n => $"(object?){n}"));
            var names = string.Join(", ", locals.Select(n => StringLiteral(n).ToFullString()));
            call = $"global::Lunet.Debugging.DebugProbe.Probe({StringLiteral(_path)}, {line}, new object?[] {{ {values} }}, new string[] {{ {names} }});";
        }
        return HiddenCall(call);
    }

    private static StatementSyntax HiddenCall(string statementText) =>
        ParseStatement(statementText)
            .WithLeadingTrivia(TriviaList(
                Trivia(LineDirectiveTrivia(Token(SyntaxKind.HiddenKeyword), true)
                    .WithEndOfDirectiveToken(Token(SyntaxKind.EndOfDirectiveToken))
                    .NormalizeWhitespace()),
                ElasticCarriageReturnLineFeed))
            .WithTrailingTrivia(TriviaList(ElasticCarriageReturnLineFeed));

    private StatementSyntax RestoreLine(StatementSyntax stmt, int line) =>
        stmt.WithLeadingTrivia(
            TriviaList(
                    Trivia(LineDirectiveTrivia(Literal(line), Literal(_path), true)
                        .WithEndOfDirectiveToken(Token(SyntaxKind.EndOfDirectiveToken))
                        .NormalizeWhitespace()),
                    ElasticCarriageReturnLineFeed)
                .AddRange(stmt.GetLeadingTrivia().Where(t => !t.IsDirective)));

    private static int LineOf(SyntaxNode node) =>
        node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private static void CollectLocals(StatementSyntax stmt, List<string> locals)
    {
        if (stmt is not LocalDeclarationStatementSyntax decl) return;
        foreach (var v in decl.Declaration.Variables)
        {
            var name = v.Identifier.ValueText;
            if (!string.IsNullOrEmpty(name) && !locals.Contains(name, StringComparer.Ordinal))
                locals.Add(name);
        }
    }

    private static LiteralExpressionSyntax StringLiteral(string value) =>
        LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(value));
}
