using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

public sealed class ImportBinaryKeepBothTests
{
    [Theory]
    [InlineData(".png")]
    [InlineData(".pdf")]
    [InlineData(".mp3")]
    public async Task ALocalCollisionKeepsBothBytesAndReservesNames(string extension)
    {
        var filename = "foto" + extension;
        var bytes = new byte[] { 2, 4, 6 };
        var inspection = await Inspect(filename, bytes);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Pasta/" + filename, "Pasta/foto (importado)" + extension };
        var plan = ImportDocuments.Plan(inspection, new Dictionary<string, string>(), "Pasta", files,
            identicalAttachments: new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        Assert.Contains("Pasta/" + filename, plan.Kept);
        var copy = Assert.Single(plan.Attachments);
        Assert.Equal("Pasta/foto (importado 2)" + extension, copy.Path);
        Assert.Equal(bytes, copy.Bytes);
    }

    [Fact]
    public async Task OnlyVerifiedIdenticalBytesAvoidACopyAndAccountCollisionsRemainRefused()
    {
        var inspection = await Inspect("foto.png", [7, 8]);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "foto.png" };
        var local = ImportDocuments.Plan(inspection, new Dictionary<string, string>(), null, names,
            identicalAttachments: names);
        Assert.Empty(local.Attachments);
        Assert.Empty(local.Kept);
        Assert.Equal(1, local.Unchanged);
        var account = ImportDocuments.Plan(inspection, new Dictionary<string, string>(), null, names);
        Assert.Empty(account.Attachments);
        Assert.Equal("foto.png", Assert.Single(account.Kept)); // current account admission guard refuses this plan
    }

    private static async Task<ImportInspection> Inspect(string path, byte[] bytes) =>
        await ImportPipeline.InspectAsync(new ImportSelection([
            new ImportSource(path, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes)))
        ]), cancellationToken: TestContext.Current.CancellationToken);
}
