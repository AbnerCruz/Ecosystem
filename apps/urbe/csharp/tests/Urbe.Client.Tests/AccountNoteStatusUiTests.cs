using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client.Ui;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task P25_NoteShowsLocalSaveBeforeReceiptAndOffersRecoveryOnlyAfterFailure() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-account-note-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            File.WriteAllText(Path.Combine(vault, "Local.md"), "Só neste aparelho");
            var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
            var window = new Window { Width = 390, Height = 800, Content = view };
            var state = AccountNoteStatus.Pending;
            string? trackedPath = null;
            string? queued = null;
            string? receipt = null;
            int writes = 0, retries = 0;
            view.AccountNoteCreated = (path, content) =>
            {
                Assert.Equal(content, File.ReadAllText(Path.Combine(vault, path)));
                trackedPath = path;
            };
            view.AccountNotePersisted = (path, content) =>
            {
                Assert.Equal(trackedPath, path);
                Assert.Equal(content, File.ReadAllText(Path.Combine(vault, path)));
                queued = content;
                state = AccountNoteStatus.Pending;
                writes++;
            };
            view.Editor.GetNoteSyncState = (path, content) => path != trackedPath ? AccountNoteStatus.LocalOnly :
                state == AccountNoteStatus.Confirmed && receipt != content ? AccountNoteStatus.Pending : state;
            view.Editor.RetryNoteSync = path =>
            {
                Assert.Equal(trackedPath, path);
                retries++;
                return Task.CompletedTask;
            };
            bool Status(string text) => view.Editor.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.IsVisible && t.Text == text);
            void More()
            {
                var button = view.Editor.GetLogicalDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) as string == "Mais ações");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            window.Show();
            try
            {
                await view.OpenVaultAsync();
                Assert.Null(trackedPath);
                Assert.Equal(0, writes);
                Assert.NotNull(await view.CreateNoteInNotesAsync("Conta"));
                Assert.Equal("Conta.md", trackedPath);
                view.Editor.SetMode(EditorMode.Fonte);
                Assert.True(Status("Salvo aqui · aguardando sincronização"));

                view.Editor.Editor.Text = "Edição offline";
                Dispatcher.UIThread.RunJobs(); // Avalonia delivers TextChanged on the dispatcher.
                Assert.True(Status("Salvando neste aparelho…"));
                Assert.Equal(0, writes);
                await view.Editor.FlushAsync();
                Assert.Equal(1, writes);
                Assert.Equal("Edição offline", queued);
                Assert.True(Status("Salvo aqui · aguardando sincronização"));

                state = AccountNoteStatus.Syncing;
                view.Editor.RefreshNoteSyncStatus();
                Assert.True(Status("Sincronizando…"));
                state = AccountNoteStatus.Confirmed;
                receipt = "Revisão anterior";
                view.Editor.RefreshNoteSyncStatus();
                Assert.True(Status("Salvo aqui · aguardando sincronização"));
                receipt = queued;
                view.Editor.RefreshNoteSyncStatus();
                Assert.True(Status("Sincronizado"));

                state = AccountNoteStatus.Error;
                view.Editor.RefreshNoteSyncStatus();
                Assert.True(Status("Salvo aqui · erro de sincronização"));
                More();
                ClickButtonWithText(view.ActionSheet, "Tentar sincronizar de novo");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, retries);

                state = AccountNoteStatus.Conflict;
                view.Editor.RefreshNoteSyncStatus();
                Assert.True(Status("Salvo aqui · conflito de sincronização"));
                Assert.Equal("Edição offline", File.ReadAllText(Path.Combine(vault, "Conta.md")));
                Assert.Equal("Só neste aparelho", File.ReadAllText(Path.Combine(vault, "Local.md")));
                Assert.Equal(1, writes);
                return true;
            }
            finally
            {
                window.Close();
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }, TestContext.Current.CancellationToken));
}
