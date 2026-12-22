using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task Export_DoesNotRepairOrIgnoreATornTableLogWhenTheTableIsClosed() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Directory.CreateTempSubdirectory("numa-closed-table-").FullName;
            var original = Path.Combine(dir, "Notas");
            var previousRoot = MainView.TypedDataFolder;
            var previousPath = UrbeApp.LocalStatePath;
            try
            {
                Directory.CreateDirectory(original);
                File.WriteAllText(Path.Combine(original, "Nota.md"), "Estoque");
                MainView.TypedDataFolder = Path.Combine(dir, "tables");
                UrbeApp.LocalStatePath = Path.Combine(dir, "app", "state.json");
                var (view, window) = await OpenSemanticVaultAsync(dir, original);
                try
                {
                    view.ShowTypedData();
                    var table = view.TypedDataPanel!.Table;
                    Assert.True(table.CreateTable("Estoque", "Item:texto"));
                    Assert.True(table.AddRow(new Dictionary<string, string> { ["Item"] = "Caneta" }));
                }
                finally { window.Close(); }

                var log = Directory.GetFiles(MainView.TypedDataFolder, "data.log", SearchOption.AllDirectories).Single();
                File.AppendAllText(log, "interrompido");
                var before = File.ReadAllBytes(log);
                var (reopened, other) = await OpenSemanticVaultAsync(dir, original);
                try
                {
                    Assert.Null(reopened.TypedDataPanel);
                    var exported = false;
                    reopened.SaveExport = _ => { exported = true; return Task.FromResult<bool?>(true); };
                    await reopened.ExportAsync();
                    Assert.Equal(before, File.ReadAllBytes(log));
                    Assert.False(exported);
                }
                finally { other.Close(); }
                return true;
            }
            finally
            {
                MainView.TypedDataFolder = previousRoot;
                UrbeApp.LocalStatePath = previousPath;
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
