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
        var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Notas/Diario.md"] = "# Velha\n"
        };
        var plan = ImportDocuments.Plan(inspection, current, null);
        Assert.Equal("# Velha\n", current["Notas/Diario.md"]);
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
        Assert.Equal(("Nota (importado 2).md", "# Nova\n"), Assert.Single(plan.New));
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

    [Theory]
    [InlineData(null, "a (importado).md")]
    [InlineData("Notas", "A (importado).md")]
    [InlineData("Notas", "a (IMPORTADO).MD")]
    public async Task CopyNameRespectsIncomingNamesRegardlessOfCase(string? folder, string incoming)
    {
        static ImportSource Note(string path, string text) => new(path,
            _ => ValueTask.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(text))));
        var inspection = await ImportPipeline.InspectAsync(new ImportSelection([
            Note("A.md", "nova"), Note(incoming, "outra")
        ]), cancellationToken: TestContext.Current.CancellationToken);
        var prefix = folder is null ? "" : folder + "/";
        var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { [prefix + "A.md"] = "original" };

        var plan = ImportDocuments.Plan(inspection, current, folder);

        Assert.Equal(2, plan.New.Count);
        Assert.Equal(2, plan.New.Select(x => x.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains((prefix + incoming, "outra"), plan.New);
        Assert.Contains((prefix + "A (importado 2).md", "nova"), plan.New);
        Assert.Equal("original", Assert.Single(current).Value);
    }

    [Fact]
    public async Task NoteWithSameNameAsEmptyFolderUsesFreeSiblingInTargetFolder()
    {
        var inspection = await Inspect("A.md", "nova");
        var plan = ImportDocuments.Plan(inspection, new Dictionary<string, string>(), "Notas",
            folders: ["notas/a.MD", "Notas/A (importado).md"]);
        Assert.Equal(("Notas/A (importado 2).md", "nova"), Assert.Single(plan.New));
        Assert.Empty(plan.Attachments);
    }

    private static async Task<ImportInspection> Inspect(string path, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return await ImportPipeline.InspectAsync(new ImportSelection([
            new ImportSource(path, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes)))
        ]), cancellationToken: TestContext.Current.CancellationToken);
    }
}
