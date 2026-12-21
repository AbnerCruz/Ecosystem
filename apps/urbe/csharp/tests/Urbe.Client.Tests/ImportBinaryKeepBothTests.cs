using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>Q6: an image that already exists with other bytes is kept beside the current file, not dropped.</summary>
public sealed class ImportBinaryKeepBothTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    [Fact]
    public async Task ADifferentImageIsKeptBesideTheCurrentOne()
    {
        var inspection = await Inspect("Fotos/capa.png", Png);
        var plan = ImportDocuments.Plan(inspection, new Dictionary<string, string>(), null,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Fotos/capa.png" }, folders: null);
        Assert.Contains("Fotos/capa.png", plan.Kept);
        var copy = Assert.Single(plan.Attachments);
        Assert.Equal("Fotos/capa (importado).png", copy.Path);
        Assert.Equal(Png, copy.Bytes);
    }

    [Fact]
    public async Task TheSameBytesAreNotCopied()
    {
        var inspection = await Inspect("capa.png", Png);
        var plan = ImportDocuments.Plan(inspection, new Dictionary<string, string>(), null,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "capa.png" }, folders: null,
            new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { ["capa.png"] = Png });
        Assert.Empty(plan.Attachments);
        Assert.Empty(plan.Kept);
        Assert.Equal(1, plan.Unchanged);
    }

    private static async Task<ImportInspection> Inspect(string path, byte[] bytes) =>
        await ImportPipeline.InspectAsync(new ImportSelection([
            new ImportSource(path, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes)))
        ]), cancellationToken: TestContext.Current.CancellationToken);
}
