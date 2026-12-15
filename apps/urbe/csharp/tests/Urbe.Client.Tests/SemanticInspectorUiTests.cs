using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core.Semantics;

namespace Urbe.Client.Tests;

/// <summary>Numa semantic Inspector (dossier 09 §9 #3): inspection without implicit writes over the real vault session (headless; not DEVICE).</summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task SemanticInspector_ShowsIdentityValueConsumersAndDiagnosticsWithoutWriting() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-seminsp-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            File.WriteAllText(Path.Combine(vault, "Personagens.md"), "# Personagens\n\n@PersonagemA = Claudio ^sym-aaaa1111\n@Cidade = Valdória ^sym-bbbb2222\n");
            File.WriteAllText(Path.Combine(vault, "Capitulo.md"), "# Capítulo I\n\n@PersonagemA chegou às muralhas de @Cidade.\n\n@Fantasma não foi declarado.\n");
            File.WriteAllText(Path.Combine(vault, "Capitulo2.md"), "# Capítulo II\n\n@PersonagemA partiu.\n");
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                foreach (var (w, h, tag) in new[] { (412.0, 860.0, "phone"), (1100.0, 760.0, "desktop") })
                {
                    var (view, window) = await OpenSemanticVaultAsync(dir, vault, w, h);
                    var before = Directory.GetFiles(vault, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);
                    view.OpenNoteByPath("Capitulo.md");
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();

                    // default: the first name that leads nowhere
                    view.ShowSemanticInspector();
                    var panel = view.Editor.SemanticInspector;
                    Assert.True(panel.IsVisible);
                    Assert.Equal("Fantasma", panel.Inspection!.Name);
                    Assert.Equal(SemanticInspectionState.Missing, panel.Inspection.State);
                    Assert.Contains(panel.Inspection.Diagnostics, d => d.Code == SemanticDiagnosticCode.Missing);
                    Assert.Contains(panel.Lines, l => l.Contains("Fantasma"));
                    await Pump(30);
                    Snapshot(window, $"native-semantic-inspector-missing-{tag}.png");

                    // a declaration: identity, value, declaring note, consumers in two notes
                    view.ShowSemanticInspector("PersonagemA");
                    var i = panel.Inspection!;
                    Assert.Equal(SemanticInspectionState.Resolved, i.State);
                    Assert.Equal("Claudio", i.Value);
                    Assert.Equal("Personagens.md", i.DeclaringPath);
                    Assert.Matches(@"^.+/sym-aaaa1111$", i.Identity!);
                    Assert.Equal(["Capitulo.md", "Capitulo2.md"], i.Consumers.Select(c => c.Path).OrderBy(p => p));
                    Assert.Contains(panel.Lines, l => l == "Claudio");
                    Assert.Contains(panel.GetLogicalDescendants().OfType<Button>(), b =>
                        AutomationProperties.GetName(b) == "Editar valor de @PersonagemA" && b.IsEnabled);
                    await Pump(30);
                    Snapshot(window, $"native-semantic-inspector-resolved-{tag}.png");

                    // a consumer opens its note; the panel follows with the same name
                    panel.ChooseNote("Capitulo2.md");
                    await Pump(10);
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal("Capitulo2.md", view.Editor.Current!.Path);
                    Assert.Equal("PersonagemA", panel.Inspection!.Name);

                    // one side panel at a time
                    view.ShowEditorConnections();
                    Assert.False(panel.IsVisible);

                    // nothing was written by inspecting
                    await UntilNotesSaved(view);
                    foreach (var (file, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(file));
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

    [Fact]
    public async Task SemanticInspector_NamesACycleAndAnAmbiguity() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-seminsp2-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            File.WriteAllText(Path.Combine(vault, "Ciclo.md"), "@X = @Y ^sym-xxxx0001\n@Y = @X ^sym-yyyy0002\n\n@X\n");
            File.WriteAllText(Path.Combine(vault, "A.md"), "@D = 1 ^sym-aaaa0001\n");
            File.WriteAllText(Path.Combine(vault, "B.md"), "@D = 2 ^sym-bbbb0001\n");
            File.WriteAllText(Path.Combine(vault, "U.md"), "# U\n\n@D\n");
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault, 412, 860);
                view.OpenNoteByPath("Ciclo.md");
                Dispatcher.UIThread.RunJobs();
                view.ShowSemanticInspector("X");
                var panel = view.Editor.SemanticInspector;
                Assert.Contains(panel.Inspection!.Diagnostics, d => d.Code == SemanticDiagnosticCode.Cycle);
                Assert.Contains(panel.Lines, l => l.Contains("ciclo @X"));
                await Pump(30);
                Snapshot(window, "native-semantic-inspector-cycle-phone.png");
                view.OpenNoteByPath("U.md");
                Dispatcher.UIThread.RunJobs();
                view.ShowSemanticInspector("D");
                Assert.Equal(SemanticInspectionState.Ambiguous, panel.Inspection!.State);
                Assert.Equal(2, panel.Inspection.Candidates.Count);
                Assert.DoesNotContain(panel.GetLogicalDescendants().OfType<Button>(), b =>
                    AutomationProperties.GetName(b)?.StartsWith("Editar valor de @", StringComparison.Ordinal) == true);
                await Pump(30);
                Snapshot(window, "native-semantic-inspector-ambiguous-phone.png");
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
