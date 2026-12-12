using System.Text;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>Incorporating documents never overwrites what the vault already has, and says so (#1107, data preservation).</summary>
public sealed class ImportDocumentsPreservationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ValueTask<ImportInspection> Inspect(params (string Path, byte[] Bytes)[] files) =>
        ImportPipeline.InspectAsync(new ImportSelection(files.Select(f => new ImportSource(f.Path, _ => ValueTask.FromResult<Stream>(new MemoryStream(f.Bytes, false)))).ToList(), IsDirectory: true), cancellationToken: Token);

    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public async Task ADifferentDocumentAtTheSamePath_IsKept_NeverOverwritten_AndReported()
    {
        var plan = ImportDocuments.Plan(await Inspect(("Nota.md", B("outro texto\n")), ("Nova.md", B("nova\n")), ("Igual.md", B("igual\n"))),
            new Dictionary<string, string> { ["Nota.md"] = "meu texto\n", ["Igual.md"] = "igual\n" }, null);

        Assert.Equal(["Nota.md"], plan.Kept);
        Assert.Equal(1, plan.Unchanged);
        Assert.Equal([("Nova.md", "nova\n")], plan.New);   // the vault's "Nota.md" is not in the plan to write at all
    }

    [Fact]
    public async Task APathThatDiffersOnlyByCase_IsTreatedAsTheSameDocument_NotAsANewOne()
    {
        var plan = ImportDocuments.Plan(await Inspect(("nota.md", B("outro\n"))), new Dictionary<string, string> { ["Nota.md"] = "meu\n" }, null);

        Assert.Empty(plan.New);
        Assert.Equal(["nota.md"], plan.Kept);
    }

    [Fact]
    public async Task AnExistingAttachment_IsKept_AndAHiddenFileIsSkipped_AndTheTargetFolderApplies()
    {
        var plan = ImportDocuments.Plan(await Inspect(("foto.png", [1, 2, 3]), (".urbe/notas.json", B("{}")), ("a.md", B("a\n"))),
            new Dictionary<string, string>(), "Importados", new HashSet<string> { "Importados/foto.png" });

        Assert.Equal(["Importados/foto.png"], plan.Kept);
        Assert.Contains(plan.Skipped, p => p.EndsWith(".urbe/notas.json"));
        Assert.Equal([("Importados/a.md", "a\n")], plan.New);
        Assert.Empty(plan.Attachments);
    }

    [Fact]
    public async Task ATextDocumentThatIsNotValidUtf8_IsRefusedAtInspection_NotHalfPlanned()
    {
        await Assert.ThrowsAnyAsync<InvalidDataException>(async () => await Inspect(("Ruim.md", [0xFF, 0xFE, 0x41, 0xC3, 0x28])));
    }
}
