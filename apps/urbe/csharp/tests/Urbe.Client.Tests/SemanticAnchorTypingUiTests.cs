using Avalonia.Threading;
using Urbe.Client;

namespace Urbe.Client.Tests;

/// <summary>
/// ADR-0056 anchoring race (REVISAO-ADVERSARIAL-2, suspeita): text typed while the anchoring write is in flight must not be
/// lost, and the file and the editor must converge on the same text after the next save (headless; not DEVICE).
/// Mutation check (worktree, not committed): removing the `current.Path == note.Path && HasChanges` early return in
/// EditorOverlay.OpenDirect makes this test FAIL (typed text discarded); with the code restored it passes.
/// </summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task SemanticAnchor_TypingDuringTheAnchoringWriteIsNeverLost() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-semrace-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            var path = Path.Combine(vault, "Nota.md");
            var original = "# Nota\n\n@Nome = valor\n";
            File.WriteAllText(path, original);
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.OpenNoteByPath("Nota.md");
                Dispatcher.UIThread.RunJobs();

                // the gate: the anchoring write has reached the disk; the person types before the client reopens the note
                var typed = "";
                var fired = false;
                view.Mutations.Mutated += record =>
                {
                    if (fired || record.Actor.Kind != Urbe.Core.Mutation.MutationActorKind.Person) return;
                    fired = true;
                    typed = view.Editor.Editor.Text + "digitado durante a ancora\n";
                    view.Editor.Editor.Text = typed;
                };

                view.Editor.Editor.Text = original + "Fim.\n";
                Assert.True(await view.Editor.SaveAsync());
                await view.AnchoringIdle;
                Assert.True(fired, "the anchoring write did not happen");
                Assert.Contains("digitado durante a ancora", view.Editor.Editor.Text);   // not discarded by the reopen

                // saving converges: the file holds the typed text, with the declaration anchored
                if (view.Editor.HasChanges) Assert.True(await view.Editor.SaveAsync());
                await view.AnchoringIdle;
                if (view.Editor.HasChanges) Assert.True(await view.Editor.SaveAsync());
                await view.AnchoringIdle;
                var disk = File.ReadAllText(path);
                Assert.Contains("digitado durante a ancora\n", disk);
                Assert.EndsWith("Fim.\ndigitado durante a ancora\n", disk.Replace(System.Text.RegularExpressions.Regex.Match(disk, @" \^sym-[a-z2-7]{8}").Value, ""));
                Assert.Matches(@"@Nome = valor \^sym-[a-z2-7]{8}\n", disk);
                Assert.Single(System.Text.RegularExpressions.Regex.Matches(disk, @"\^sym-"));
                Assert.Equal(disk, view.Editor.Editor.Text);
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
