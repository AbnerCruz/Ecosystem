using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;

namespace Urbe.Client.Tests;

/// <summary>
/// ADR-0056 reactive graph, consumed (dossier 09): when a declaration's value changes, only the notes that depend on it are
/// refreshed in the reading view, Conexões and the Inspector. Headless; not DEVICE.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private static string ReadingText(MainView view) =>
        string.Join("\n", view.Editor.Surface.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)) +
        string.Join("", view.Editor.Surface.GetVisualDescendants().OfType<TextBlock>().SelectMany(t => t.Inlines ?? []).OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text));

    [Fact]
    public async Task SemanticChange_RefreshesOnlyTheDependentsOfTheDeclaration() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-semchg-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            const string decl = "# Personagens\n\n@A = Claudio ^sym-aaaa1111\n@B = Valdória ^sym-bbbb2222\n";
            File.WriteAllText(Path.Combine(vault, "Personagens.md"), decl);
            File.WriteAllText(Path.Combine(vault, "Capitulo.md"), "# Capítulo\n\n@A chegou.\n");
            File.WriteAllText(Path.Combine(vault, "Outro.md"), "# Outro\n\n@B ao fundo.\n");
            File.WriteAllText(Path.Combine(vault, "Nada.md"), "# Nada\n\nsem referências\n");
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                foreach (var (w, h, tag) in new[] { (412.0, 860.0, "phone"), (1100.0, 760.0, "desktop") })
                {
                    File.WriteAllText(Path.Combine(vault, "Personagens.md"), decl);
                    File.WriteAllText(Path.Combine(vault, "Capitulo.md"), "# Capítulo\n\n@A chegou.\n");
                    var (view, window) = await OpenSemanticVaultAsync(dir, vault, w, h);
                    async Task Edit(string path, string content)
                    {
                        await view.Mutations.ApplyAsync(new Urbe.Core.Mutation.NoteMutation(path, content, Urbe.Core.Mutation.MutationActor.Person));
                        await UntilNotesSaved(view);
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                    }
                    void Look(string path, bool inspector)
                    {
                        view.OpenNoteByPath(path);
                        view.Editor.ReadOnly = true;
                        if (inspector) view.ShowSemanticInspector(); else view.ShowEditorConnections();
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                    }
                    var others = Directory.GetFiles(vault).Where(f => !f.EndsWith("Personagens.md")).ToDictionary(f => f, File.ReadAllBytes);

                    // a dependent is open with Conexões: its reading and the panel follow the new value; the Inspector (hidden) is not touched
                    Look("Capitulo.md", inspector: false);
                    Assert.Contains("Claudio chegou", ReadingText(view));
                    var start = view.SemanticRefreshes;
                    await Edit("Personagens.md", decl.Replace("Claudio", "Helena" + tag));
                    var afterA = view.SemanticRefreshes;
                    Assert.Equal(start with { Reading = start.Reading + 1, Connections = start.Connections + 1 }, afterA);
                    Assert.Contains("Helena" + tag + " chegou", ReadingText(view));
                    await Pump(30);
                    Snapshot(window, $"native-semantic-reactive-conexoes-{tag}.png");

                    // the same with the Inspector shown: it shows the new value, Conexões (hidden) is not touched
                    view.ShowSemanticInspector("A");
                    Assert.Equal("Helena" + tag, view.Editor.SemanticInspector.Inspection!.Value);
                    await Edit("Personagens.md", decl.Replace("Claudio", "Lucia" + tag));
                    var afterB = view.SemanticRefreshes;
                    Assert.Equal(afterA with { Reading = afterA.Reading + 1, Inspector = afterA.Inspector + 1 }, afterB);
                    Assert.Equal("Lucia" + tag, view.Editor.SemanticInspector.Inspection!.Value);
                    Assert.Contains("Lucia" + tag + " chegou", ReadingText(view));
                    await Pump(30);
                    Snapshot(window, $"native-semantic-reactive-inspetor-{tag}.png");
                    afterA = afterB;

                    // an edit that changes no declaration touches no panel
                    await Edit("Capitulo.md", "# Capítulo\n\n@A chegou cedo.\n");
                    Assert.Equal(afterA, view.SemanticRefreshes);

                    // notes that do not depend on @A: nothing is refreshed when @A changes
                    foreach (var unrelated in new[] { "Outro.md", "Nada.md" })
                    {
                        Look(unrelated, inspector: unrelated == "Nada.md");
                        var before = view.SemanticRefreshes;
                        await Edit("Personagens.md", decl.Replace("Claudio", "Outra" + unrelated.Length + tag));
                        Assert.Equal(before, view.SemanticRefreshes);
                    }

                    // nothing but the edited declaration note was written
                    foreach (var (file, bytes) in others.Where(o => !o.Key.EndsWith("Capitulo.md"))) Assert.Equal(bytes, File.ReadAllBytes(file));
                    window.Close();
                }
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
