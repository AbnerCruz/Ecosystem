using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;

namespace Urbe.Client.Tests;

/// <summary>F4: the Conexões panel lists the note's links that lead to no note (or to several) with why, first, and changes no file.</summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task Connections_ListBrokenAndAmbiguousLinksWithWhy() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-broken-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(Path.Combine(vault, "Pessoal"));
            Directory.CreateDirectory(Path.Combine(vault, "Trabalho"));
            File.WriteAllText(Path.Combine(vault, "Centro.md"), "# Centro\n\nVeja [[Amiga]], [[Fantasma]] e [[Ideias]].\n\nTambém [a nota que sumiu](Sumiu.md) e [a viva](Amiga.md).\n");
            File.WriteAllText(Path.Combine(vault, "Amiga.md"), "# Amiga\n\n[[Centro]]\n");
            File.WriteAllText(Path.Combine(vault, "Pessoal", "Ideias.md"), "# Ideias\n");
            File.WriteAllText(Path.Combine(vault, "Trabalho", "Ideias.md"), "# Ideias\n");
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
                var window = new Window { Width = 412, Height = 860, Content = view };
                window.Show();
                await view.OpenVaultAsync();
                await Settle(window, view);
                await UntilNotesSaved(view);
                var before = Directory.GetFiles(vault, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);

                view.OpenNoteByPath("Centro.md");
                Dispatcher.UIThread.RunJobs();
                view.ShowEditorConnections();
                var panel = view.Editor.Connections;
                Assert.True(panel.IsVisible);
                Assert.Equal(["Link quebrado: [[Fantasma]]. Não existe nenhuma nota para [[Fantasma]].",
                    "Link quebrado: [[Ideias]]. [[Ideias]] pode ser “Pessoal/Ideias.md” ou “Trabalho/Ideias.md”. Use o caminho completo para escolher.",
                    "Link quebrado: (Sumiu.md). Não existe nenhuma nota para (Sumiu.md)."], panel.BrokenItems);
                var texts = panel.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
                Assert.Contains("LINKS QUEBRADOS · 3", texts);
                Assert.Contains("Sem nota · linha 3", texts);
                Assert.Contains("Mais de uma nota · linha 3: Pessoal/Ideias.md, Trabalho/Ideias.md", texts);
                Assert.Contains("Sem nota · linha 5", texts);
                await Pump(30);
                Snapshot(window, "native-broken-links-phone.png");

                // a note with no broken link shows no section
                view.OpenNoteByPath("Amiga.md");
                Dispatcher.UIThread.RunJobs();
                view.ShowEditorConnections();
                Assert.Empty(panel.BrokenItems);
                Assert.DoesNotContain(panel.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("LINKS QUEBRADOS", StringComparison.Ordinal) == true);

                // diagnosing is read-only
                Assert.Equal(before.Keys.Order(), Directory.GetFiles(vault, "*", SearchOption.AllDirectories).Order());
                foreach (var (file, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(file));
                window.Close();
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
