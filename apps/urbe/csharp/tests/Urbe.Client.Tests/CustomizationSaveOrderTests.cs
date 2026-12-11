using System.Text.Json.Nodes;
using Urbe.Client;

namespace Urbe.Client.Tests;

/// <summary>Two saves of the look in a row (a quick second tap while the first is still being written) never both create tema.json.</summary>
public sealed class CustomizationSaveOrderTests
{
    [Fact]
    public async Task SaveAsync_ASecondSaveWhileTheFirstIsBeingWritten_WaitsAndUpdatesTheFileInsteadOfCreatingItAgain()
    {
        var writes = new List<(string Text, bool Exists)>();
        var firstStarted = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var created = false;
        var c = new Customization();
        c.Writer = async (path, text, exists) =>
        {
            if (!exists && created) throw new IOException("Já existe um arquivo com esse nome: " + path);
            if (!exists) created = true;
            writes.Add((text, exists));
            firstStarted.TrySetResult();
            await release.Task;
        };
        var first = c.SaveAsync(new JsonObject { ["tema"] = "oceano" });
        await firstStarted.Task;
        var second = c.SaveAsync(new JsonObject { ["tema"] = "claro" });   // the first write has not returned: FileContent is still null
        release.SetResult();
        await first;
        await second;
        Assert.Equal(2, writes.Count);
        Assert.False(writes[0].Exists);
        Assert.True(writes[1].Exists);
        Assert.Contains("claro", c.FileContent);
    }
}
