using System.Collections.Immutable;
using Lunet.Compiler.Debugging;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace Lunet.Compiler;

/// <summary>Compila o código C# de um jogo para um assembly em memória.</summary>
public sealed class GameCompiler
{
    private readonly IReferenceProvider _references;
    private readonly object _gate = new();
    /// <summary>Árvores sintáticas brutas (nunca reescritas). Chave = caminho do arquivo.</summary>
    private readonly Dictionary<string, (string Text, SyntaxTree Tree)> _treeCache = new(StringComparer.Ordinal);
    /// <summary>Resultados de emit chaveados por (modo, assemblyName, hash das fontes).</summary>
    private readonly Dictionary<CacheKey, CompileResult> _resultCache = new();

    public GameCompiler(IReferenceProvider references) => _references = references ?? throw new ArgumentNullException(nameof(references));

    /// <param name="assemblyName">Nome simples do assembly; deve ser único por compilação recarregada no mesmo processo.</param>
    public CompileResult Compile(string assemblyName, IReadOnlyList<SourceFile> sources) =>
        Compile(assemblyName, sources, GameCompileMode.Release);

    /// <param name="assemblyName">Nome simples do assembly; deve ser único por compilação recarregada no mesmo processo.</param>
    /// <param name="mode"><see cref="GameCompileMode.Release"/> (padrão, LUN-R16) ou <see cref="GameCompileMode.DebugInstrumented"/> (LUN-R05).</param>
    public CompileResult Compile(string assemblyName, IReadOnlyList<SourceFile> sources, GameCompileMode mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
        if (sources.Count == 0)
        {
            var empty = new LunetDiagnostic(DiagnosticSeverity.Error, "LUNET0001", "O projeto não tem nenhum arquivo .cs.", null, 0, 0, 0, 0);
            return new CompileResult(false, [empty], null, null);
        }

        lock (_gate) return CompileIncremental(assemblyName, sources, mode);
    }

    private CompileResult CompileIncremental(string assemblyName, IReadOnlyList<SourceFile> sources, GameCompileMode mode)
    {
        var sourcesHash = Fingerprint(sources);
        var key = new CacheKey(mode, assemblyName, sourcesHash);
        if (_resultCache.TryGetValue(key, out var cached))
            return new CompileResult(cached.Success, cached.Diagnostics, cached.Assembly, cached.Symbols)
            {
                FromCache = true,
                ReusedFiles = sources.Count,
            };

        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var rawTrees = new List<SyntaxTree>(sources.Count);
        var reused = 0;
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            live.Add(source.Path);
            if (_treeCache.TryGetValue(source.Path, out var cachedTree) && cachedTree.Text == source.Text)
            {
                rawTrees.Add(cachedTree.Tree);
                reused++;
                continue;
            }
            var tree = CSharpSyntaxTree.ParseText(source.Text, parseOptions, source.Path, System.Text.Encoding.UTF8);
            _treeCache[source.Path] = (source.Text, tree);
            rawTrees.Add(tree);
        }
        foreach (var gone in _treeCache.Keys.Where(k => !live.Contains(k)).ToList()) _treeCache.Remove(gone);

        ImmutableArray<LunetDiagnostic> limitationWarnings = [];
        IEnumerable<SyntaxTree> emitTrees = rawTrees;
        if (mode == GameCompileMode.DebugInstrumented)
        {
            var warnings = new List<LunetDiagnostic>();
            var instrumented = new List<SyntaxTree>(rawTrees.Count);
            foreach (var raw in rawTrees)
            {
                warnings.AddRange(DebugLimitationScanner.Scan(raw));
                instrumented.Add(DebugInstrumentationRewriter.Instrument(raw));
            }
            limitationWarnings = warnings
                .OrderBy(d => d.FilePath, StringComparer.Ordinal)
                .ThenBy(d => d.Line)
                .ThenBy(d => d.Column)
                .ThenBy(d => d.Id, StringComparer.Ordinal)
                .ToImmutableArray();
            emitTrees = instrumented;
        }

        var optimization = mode == GameCompileMode.Release
            ? OptimizationLevel.Release
            : OptimizationLevel.Debug;

        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            // Release: DebuggableAttribute(DisableOptimizations) faria o JIT emitir código sem otimizar o jogo inteiro.
            // DebugInstrumented: Debug para preservar ordem de passos; não contamina o cache Release.
            .WithOptimizationLevel(optimization)
            .WithNullableContextOptions(NullableContextOptions.Enable)
            // LUN-R16: stable MVID/content for the same assemblyName+sources so ArtifactSha256 is reproducible.
            .WithDeterministic(true)
            .WithConcurrentBuild(false);

        var compilation = CSharpCompilation.Create(assemblyName, emitTrees, _references.GetReferences(), options);

        using var assembly = new MemoryStream();
        using var symbols = new MemoryStream();
        // WithDeterministic on compilation options is enough for stable assembly MVID/IL (LUN-R16).
        var emit = compilation.Emit(assembly, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));

        var diagnostics = emit.Diagnostics
            .Where(d => d.Severity != Microsoft.CodeAnalysis.DiagnosticSeverity.Hidden)
            .Select(DiagnosticConverter.Convert)
            .Concat(limitationWarnings)
            .OrderBy(d => d.Severity == DiagnosticSeverity.Error ? 0 : 1)
            .ThenBy(d => d.FilePath, StringComparer.Ordinal)
            .ThenBy(d => d.Line)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .ToImmutableArray();

        var result = emit.Success
            ? new CompileResult(true, diagnostics, assembly.ToArray(), symbols.ToArray()) { ReusedFiles = reused }
            : new CompileResult(false, diagnostics, null, null) { ReusedFiles = reused };
        _resultCache[key] = result;
        return result;
    }

    private static string Fingerprint(IReadOnlyList<SourceFile> sources)
    {
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var source in sources.OrderBy(s => s.Path, StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(source.Path));
            hash.AppendData([0]);
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(source.Text));
            hash.AppendData([1]);
        }
        return System.Convert.ToHexString(hash.GetHashAndReset());
    }

    private readonly record struct CacheKey(GameCompileMode Mode, string AssemblyName, string SourcesHash);
}

/// <summary>Converte diagnósticos do Roslyn para <see cref="LunetDiagnostic"/>.</summary>
public static class DiagnosticConverter
{
    public static LunetDiagnostic Convert(Diagnostic diagnostic)
    {
        var severity = diagnostic.Severity switch
        {
            Microsoft.CodeAnalysis.DiagnosticSeverity.Error => DiagnosticSeverity.Error,
            Microsoft.CodeAnalysis.DiagnosticSeverity.Warning => DiagnosticSeverity.Warning,
            _ => DiagnosticSeverity.Info,
        };
        // GetMappedLineSpan preserva linhas originais quando há #line (instrumentação DebugInstrumented).
        var span = diagnostic.Location.GetMappedLineSpan();
        var path = diagnostic.Location.IsInSource
            ? (string.IsNullOrEmpty(span.Path) ? diagnostic.Location.GetLineSpan().Path : span.Path)
            : null;
        return new LunetDiagnostic(severity, diagnostic.Id, diagnostic.GetMessage(),
            path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1,
            span.EndLinePosition.Line + 1, span.EndLinePosition.Character + 1);
    }
}
