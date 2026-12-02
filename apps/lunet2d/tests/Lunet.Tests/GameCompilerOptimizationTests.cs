using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using Lunet.Compiler;

namespace Lunet.Tests;

/// <summary>
/// The game's code is compiled with optimizations: a Debug assembly carries DebuggableAttribute(DisableOptimizations)
/// and the JIT would then run the whole game unoptimized (Preview, Jogar and the exported APK). The portable PDB still
/// maps an exception of the game to its file and line.
/// </summary>
public sealed class GameCompilerOptimizationTests
{
    [Fact]
    public void TheGameAssembly_LetsTheJitOptimize_AndKeepsLinesInErrors()
    {
        var source = "public static class Falha\n{\n    public static void Quebrar()\n    {\n        throw new System.InvalidOperationException(\"x\");\n    }\n}\n";
        var result = new GameCompiler(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly))
            .Compile("otimizado_" + Guid.NewGuid().ToString("N"), [new SourceFile("Falha.cs", source)]);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));

        var context = new AssemblyLoadContext("otimizado", isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(new MemoryStream(result.Assembly!), new MemoryStream(result.Symbols!));
            var debuggable = assembly.GetCustomAttribute<DebuggableAttribute>();
            Assert.False(debuggable?.IsJITOptimizerDisabled ?? false);

            var error = Assert.Throws<TargetInvocationException>(() => assembly.GetType("Falha")!.GetMethod("Quebrar")!.Invoke(null, null));
            var frame = new StackTrace(error.InnerException!, fNeedFileInfo: true).GetFrames().First(f => f.GetMethod()?.Name == "Quebrar");
            Assert.EndsWith("Falha.cs", frame.GetFileName());
            Assert.Equal(5, frame.GetFileLineNumber());
        }
        finally { context.Unload(); }
    }
}
