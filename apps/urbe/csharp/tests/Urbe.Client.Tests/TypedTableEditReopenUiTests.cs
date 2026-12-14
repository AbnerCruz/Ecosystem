using System.Reflection;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;
using Urbe.Core.Data.Typed;

namespace Urbe.Client.Tests;

/// <summary>
/// P22 (#1113): a field edited in the table screen of the real client shows in the open note at once, survives closing and reopening the
/// app, and keeps the row's identity (its id) with a higher revision, never a new row. Headless; not DEVICE.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private static string TypedTableReadingText(MainView view) =>
        string.Join("\n", view.Editor.Surface.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)) +
        string.Join("", view.Editor.Surface.GetVisualDescendants().OfType<TextBlock>().SelectMany(t => t.Inlines ?? []).OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text));

    private static async Task UntilTypedNoteAsync(Func<bool> condition, string what)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Dispatcher.UIThread.RunJobs();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds >= 5000)
                throw new Xunit.Sdk.XunitException("Timed out after 5000 ms waiting for: " + what);
            await Task.Delay(5);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public async Task TypedTable_AFieldEditedOnTheScreen_ShowsInTheNote_AndSurvivesReopeningWithTheSameRowIdentity() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p22edit-" + Guid.NewGuid().ToString("N"));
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
                var (view, window) = await OpenTypedDataVaultAsync(dir, vault);
                view.ShowTypedData();
                var table = view.TypedDataPanel!.Table;
                Assert.True(table.CreateTable("Estoque", "Item:texto, Qtd:número"), table.Error);
                Assert.True(table.AddRow(new Dictionary<string, string> { ["Item"] = "Parafuso", ["Qtd"] = "100" }), table.Error);
                var store = (ITypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
                var row = store.List("Estoque").Single();

                view.OpenNoteByPath("Estoque.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                await UntilTypedNoteAsync(() => TypedTableReadingText(view).Contains("100"), "a nota mostra 100");

                // the edit, through the screen's own path
                Assert.True(table.EditCell(row.Id, row.Revision, "Qtd", "77"), table.Error);
                await UntilTypedNoteAsync(() => TypedTableReadingText(view).Contains("77") && !TypedTableReadingText(view).Contains("100"), "a nota mostra 77 na hora");
                var edited = store.Get("Estoque", row.Id)!;
                Assert.True(edited.Revision > row.Revision);
                window.Close();

                // reopened: the same row (same id), the new value, the note follows
                var (again, window2) = await OpenTypedDataVaultAsync(dir, vault);
                again.ShowTypedData();
                var reopened = (ITypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(again)!;
                var back = reopened.List("Estoque").Single();
                Assert.Equal(row.Id, back.Id);
                Assert.Equal(edited.Revision, back.Revision);
                Assert.Equal(77, back.Values["Qtd"]!.GetValue<double>());
                again.OpenNoteByPath("Estoque.md");
                again.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                await UntilTypedNoteAsync(() => TypedTableReadingText(again).Contains("77"), "a nota reaberta mostra 77");
                Assert.Equal(note, File.ReadAllText(Path.Combine(vault, "Estoque.md")));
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
