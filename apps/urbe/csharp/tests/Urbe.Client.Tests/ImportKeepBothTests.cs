using System.Text;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>
/// P24: incorporating a note that already exists with different text must not drop the incoming text.
/// The current note stays; the incoming one is kept beside it.
/// </summary>
public sealed class ImportKeepBothTests
{
    [Fact]
    public async Task ADifferentNoteIsKeptBesideTheCurrentOne()
    {
        var inspection = await Inspect("Notas/Diario.md", "# Nova\n");
        var plan = ImportDocuments.Plan(inspection, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Notas/Diario.md"] = "# Velha\n"
        }, null);
        Assert.Contains("Notas/Diario.md", plan.Kept);
        Assert.DoesNotContain(plan.New, n => n.Path.Equals("Notas/Diario.md", StringComparison.OrdinalIgnoreCase));
        var copy = Assert.Single(plan.New);
        Assert.Equal("Notas/Diario (importado).md", copy.Path);
        Assert.Equal("# Nova\n", copy.Content);
    }

    [Fact]
    public async Task TheCopyUsesTheNextFreeName()
    {
        var inspection = await Inspect("Nota.md", "# Nova\n");
        var plan = ImportDocuments.Plan(inspection, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Nota.md"] = "# Velha\n",
            ["Nota (importado).md"] = "# Já estava\n"
        }, null);
        Assert.Equal("Nota (importado 2).md", Assert.Single(plan.New).Path);
    }

    [Fact]
    public async Task AnIdenticalNoteIsNotCopied()
    {
        var inspection = await Inspect("Nota.md", "# Igual\n");
        var plan = ImportDocuments.Plan(inspection, new Dictionary<string, string> { ["Nota.md"] = "# Igual\n" }, null);
        Assert.Empty(plan.New);
        Assert.Empty(plan.Kept);
        Assert.Equal(1, plan.Unchanged);
    }

    private static async Task<ImportInspection> Inspect(string path, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return await ImportPipeline.InspectAsync(new ImportSelection([
            new ImportSource(path, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes)))
        ]), cancellationToken: TestContext.Current.CancellationToken);
    }
}
