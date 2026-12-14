using Avalonia.Controls;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core.Semantics;

namespace Urbe.Client.Tests;

/// <summary>
/// Item 5 of the audit, fed by the app: a note moved to the Lixeira changes the diagnostics of the notes that use its names, and
/// restoring it brings the resolution back. Read-only: the using note and the declaring text keep their bytes (headless; not DEVICE).
/// </summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task SemanticDiagnostics_FollowTheTrashAndTheRestoreWithoutChangingData() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-semtrash-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            var decl = "# Personagens\n\n@PersonagemA = Claudio ^sym-aaaa1111\n";
            var use = "# Capítulo\n\n@PersonagemA chegou.\n";
            File.WriteAllText(Path.Combine(vault, "Personagens.md"), decl);
            File.WriteAllText(Path.Combine(vault, "Capitulo.md"), use);
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.OpenNoteByPath("Capitulo.md");
                Dispatcher.UIThread.RunJobs();
                Assert.Empty(view.SemanticDiagnosticsOfOpenNote());
                var usingBytes = File.ReadAllBytes(Path.Combine(vault, "Capitulo.md"));
                var id = view.Documents!.Get("Personagens.md")!.Id;

                // the declaring note goes to the Lixeira: the use is not "missing", it says where the declaration is
                Assert.True(await view.DeleteNoteAsync("Personagens.md", confirmed: true));
                Dispatcher.UIThread.RunJobs();
                var gone = Assert.Single(view.SemanticDiagnosticsOfOpenNote());
                Assert.Equal(SemanticDiagnosticCode.Trashed, gone.Code);
                Assert.Contains("lixeira", gone.Message);
                view.ShowSemanticInspector("PersonagemA");
                Assert.Equal(SemanticInspectionState.Trashed, view.Editor.SemanticInspector.Inspection!.State);
                Assert.Equal(usingBytes, File.ReadAllBytes(Path.Combine(vault, "Capitulo.md")));   // nothing was written for the diagnostic

                // restoring it brings the resolution back, with the same text
                await view.RestoreFromTrashAsync(id);
                Dispatcher.UIThread.RunJobs();
                await UiWait.UntilAsync(() => view.SemanticDiagnosticsOfOpenNote().Count == 0, "the restored declaration resolves again");
                view.ShowSemanticInspector("PersonagemA");
                Assert.Equal(SemanticInspectionState.Resolved, view.Editor.SemanticInspector.Inspection!.State);
                Assert.Equal("Claudio", view.Editor.SemanticInspector.Inspection.Value);
                Assert.Equal(usingBytes, File.ReadAllBytes(Path.Combine(vault, "Capitulo.md")));
                await UntilNotesSaved(view);
                Assert.Equal(decl, File.ReadAllText(Path.Combine(vault, "Personagens.md")));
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
