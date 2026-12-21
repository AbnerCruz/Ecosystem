using System.Reflection;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core.Data;
using Urbe.Core.Data.Typed;

namespace Urbe.Client.Tests;

/// <summary>
/// P22 (#1113) in the real client: a note whose ```dados block reads <c>tabela:Estoque</c> shows the rows of the user's typed table, an
/// edit of a field shows in the open note by itself, and the note's own text is never rewritten. Headless; not DEVICE.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private static ITypedDataStore TypedStoreOfView(MainView view) =>
        (ITypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;

    [Fact]
    public async Task TypedTableBlock_FollowsAFieldEditInTheOpenNote_AndSurvivesReopening() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p22ui-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            const string note = "# Estoque\n\n```dados\nfonte: tabela:Estoque\nordenar por Item\n```\n";
            File.WriteAllText(Path.Combine(vault, "Estoque.md"), note);
            var previousState = UrbeApp.LocalStatePath;
            var previousRoot = MainView.TypedDataFolder;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.ShowTypedData();
                var store = TypedStoreOfView(view);
                store.Commit([
                    DataOp.CreateType(new TypeDef("Estoque", 1, [new("Item", FieldKind.Text, Required: true), new("Qtd", FieldKind.Number)])),
                    DataOp.Insert("Estoque", new Dictionary<string, object?> { ["Item"] = "Parafuso", ["Qtd"] = 100 }, id: "e1"),
                    DataOp.Insert("Estoque", new Dictionary<string, object?> { ["Item"] = "Porca", ["Qtd"] = 40 }, id: "e2")]);

                view.OpenNoteByPath("Estoque.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                await UiWait.UntilAsync(() => ReadingText(view).Contains("Parafuso") && ReadingText(view).Contains("100"), "a tabela aparece na nota", 5000, () => { Dispatcher.UIThread.RunJobs(); });

                // an edit of a field in the database shows in the open note, without reopening it
                var e1 = store.Get("Estoque", "e1")!;
                var table = view.TypedDataPanel!.Table;
                Assert.True(table.Select("Estoque"));
                Assert.True(table.EditCell("e1", e1.Revision, "Qtd", "77"), table.Error);
                await UiWait.UntilAsync(() => ReadingText(view).Contains("77") && !ReadingText(view).Contains("100"), "a nota acompanha o campo editado", 5000, () => { Dispatcher.UIThread.RunJobs(); });

                // the note holds the source and the steps, never a copy of the rows
                Assert.Equal(note, File.ReadAllText(Path.Combine(vault, "Estoque.md")));
                window.Close();

                // reopened: the same
                var (again, window2) = await OpenSemanticVaultAsync(dir, vault);
                again.OpenNoteByPath("Estoque.md");
                again.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                await UiWait.UntilAsync(() => ReadingText(again).Contains("77") && ReadingText(again).Contains("Porca"), "a nota reaberta mostra o campo editado", 5000, () => { Dispatcher.UIThread.RunJobs(); });
                window2.Close();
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
