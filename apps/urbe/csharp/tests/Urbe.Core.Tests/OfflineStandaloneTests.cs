using System.Text.RegularExpressions;
using System.Text.Json;

namespace Urbe.Core.Tests;

/// <summary>
/// NN-003 / NN-023 / R18: the shipped Numa code and its packaging graph have no reference to the Control Plane
/// (the control-plane product), so nothing about installing or running it can need that product to exist.
/// </summary>
public sealed class OfflineStandaloneTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Urbe.Portable.slnx"))) return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Execute os testes dentro do checkout do Urbe.");
    }

    // the name is built from parts so this file is not itself a hit of the scan it performs
    private static readonly Regex Control = new(@"\b" + "hu" + "b" + @"\b|ecosystem[ _.-]?" + "hu" + "b", RegexOptions.IgnoreCase);

    private static IEnumerable<string> ShippedFiles() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".cs" or ".csproj" or ".axaml" or ".xml" or ".json" or ".props" or ".targets" or ".gradle" or ".plist");

    [Fact]
    public void NoShippedSourceProjectOrManifestMentionsTheControlPlane()
    {
        var files = ShippedFiles().ToList();
        Assert.NotEmpty(files);
        var hits = files.Where(f => Control.IsMatch(File.ReadAllText(f))).Select(f => Path.GetRelativePath(Root, f)).ToList();
        Assert.Empty(hits);
    }

    [Fact]
    public void TheResolvedPackageGraphOfEveryHeadHasNoControlPlaneLibrary()
    {
        // project.assets.json is what the SDK resolved: every package and project the build would pull, transitively
        var assets = Directory.EnumerateFiles(Path.Combine(Root, "src"), "project.assets.json", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(assets);            // a test run implies a restore
        var total = 0;
        foreach (var file in assets)
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            var libraries = json.RootElement.GetProperty("libraries").EnumerateObject().Select(l => l.Name).ToList();
            total += libraries.Count;
            Assert.DoesNotContain(libraries, name => Control.IsMatch(name));
        }
        Assert.True(total > 0);
    }

    [Fact]
    public void TheLoadedCoreAssemblyGraphHasNoControlPlaneAssembly()
    {
        var core = typeof(ProductIdentity).Assembly;
        Assert.DoesNotContain(core.GetReferencedAssemblies(), a => Control.IsMatch(a.Name ?? ""));
    }
}
