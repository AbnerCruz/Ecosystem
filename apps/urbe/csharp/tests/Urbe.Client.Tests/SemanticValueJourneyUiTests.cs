using System.IO.Compression;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>
/// P20 (#1113): the required proof in the real client. @PersonagemA = Claudio is changed; the note that uses it, the Inspector, a
/// reopened vault and the "Exportar tudo" archive (restored into a clean folder and opened again) all say the new value, and the
/// source of the note that uses the reference is never rewritten. Headless; not DEVICE.
/// </summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task SemanticValue_ChangeReachesTheNoteTheInspectorTheReopenedVaultAndTheExport() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p20-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            const string decl = "# Personagens\n\n@PersonagemA = Claudio ^sym-aaaa1111\n";
            const string use = "# Capítulo\n\n@PersonagemA chegou.\n";
            File.WriteAllText(Path.Combine(vault, "Personagens.md"), decl);
            File.WriteAllText(Path.Combine(vault, "Capitulo.md"), use);
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                // 1. change the value in the app
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.OpenNoteByPath("Capitulo.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                Assert.Contains("Claudio chegou", ReadingText(view));
                view.ShowSemanticInspector("PersonagemA");
                Assert.Equal("Claudio", view.Editor.SemanticInspector.Inspection!.Value);
                await view.Mutations.ApplyAsync(new Urbe.Core.Mutation.NoteMutation("Personagens.md", decl.Replace("Claudio", "Helena"), Urbe.Core.Mutation.MutationActor.Person));
                await UntilNotesSaved(view);
                Dispatcher.UIThread.RunJobs();
                Assert.Contains("Helena chegou", ReadingText(view));
                Assert.Equal("Helena", view.Editor.SemanticInspector.Inspection!.Value);
                window.Close();

                // 2. the disk: the declaration changed, the note that uses the reference was not rewritten
                Assert.Contains("@PersonagemA = Helena", File.ReadAllText(Path.Combine(vault, "Personagens.md")));
                Assert.Equal(use, File.ReadAllText(Path.Combine(vault, "Capitulo.md")));

                // 3. reopened: the same
                var (again, window2) = await OpenSemanticVaultAsync(dir, vault);
                again.OpenNoteByPath("Capitulo.md");
                again.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                Assert.Contains("Helena chegou", ReadingText(again));
                again.ShowSemanticInspector("PersonagemA");
                Assert.Equal("Helena", again.Editor.SemanticInspector.Inspection!.Value);

                // 4. exported through "Exportar tudo": the archive holds the new value and the untouched use
                byte[]? zip = null;
                again.SaveExport = bytes => { zip = bytes; return Task.FromResult<bool?>(true); };
                await again.ExportAsync();
                window2.Close();
                Assert.NotNull(zip);
                using (var archive = new ZipArchive(new MemoryStream(zip!), ZipArchiveMode.Read))
                {
                    string Read(string name) { using var r = new StreamReader(archive.GetEntry(name)!.Open()); return r.ReadToEnd(); }
                    Assert.Contains("@PersonagemA = Helena", Read("Personagens.md"));
                    Assert.DoesNotContain("Claudio", Read("Personagens.md"));
                    Assert.Equal(use, Read("Capitulo.md"));
                }

                // 5. the archive restored into a clean folder and opened again says the same
                var clean = Path.Combine(dir, "limpo");
                Directory.CreateDirectory(clean);
                ZipFile.ExtractToDirectory(WriteTemp(dir, zip!), clean);
                var (restored, window3) = await OpenSemanticVaultAsync(dir, clean);
                restored.OpenNoteByPath("Capitulo.md");
                restored.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                Assert.Contains("Helena chegou", ReadingText(restored));
                restored.ShowSemanticInspector("PersonagemA");
                Assert.Equal("Helena", restored.Editor.SemanticInspector.Inspection!.Value);
                window3.Close();
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));

    private static string WriteTemp(string dir, byte[] bytes)
    {
        var path = Path.Combine(dir, "export.zip");
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
