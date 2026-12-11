using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Study;

namespace Urbe.Client.Tests;

/// <summary>
/// NUM-R16, second slice: the notes the app writes for the person without the editor (a study session's baseline and
/// "revistas", the session's podcast draft, the conflict copy of a note changed outside) leave the same trail as any
/// other note write: a version of the replaced text, the document, the "nota:salva" event. Each path is driven through
/// the real app; the old routes (the editor's save, a direct file write) leave no version or no event.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private const string StudyPath = "Estudos/Física.estudo.json";

    private static async Task ChooseInStudyDialogAsync(MainView view, string label)
    {
        await UiWait.UntilAsync(() => view.Dialogs.IsOpen && view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == label), "dialog item " + label);
        ClickButtonWithText(view.Dialogs, label);
    }

    private static async Task<string> NewStudySessionAsync(MainView view, IAssistantApp app)
    {
        await app.CreateNoteAsync("Newton.md", "# Newton\n\nF = ma\n");
        var session = new StudySession { Title = "Física" }.Add(view.Documents!.Get("Newton.md")!.Id, "Newton.md");
        Assert.All(session.Sources, s => Assert.Null(s.Seen));   // an older session: no baseline yet
        var text = session.Serialize();
        await app.CreateNoteAsync(StudyPath, text);
        return text;
    }

    [Fact]
    public async Task MutationPathEquivalence2_StudySessionSavesLeaveAVersionAndTheEvent() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            try
            {
                var (watcher, app) = await WatchAsync(view);
                string Disk(string p) => File.ReadAllText(Path.Combine(vault, p));
                var original = await NewStudySessionAsync(view, app);
                watcher.Saved.Clear();

                // opening an older session gives it its first baseline: a save of the session note
                var open = view.OpenStudySessionAsync(StudyPath);
                await ChooseInStudyDialogAsync(view, "Newton.md");
                await open;
                var baseline = Disk(StudyPath);
                Assert.NotEqual(original, baseline);
                Assert.NotNull(StudySession.Parse(baseline).Sources.Single().Seen);
                AssertTrail(view, StudyPath, "", original, baseline, baseline);
                Assert.Equal([StudyPath], watcher.Saved);

                // "Marcar como revistas" saves it again
                await app.SaveNoteAsync(view.Documents!.Get("Newton.md")!, "# Newton\n\nF = m·a, a segunda lei.\n");
                watcher.Saved.Clear();
                var again = view.OpenStudySessionAsync(StudyPath);
                await ChooseInStudyDialogAsync(view, "Marcar como revistas");
                await again;
                var reviewed = Disk(StudyPath);
                Assert.NotEqual(baseline, reviewed);
                // the person's saves within the history window are one version, as the editor's are: the first replaced text stays
                var version = Assert.Single(view.History.List(view.Documents!.Get(StudyPath)!.Id));
                Assert.Equal(original, version.Content);
                Assert.Equal(reviewed, view.Documents.Get(StudyPath)!.Content);
                Assert.Contains(StudyPath, watcher.Saved);
                window.Close();
                return true;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }, CancellationToken.None));

    [Fact]
    public async Task MutationPathEquivalence2_PodcastDraftIsCreatedThroughThePathWithTheEvent() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            try
            {
                var (watcher, app) = await WatchAsync(view);
                await NewStudySessionAsync(view, app);
                var draft = "Estudos/Física.podcast.md";
                Assert.Null(view.Documents!.Get(draft));
                watcher.Saved.Clear();
                var open = view.OpenStudySessionAsync(StudyPath);
                await ChooseInStudyDialogAsync(view, "Podcast da sessão");
                await open;
                await UiWait.UntilAsync(() => view.Editor.Current?.Path == draft, "podcast draft open");
                Assert.Contains("[[Newton]]", File.ReadAllText(Path.Combine(vault, draft)));
                Assert.NotNull(view.Documents.Get(draft));
                // created, so nothing was replaced: no version; but the same event any created note has
                Assert.Empty(view.History.List(view.Documents.Get(draft)!.Id));
                Assert.Contains(draft, watcher.Saved);
                window.Close();
                return true;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }, CancellationToken.None));

    [Fact]
    public async Task MutationPathEquivalence2_ConflictCopyIsANoteCreatedThroughThePathWithTheEvent() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, dir, vault) = await OpenRealVaultAsync(("Ideias.md", "# Ideias\n\nUma.\n"));
            try
            {
                var (watcher, _) = await WatchAsync(view);
                view.OpenNoteByPath("Ideias.md");
                await Settle(window, view);
                File.WriteAllText(Path.Combine(vault, "Ideias.md"), "# Ideias\n\nUma.\n\nEscrita no computador.\n");
                view.Editor.Editor.Text = "# Ideias\n\nUma.\n\nEscrita no celular.\n";
                watcher.Saved.Clear();
                Assert.True(await view.Editor.SaveAsync());
                var copy = Directory.GetFiles(vault, "Ideias (conflito *.md").Single();
                var relative = Path.GetFileName(copy);
                Assert.Equal("# Ideias\n\nUma.\n\nEscrita no celular.\n", File.ReadAllText(copy));
                Assert.Equal("# Ideias\n\nUma.\n\nEscrita no computador.\n", File.ReadAllText(Path.Combine(vault, "Ideias.md")));
                // the copy is a note of the vault like any created one: document, event, no version (nothing was replaced)
                Assert.NotNull(view.Documents!.Get(relative));
                Assert.Contains(relative, watcher.Saved);
                Assert.Empty(view.History.List(view.Documents.Get(relative)!.Id));
                window.Close();
                return true;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }, CancellationToken.None));
}
