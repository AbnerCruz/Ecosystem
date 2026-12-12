using System.Reflection;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;
using Urbe.Core.Tests.Sync;

namespace Urbe.Client.Tests;

/// <summary>
/// P22 (#1113, Mai 7655758121): an edit of a table that arrives from ANOTHER profile shows in the note that is already open and reads
/// <c>tabela:</c>, not only in the table screen. Two profiles over one in-memory server; headless; not DEVICE.
/// </summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task TypedTableBlock_ShowsAnEditReceivedFromAnotherProfile_InTheNoteThatIsAlreadyOpen() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p22rx-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            const string note = "# Estoque\n\n```dados\nfonte: tabela:Estoque\nordenar por Item\n```\n";
            File.WriteAllText(Path.Combine(vault, "Estoque.md"), note);
            var previousState = UrbeApp.LocalStatePath;
            var previousRoot = MainView.TypedDataFolder;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
            var server = new InMemorySyncAuthority();
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.ShowTypedData();
                var mine = (SyncedTypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
                mine.Commit([
                    DataOp.CreateType(new TypeDef("Estoque", 1, [new("Item", FieldKind.Text, Required: true), new("Qtd", FieldKind.Number)])),
                    DataOp.Insert("Estoque", new Dictionary<string, object?> { ["Item"] = "Parafuso", ["Qtd"] = 100 }, id: "e1")]);
                Assert.False(mine.Sync(server, "espaco").Interrupted);

                view.OpenNoteByPath("Estoque.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                await UiWait.UntilAsync(() => ReadingText(view).Contains("100"), "a nota mostra o valor antigo", 5000, () => Dispatcher.UIThread.RunJobs());

                // the other profile pulls, edits and pushes
                using (var other = SyncedTypedDataStore.Open(Path.Combine(dir, "outro-perfil")))
                {
                    Assert.False(other.Sync(server, "espaco").Interrupted);
                    var e1 = other.Get("Estoque", "e1")!;
                    other.Commit([DataOp.Update("Estoque", "e1", e1.Revision, new Dictionary<string, object?> { ["Qtd"] = 77 })]);
                    Assert.False(other.Sync(server, "espaco").Interrupted);
                }

                // this profile receives it (the sync worker would do exactly this, then say so): the open note follows
                var summary = mine.Sync(server, "espaco");
                Assert.True(summary.Pulled > 0);
                typeof(MainView).GetMethod("OnTypedDataReceived", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, null);
                await UiWait.UntilAsync(() => ReadingText(view).Contains("77") && !ReadingText(view).Contains("100"), "a nota aberta mostra o valor recebido", 5000, () => Dispatcher.UIThread.RunJobs());

                Assert.Equal(note, File.ReadAllText(Path.Combine(vault, "Estoque.md")));   // text untouched
                window.Close();
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previousState;
                MainView.TypedDataFolder = previousRoot;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
