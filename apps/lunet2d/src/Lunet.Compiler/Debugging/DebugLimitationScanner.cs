using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Lunet.Compiler.Debugging;

/// <summary>
/// Emite avisos LUNETDBG001–005 para construções fora do MVP síncrono v1, sem falhar a compilação.
/// </summary>
public static class DebugLimitationScanner
{
    public const int MaxSyntaxDepth = 64;

    public static ImmutableArray<LunetDiagnostic> Scan(SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var list = new List<LunetDiagnostic>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(string id, string message, SyntaxNode node)
        {
            var span = node.GetLocation().GetLineSpan();
            var key = $"{id}:{span.Path}:{span.StartLinePosition.Line}:{span.StartLinePosition.Character}:{message}";
            if (!seen.Add(key)) return;
            list.Add(new LunetDiagnostic(
                DiagnosticSeverity.Warning,
                id,
                message,
                span.Path,
                span.StartLinePosition.Line + 1,
                span.StartLinePosition.Character + 1,
                span.EndLinePosition.Line + 1,
                span.EndLinePosition.Character + 1));
        }

        foreach (var node in root.DescendantNodesAndSelf())
        {
            switch (node)
            {
                case MethodDeclarationSyntax m when m.Modifiers.Any(SyntaxKind.AsyncKeyword):
                    Add(DebugLimitationIds.Async, "async não é suportado no depurador síncrono MVP; a execução continua sem pausas confiáveis nesse método.", m);
                    break;
                case LocalFunctionStatementSyntax lf when lf.Modifiers.Any(SyntaxKind.AsyncKeyword):
                    Add(DebugLimitationIds.Async, "async não é suportado no depurador síncrono MVP; a execução continua sem pausas confiáveis nessa função local.", lf);
                    break;
                case AnonymousFunctionExpressionSyntax af when af.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword):
                    Add(DebugLimitationIds.Async, "lambda/async anônima não é suportada no depurador síncrono MVP.", af);
                    break;
                case AwaitExpressionSyntax awaitExpr:
                    Add(DebugLimitationIds.Async, "await não é suportado no depurador síncrono MVP.", awaitExpr);
                    break;
                case YieldStatementSyntax yieldStmt:
                    Add(DebugLimitationIds.Yield, "yield não é suportado no depurador síncrono MVP.", yieldStmt);
                    break;
                case StructDeclarationSyntax s when s.Modifiers.Any(SyntaxKind.RefKeyword):
                    Add(DebugLimitationIds.RefStruct, "ref struct não é suportado no depurador síncrono MVP (inspeção de locais limitada).", s);
                    break;
                case ParenthesizedLambdaExpressionSyntax { Body: BlockSyntax block } lambda when block.Statements.Count > 1:
                    Add(DebugLimitationIds.ComplexLambdaOrAccessor, "lambda com bloco complexo: o MVP síncrono não instrumenta o interior de forma completa.", lambda);
                    break;
                case SimpleLambdaExpressionSyntax { Body: BlockSyntax block } lambda when block.Statements.Count > 1:
                    Add(DebugLimitationIds.ComplexLambdaOrAccessor, "lambda com bloco complexo: o MVP síncrono não instrumenta o interior de forma completa.", lambda);
                    break;
                case AccessorDeclarationSyntax accessor when accessor.Body is { Statements.Count: > 1 }:
                    Add(DebugLimitationIds.ComplexLambdaOrAccessor, "acessor complexo: o MVP síncrono limita a instrumentação a um passo por membro.", accessor);
                    break;
            }
        }

        var maxDepth = MeasureDepth(root);
        if (maxDepth > MaxSyntaxDepth)
        {
            Add(DebugLimitationIds.SyntaxDepth,
                $"profundidade sintática {maxDepth} excede {MaxSyntaxDepth} (dotnet/roslyn#70549); instrumentação pode ser parcial.",
                root);
        }

        return list
            .OrderBy(d => d.FilePath, StringComparer.Ordinal)
            .ThenBy(d => d.Line)
            .ThenBy(d => d.Column)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .ToImmutableArray();
    }

    private static int MeasureDepth(SyntaxNode node)
    {
        var max = 0;
        Walk(node, 0, ref max);
        return max;

        static void Walk(SyntaxNode n, int depth, ref int max)
        {
            if (depth > max) max = depth;
            if (depth > MaxSyntaxDepth + 8) return; // early stop once clearly over
            foreach (var child in n.ChildNodes())
                Walk(child, depth + 1, ref max);
        }
    }
}
