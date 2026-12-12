using System.Net;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;
using Urbe.Core.Tests.Sync;

namespace Urbe.Client.Tests;

/// <summary>
/// Slice 4 of note sync: the settings, the status and the worker, on the real MainView with a real folder vault. The server is the
/// faithful in-memory authority (the real eco-sync server is exercised in tests/eco-sync-numa, which cannot reference Avalonia.Headless).
/// </summary>
public sealed partial class HeadlessUiTests
{
    private const string SyncToken = "tok-segredo-7f3a91c2";

    private sealed class SyncRig : IDisposable
    {
        public required string Dir, Vault, DeviceFolder;
        public required MainView View;
        public required Window Window;
        public required InMemorySyncAuthority Remote;
        public List<NoteSyncPhase> Phases { get; } = [];
        public NoteSyncStatus Status => View.SyncStatus;
        public void Dispose() { try { Window.Close(); } catch { } try { Directory.Delete(Dir, true); } catch (IOException) { } }
        public string Disk(string path) => File.ReadAllText(Path.Combine(Vault, path));
    }

    private static async Task<SyncRig> OpenSyncRigAsync(Func<ISyncAuthority, ISyncAuthority>? wrap = null, NoteSyncOptions? options = null, ISyncUiThread? ui = null, Action<string>? seed = null, double width = 412, double height = 860)
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-syncui-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Alfa.md"), "# Alfa\n\nPrimeira nota.\n");
        File.WriteAllText(Path.Combine(vault, "Beta.md"), "# Beta\n\nSegunda nota.\n");
        seed?.Invoke(vault);
        var remote = new InMemorySyncAuthority();
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")))
        {
            SyncDeviceStorage = new FolderAssistantStorage(Path.Combine(dir, "assistant")),
            SyncAuthorityFactory = _ => wrap?.Invoke(remote) ?? remote,
            SyncOptions = options ?? new NoteSyncOptions { Debounce = TimeSpan.FromMilliseconds(40), MaxWait = TimeSpan.FromSeconds(2), RetryDelays = [TimeSpan.FromMilliseconds(80)], DeferredRetry = TimeSpan.FromMilliseconds(80) }
        };
        if (ui is not null) view.SyncUiThread = ui;
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        var rig = new SyncRig { Dir = dir, Vault = vault, DeviceFolder = Path.Combine(dir, "assistant"), View = view, Window = window, Remote = remote };
        view.SyncStatusChanged += s => { if (rig.Phases.Count == 0 || rig.Phases[^1] != s.Phase) rig.Phases.Add(s.Phase); };
        await view.OpenVaultAsync();
        await Settle(window, view);
        return rig;
    }

    private static async Task<bool> SyncWait(Func<bool> condition, int timeoutMs = 8000)
    {
        for (int waited = 0; waited < timeoutMs; waited += 20)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return true;
            await Task.Delay(20);
        }
        Dispatcher.UIThread.RunJobs();
        return condition();
    }

    private static Task<bool> SyncWaitPhase(SyncRig rig, NoteSyncPhase phase, int timeoutMs = 8000) => SyncWait(() => rig.Status.Phase == phase, timeoutMs);

    /// <summary>The Explorer (where the sync line is), not the editor, for a capture.</summary>
    private static async Task ShowExplorerAsync(SyncRig rig, params string[] closing)
    {
        foreach (var path in closing) await rig.View.Editor.CloseTabAsync(path);
        rig.View.ShowNotes();
        await Pump(120);
    }

    /// <summary>Regression (lab #1107, D3): on a phone the conflict state made the dialog taller than the screen, with Salvar below the fold.</summary>
    private static void AssertSyncActionsInView(SyncRig rig)
    {
        var dialogs = rig.View.Dialogs;
        foreach (var name in new[] { "Salvar", "Fechar", "Sincronizar agora" })
        {
            var button = dialogs.GetLogicalDescendants().OfType<Button>().First(b => b.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == name));
            var top = Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(0, 0), rig.Window) ?? default;
            var box = new Avalonia.Rect(top, button.Bounds.Size);
            Assert.True(box.Top >= 0 && box.Bottom <= rig.Window.Bounds.Height - 8, name + " is in view (" + box + " in " + rig.Window.Bounds.Size + ")");
        }
        var forget = dialogs.GetLogicalDescendants().OfType<Urbe.Client.Ui.UrbeButton>().FirstOrDefault(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Esquecer o token deste aparelho");
        if (forget is not null) Assert.NotEqual(Urbe.Client.Ui.ButtonKind.Ghost, forget.Kind);   // a button with an outline, not loose text
    }

    private static string? Enable(SyncRig rig) => rig.View.ApplySyncSettings(true, "http://127.0.0.1:5077", "vault-de-teste", SyncToken);

    private static async Task EditAsync(SyncRig rig, string path, string text)
    {
        rig.View.OpenNoteByPath(path);
        Dispatcher.UIThread.RunJobs();
        rig.View.Editor.SetMode(EditorMode.Fonte);
        rig.View.Editor.Editor.Text = text;
        Assert.True(await rig.View.Editor.SaveAsync());
        await Pump(60);
    }

    private sealed class StatusAuthority(ISyncAuthority inner, Func<HttpStatusCode?> failure) : ISyncAuthority
    {
        public int Calls;
        public SyncPushResult Push(SyncPushRequest request) { Interlocked.Increment(ref Calls); Fail(); return inner.Push(request); }
        public SyncPullPage Pull(string? cursor, int limit) { Interlocked.Increment(ref Calls); Fail(); return inner.Pull(cursor, limit); }
        private void Fail() { if (failure() is { } code) throw new HttpRequestException("resposta " + (int)code, null, code); }
    }

    [Fact]
    public async Task NoteSyncUi_IsOffByDefault_NoWorkerNoLineNoFilesAndTheDialogSaysSo() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        using var rig = await OpenSyncRigAsync();
        Assert.Null(rig.View.NoteSync);
        Assert.Null(rig.View.SyncCoordinator);
        Assert.Equal(NoteSyncPhase.Off, rig.Status.Phase);
        Assert.Null(rig.View.Explorer.SyncLine);
        await rig.View.CreateNoteAsync(null, "Nova.md", open: false);
        await Pump(200);
        Assert.False(Directory.Exists(Path.Combine(rig.Vault, ".urbe", "sync")));
        Assert.Equal(0, rig.Remote.PushCalls);
        Assert.False(File.Exists(Path.Combine(rig.DeviceFolder, NoteSyncDeviceStore.FileName)));

        var open = rig.View.ShowSyncSettingsAsync();
        await Pump(200);
        var texts = rig.View.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Sincronização desligada", texts);
        Assert.Contains(rig.View.Dialogs.GetLogicalDescendants().OfType<Urbe.Client.Ui.UrbeToggleRow>(), c => !c.IsChecked);
        Snapshot(rig.Window, "native-sync-settings-off-phone.png");
        ClickButtonWithText(rig.View.Dialogs, "Fechar");
        await open;
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_ALeavingView_StopsItsWorker_AndASecondViewOnTheSameVaultSyncsWithoutSticking() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        // regression (lab #1107, D1): two views over one journal both failed to write it and stayed in Error forever
        using var rig = await OpenSyncRigAsync();
        Assert.Null(Enable(rig));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        Assert.NotNull(rig.View.SyncCoordinator);

        var view2 = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(rig.Vault), Path.Combine(rig.Dir, "app", "sel.json")))
        {
            SyncDeviceStorage = new FolderAssistantStorage(rig.DeviceFolder),
            SyncAuthorityFactory = _ => rig.Remote,
            SyncOptions = new NoteSyncOptions { Debounce = TimeSpan.FromMilliseconds(40), MaxWait = TimeSpan.FromSeconds(2), RetryDelays = [TimeSpan.FromMilliseconds(80)], DeferredRetry = TimeSpan.FromMilliseconds(80) }
        };
        var window2 = new Window { Width = 412, Height = 860, Content = view2 };
        try
        {
            window2.Show();
            await view2.OpenVaultAsync();          // the first view is still on screen and running when the second one opens
            await Settle(window2, view2);
            rig.Window.Content = null;              // the first view leaves the tree: its worker must stop
            await Pump(200);
            Assert.Null(rig.View.SyncCoordinator);
            Assert.Null(rig.View.NoteSync);
            rig.Window.Content = null;              // again: nothing breaks
            // the overlap may have left a conflict copy to review (two engines wrote one journal); what it must never be is a stuck Error
            Assert.True(await SyncWait(() => view2.SyncStatus.Phase is NoteSyncPhase.UpToDate or NoteSyncPhase.Conflict, 15000), "estado: " + view2.SyncStatus);

            view2.OpenNoteByPath("Alfa.md");
            Dispatcher.UIThread.RunJobs();
            view2.Editor.SetMode(EditorMode.Fonte);
            view2.Editor.Editor.Text = "# Alfa\n\nEditada na segunda tela.\n";
            Assert.True(await view2.Editor.SaveAsync());
            Assert.True(await SyncWait(() => view2.SyncStatus.Phase is NoteSyncPhase.UpToDate or NoteSyncPhase.Conflict && view2.NoteSync!.Engine.Operations.All(o => o.Status != SyncOperationStatus.Pending), 15000), "estado: " + view2.SyncStatus);
            Assert.NotEqual(NoteSyncPhase.Error, view2.SyncStatus.Phase);
            Assert.Contains("segunda tela", rig.Disk("Alfa.md"));
        }
        finally { try { window2.Close(); } catch { } }
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_Enable_StoresTheTokenOnlyOnTheDevice_AndSyncsEverythingOnce() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        using var rig = await OpenSyncRigAsync();
        Assert.Contains("https://", Assert.IsType<string>(rig.View.ApplySyncSettings(true, "http://sync.exemplo.com", "x", SyncToken)));
        Assert.Contains("endereço", rig.View.ApplySyncSettings(true, "", "x", SyncToken)!);
        Assert.Contains("token", rig.View.ApplySyncSettings(true, "https://sync.exemplo.com", "x", "")!);
        Assert.Null(rig.View.NoteSync); // nothing was turned on by the refusals

        Assert.Null(Enable(rig));
        Assert.NotNull(rig.View.NoteSync);
        Assert.NotNull(rig.View.SyncCoordinator);
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        Assert.Equal("Tudo sincronizado", rig.Status.Label[..17]);
        Assert.StartsWith("Tudo sincronizado", rig.View.Explorer.SyncLine);
        Assert.Equal(2, rig.Remote.LiveNotes);
        Assert.Contains("Alfa.md", rig.Remote.LivePaths);

        // the token is on the device, never in the vault: not in any file of the vault folder, not in its sync settings
        var device = File.ReadAllText(Path.Combine(rig.DeviceFolder, NoteSyncDeviceStore.FileName));
        Assert.Contains(SyncToken, device);
        foreach (var file in Directory.GetFiles(rig.Vault, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain(SyncToken, File.ReadAllText(file));
        Assert.Equal("{\n \"version\": 1,\n \"enabled\": true\n}\n", rig.Disk(".urbe/sync/settings.json"));
        Assert.DoesNotContain(SyncToken, rig.View.SyncStatus.ToString());
        Assert.DoesNotContain(SyncToken, new NoteSyncDeviceStore(new FolderAssistantStorage(rig.DeviceFolder)).Load(ReaderSessionCatalog.VaultKey(Path.GetFullPath(rig.Vault)))!.ToString());
        // the phases went through syncing to up to date
        Assert.Contains(NoteSyncPhase.Syncing, rig.Phases);
        Assert.Equal(NoteSyncPhase.UpToDate, rig.Phases[^1]);

        // turning it off stops the worker and the line goes away; the journal stays for next time
        Assert.Null(rig.View.ApplySyncSettings(false, "", "", ""));
        Assert.Null(rig.View.NoteSync);
        Assert.Null(rig.View.SyncCoordinator);
        Assert.Null(rig.View.Explorer.SyncLine);
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_AnEditIsSentByItself_StatusGoesPendingThenSyncingThenUpToDate() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        using var rig = await OpenSyncRigAsync();
        Assert.Null(Enable(rig));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        rig.Phases.Clear();
        var id = rig.View.Library!.Store.Get("Alfa.md")!.Id;
        await EditAsync(rig, "Alfa.md", "# Alfa\n\nEditada no aparelho.\n");
        Assert.True(await SyncWait(() => rig.Remote.Content(id) == "# Alfa\n\nEditada no aparelho.\n"));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        var seen = rig.Phases.ToList();
        Assert.Contains(NoteSyncPhase.Pending, seen);
        Assert.True(seen.IndexOf(NoteSyncPhase.Pending) < seen.IndexOf(NoteSyncPhase.Syncing));
        Assert.True(seen.IndexOf(NoteSyncPhase.Syncing) < seen.LastIndexOf(NoteSyncPhase.UpToDate));
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_NeverClaimsEverythingIsSynced_BeforeTheFirstCycleHasCompleted() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        // regression (lab #1107/#1108): the coordinator published "Tudo sincronizado" (no time, nothing sent) before any cycle had run
        using var rig = await OpenSyncRigAsync(seed: v => { foreach (var f in Directory.GetFiles(v, "*.md")) File.Delete(f); });   // nothing to record, so nothing makes the first status Pending but the cycle
        var seen = new List<NoteSyncStatus>();
        rig.View.SyncStatusChanged += seen.Add;
        Assert.Null(Enable(rig));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        Assert.NotNull(rig.Status.LastSyncedAt);
        Assert.All(seen.Where(s => s.Phase == NoteSyncPhase.UpToDate), s => Assert.NotNull(s.LastSyncedAt));
        var firstUpToDate = seen.FindIndex(s => s.Phase == NoteSyncPhase.UpToDate);
        Assert.True(seen.FindIndex(s => s.Phase == NoteSyncPhase.Syncing) is >= 0 and var syncing && syncing < firstUpToDate, string.Join(",", seen.Select(s => s.Phase)));
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_Offline_StaysPendingWithoutNoticesAndGoesOutByItselfWhenTheServerReturns() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        using var rig = await OpenSyncRigAsync();
        Assert.Null(Enable(rig));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        rig.Remote.Offline = true;
        var pushesBefore = rig.Remote.PushCalls;
        var noticesBefore = rig.View.Notices.Count;
        await EditAsync(rig, "Beta.md", "# Beta\n\nEscrita sem rede.\n");
        await EditAsync(rig, "Alfa.md", "# Alfa\n\nTambem sem rede.\n");
        Assert.True(await SyncWait(() => rig.Status is { Phase: NoteSyncPhase.Pending, Offline: true, Pending: 2, Label: "2 alterações para enviar · sem conexão" }), rig.Status.ToString());
        Assert.True(await SyncWait(() => rig.View.Explorer.SyncLine == "2 alterações para enviar · sem conexão"), rig.View.Explorer.SyncLine);
        // several automatic retries later: still pending, still no notice, no error
        // (a retry in flight reads "Syncing" for an instant, so the state is awaited, not sampled at an arbitrary tick)
        await Pump(500);
        // the retries ask the server about the cursor first and, with no answer, send nothing (fail closed): the queue waits, no push is attempted
        Assert.True(rig.Remote.PullCalls > 3, "pulls=" + rig.Remote.PullCalls);
        Assert.Equal(pushesBefore, rig.Remote.PushCalls);
        Assert.True(await SyncWait(() => rig.Status is { Phase: NoteSyncPhase.Pending, Offline: true, Pending: 2 }));
        Assert.DoesNotContain(NoteSyncPhase.Error, rig.Phases);
        Assert.Equal(noticesBefore, rig.View.Notices.Count);
        Assert.Equal(2, rig.Remote.LiveNotes);   // nothing arrived yet
        await ShowExplorerAsync(rig, "Alfa.md", "Beta.md");
        Assert.True(await SyncWait(() => rig.View.Explorer.SyncLine == "2 alterações para enviar · sem conexão"), rig.View.Explorer.SyncLine);
        Snapshot(rig.Window, "native-sync-line-offline-phone.png");

        rig.Remote.Offline = false;                // the retry sends it, with nobody asking
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        Assert.Equal("# Beta\n\nEscrita sem rede.\n", rig.Remote.Content(rig.View.Library!.Store.Get("Beta.md")!.Id));
        Assert.DoesNotContain(NoteSyncPhase.Error, rig.Phases);
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_ResumeAndSyncNow_BringWhatWaitedAndWhatOthersDid() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        // long waits: only a resume or "Sincronizar agora" can start these syncs
        using var rig = await OpenSyncRigAsync(options: new NoteSyncOptions { Debounce = TimeSpan.FromMinutes(5), RetryDelays = [TimeSpan.FromMinutes(5)] });
        Assert.Null(Enable(rig));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        var pushes = rig.Remote.PushCalls;
        await EditAsync(rig, "Alfa.md", "# Alfa\n\nPara o resume.\n");
        Assert.True(await SyncWait(() => rig.Status.Phase == NoteSyncPhase.Pending && rig.Status.Pending == 1));
        await Pump(200);
        Assert.Equal(pushes, rig.Remote.PushCalls);          // the debounce has not run
        await rig.View.ReturnFromBackgroundAsync();            // the app comes back
        Assert.True(await SyncWait(() => rig.Remote.PushCalls > pushes));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));

        // another device wrote a new note; "Sincronizar agora" brings it
        var vault = new InMemorySyncVault();
        var remoteWriter = new SyncEngine(new MemoryAssistantStorage(), vault, rig.Remote);
        vault.Save("doc_remota", "Da outra mesa.md", "# Da outra mesa\n\nvinda do servidor\n");
        remoteWriter.RecordEdit("doc_remota", "Da outra mesa.md", "# Da outra mesa\n\nvinda do servidor\n");
        Assert.Equal(1, remoteWriter.PushPending().Accepted);
        var status = await rig.View.SyncCoordinator!.SyncNowAsync();
        Assert.Equal(NoteSyncPhase.UpToDate, status.Phase);
        Assert.Equal("# Da outra mesa\n\nvinda do servidor\n", rig.Disk("Da outra mesa.md"));
        Assert.True(await SyncWait(() => rig.View.Documents!.Get("Da outra mesa.md") is not null));
        Assert.Equal("doc_remota", rig.View.Documents!.Get("Da outra mesa.md")!.Id);
        rig.View.ShowNotes();
        await Pump(100);
        Assert.Contains("Da outra mesa.md", rig.View.Explorer.VisibleNotePaths);   // the Explorer shows what sync brought
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_AConflictIsSurfacedWithTheLocalTextKept_AndAcknowledgingClearsTheLine() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        using var rig = await OpenSyncRigAsync();
        Assert.Null(Enable(rig));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        var id = rig.View.Library!.Store.Get("Alfa.md")!.Id;

        // another device edits Alfa and the server has it first
        var vault = new InMemorySyncVault();
        var other = new SyncEngine(new MemoryAssistantStorage(), vault, rig.Remote);
        other.Pull();
        vault.Save(id, "Alfa.md", "# Alfa\n\nversao do servidor\n");
        other.RecordEdit(id, "Alfa.md", "# Alfa\n\nversao do servidor\n");
        Assert.Equal(1, other.PushPending().Accepted);

        // meanwhile, on this device, with the server out of reach, Alfa is edited too
        rig.Remote.Offline = true;
        await EditAsync(rig, "Alfa.md", "# Alfa\n\nversao daqui\n");
        await rig.View.Editor.CloseTabAsync("Alfa.md");   // closed, so the server's version may replace the file
        await Pump(60);
        Assert.True(await SyncWait(() => rig.Status is { Phase: NoteSyncPhase.Pending, Offline: true }));
        rig.Remote.Offline = false;
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.Conflict));
        Assert.Equal(1, rig.Status.Conflicts);
        Assert.Equal("1 conflito para revisar", rig.View.Explorer.SyncLine);
        // the local text was never dropped: it is a visible note beside the server's version
        var copy = rig.View.Documents!.List().Single(d => d.Path.Contains("(conflito", StringComparison.Ordinal));
        Assert.Contains("versao daqui", copy.Content);
        Assert.Contains("versao daqui", File.ReadAllText(Path.Combine(rig.Vault, copy.Path)));
        Assert.Equal("# Alfa\n\nversao do servidor\n", rig.Disk("Alfa.md"));
        await ShowExplorerAsync(rig);
        Snapshot(rig.Window, "native-sync-line-conflict-phone.png");

        // the dialog explains it and "Já vi os conflitos" clears the line (the copy stays as a note)
        var open = rig.View.ShowSyncSettingsAsync();
        await Pump(200);
        var texts = rig.View.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        Assert.Contains("1 conflito para revisar", texts);
        Assert.Contains(texts, t => t.Contains("(conflito", StringComparison.Ordinal));
        Snapshot(rig.Window, "native-sync-settings-conflict-phone.png");
        AssertSyncActionsInView(rig);
        ClickButtonWithText(rig.View.Dialogs, "Já vi os conflitos");
        Assert.True(await SyncWait(() => rig.Status.Conflicts == 0 && rig.Status.Phase != NoteSyncPhase.Conflict), "status: " + rig.Status);
        ClickButtonWithText(rig.View.Dialogs, "Fechar");
        await open;
        Assert.NotNull(rig.View.Documents.List().SingleOrDefault(d => d.Path.Contains("(conflito", StringComparison.Ordinal)));
        // reopening does not announce it again
        await rig.View.OpenVaultAsync();
        await Settle(rig.Window, rig.View);
        Assert.True(await SyncWait(() => rig.Status.Phase == NoteSyncPhase.UpToDate), "status after reopening: " + rig.Status);
        return true;
    }, CancellationToken.None));

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "não aceitou o token")]
    [InlineData(HttpStatusCode.Forbidden, "permissão para gravar")]
    [InlineData(HttpStatusCode.NotFound, "não achou o espaço")]
    public async Task NoteSyncUi_AWrongTokenOrSpaceIsAReadableErrorNotRetriedInALoop(HttpStatusCode code, string words) => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        StatusAuthority? bad = null;
        using var rig = await OpenSyncRigAsync(inner => bad = new StatusAuthority(inner, () => code));
        Assert.Null(Enable(rig));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.Error));
        Assert.Contains(words, rig.Status.Detail);
        Assert.DoesNotContain(SyncToken, rig.Status.Detail);
        Assert.Equal("Erro na sincronização", rig.View.Explorer.SyncLine);
        var calls = bad!.Calls;
        await Pump(400);
        Assert.Equal(calls, bad.Calls);   // no automatic retry until the person acts
        await ShowExplorerAsync(rig);
        Snapshot(rig.Window, "native-sync-line-error-phone.png");
        var open = rig.View.ShowSyncSettingsAsync();
        await Pump(200);
        Assert.Contains(rig.View.Dialogs.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains(words, StringComparison.Ordinal) == true);
        if (code == HttpStatusCode.Unauthorized) Snapshot(rig.Window, "native-sync-settings-error-phone.png");
        ClickButtonWithText(rig.View.Dialogs, "Fechar");
        await open;
        return true;
    }, CancellationToken.None));

    /// <summary>The real authority until told to refuse the cursor; then it answers pulls with an empty page (the restored server that caught up).</summary>
    private sealed class CursorAuthority(ISyncAuthority inner) : ISyncAuthority
    {
        public volatile bool Reject, Empty;
        public int Pushes, Pulls;
        public SyncPushResult Push(SyncPushRequest request) { Interlocked.Increment(ref Pushes); return inner.Push(request); }
        public SyncPullPage Pull(string? cursor, int limit)
        {
            Interlocked.Increment(ref Pulls);
            if (Reject) throw new SyncCursorRejectedException("cursor além da cabeça do espaço (emitido por outra história ou por um backup mais novo); recomece sem cursor");
            return Empty ? new SyncPullPage([], cursor, false) : inner.Pull(cursor, limit);
        }
    }

    /// <summary>#41: after the server rejects the cursor the status says "precisa de revisão", keeps the notes and the queue, and an empty answer afterwards (or reopening the vault) never turns it into "Tudo sincronizado".</summary>
    [Fact]
    public async Task NoteSyncUi_ARejectedCursor_StaysInReview_EvenAfterAnEmptyAnswerAndAReopening_KeepingTheNotesAndTheQueue() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        CursorAuthority? net = null;
        using var rig = await OpenSyncRigAsync(inner => net ??= new CursorAuthority(inner));
        Assert.Null(Enable(rig));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        var cursor = rig.View.NoteSync!.Engine.Cursor;
        Assert.NotNull(cursor);

        net!.Reject = true;
        await EditAsync(rig, "Alfa.md", "# Alfa\n\nEscrita enquanto o servidor recusava o cursor.\n");
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.NeedsReview));
        Assert.Equal("Sincronização precisa de revisão", rig.Status.Label);
        Assert.Contains("nada foi apagado", rig.Status.Detail);
        Assert.DoesNotContain("problema agora", rig.Status.Detail);          // not the generic "server problem (400)"
        Assert.Equal("Sincronização precisa de revisão", rig.View.Explorer.SyncLine);
        Assert.Equal(cursor, rig.View.NoteSync!.Engine.Cursor);               // the cursor was not reset
        Assert.Contains("recusava o cursor", rig.Disk("Alfa.md"));            // the vault is intact
        Assert.NotEqual("Edição", rig.Remote.Content("x"));                   // (the server never saw it: checked below by the push counter)

        // the server "recovers" with empty answers: the review must not turn into success, and nothing is asked or sent
        net.Reject = false; net.Empty = true;
        int pushes = net.Pushes, pulls = net.Pulls;
        rig.Phases.Clear();
        await rig.View.SyncCoordinator!.SyncNowAsync();
        await Pump(300);
        Assert.Equal(NoteSyncPhase.NeedsReview, rig.Status.Phase);
        Assert.DoesNotContain(NoteSyncPhase.UpToDate, rig.Phases);
        Assert.Equal(pushes, net.Pushes);
        Assert.Equal(pulls, net.Pulls);
        Assert.Contains(rig.View.NoteSync!.Engine.Operations, o => o.Status == SyncOperationStatus.Pending);   // the queue is intact

        // the dialog says it and does not offer "Sincronizar agora"
        var open = rig.View.ShowSyncSettingsAsync();
        await Pump(200);
        var texts = rig.View.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Sincronização precisa de revisão", texts);
        Assert.Contains(texts, t => t?.Contains("nada foi apagado", StringComparison.Ordinal) == true);
        var syncNow = rig.View.Dialogs.GetLogicalDescendants().OfType<Button>().First(b => b.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "Sincronizar agora"));
        Assert.False(syncNow.IsEnabled);
        Snapshot(rig.Window, "native-sync-needs-review-phone.png");
        ClickButtonWithText(rig.View.Dialogs, "Fechar");
        await open;

        // reopening the vault (a new worker over the same journal): still in review, never "Tudo sincronizado"
        Assert.Null(Enable(rig));
        await Pump(400);
        Assert.Equal(NoteSyncPhase.NeedsReview, rig.Status.Phase);
        Assert.Equal(pushes, net.Pushes);

        // another space is another history: the review of the old one does not hold it
        Assert.Null(rig.View.ApplySyncSettings(true, "http://127.0.0.1:5077", "outro-espaco", SyncToken));
        Assert.True(await SyncWait(() => rig.Status.Phase != NoteSyncPhase.NeedsReview));
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_ANoteOpenInTheEditorIsNotReplacedByTheServer_UntilItIsClosed() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        using var rig = await OpenSyncRigAsync();
        Assert.Null(Enable(rig));
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        var id = rig.View.Library!.Store.Get("Alfa.md")!.Id;
        rig.View.OpenNoteByPath("Alfa.md");
        Dispatcher.UIThread.RunJobs();

        var vault = new InMemorySyncVault();
        var other = new SyncEngine(new MemoryAssistantStorage(), vault, rig.Remote);
        other.Pull();
        vault.Save(id, "Alfa.md", "# Alfa\n\ndo outro aparelho\n");
        other.RecordEdit(id, "Alfa.md", "# Alfa\n\ndo outro aparelho\n");
        other.PushPending();

        var status = await rig.View.SyncCoordinator!.SyncNowAsync();
        Assert.Equal(NoteSyncPhase.Pending, status.Phase);
        Assert.Contains("aberta no editor", status.Detail);
        Assert.Equal("# Alfa\n\nPrimeira nota.\n", rig.Disk("Alfa.md"));   // untouched
        await rig.View.Editor.CloseTabAsync("Alfa.md");
        await Pump(60);
        Assert.True(await SyncWait(() => rig.Disk("Alfa.md") == "# Alfa\n\ndo outro aparelho\n"));   // the retry brings it
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_TheDialogEnablesSyncFromTheFields_AndShowsTheLiveState() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        using var rig = await OpenSyncRigAsync();
        var open = rig.View.ShowSyncSettingsAsync();
        await Pump(200);
        var dialogs = rig.View.Dialogs;
        TextBox Box(string name) => dialogs.GetLogicalDescendants().OfType<TextBox>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
        // saving with nothing typed says what is missing and turns nothing on
        ClickButtonWithText(dialogs, "Salvar");
        Assert.Null(rig.View.NoteSync);
        dialogs.GetLogicalDescendants().OfType<Urbe.Client.Ui.UrbeToggleRow>().Single().IsChecked = true;
        ClickButtonWithText(dialogs, "Salvar");
        Assert.Contains(dialogs.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Escreva o endereço do servidor.");
        Assert.Null(rig.View.NoteSync);
        Box("Endereço do servidor").Text = "http://127.0.0.1:5077";
        Box("Espaço deste vault no servidor").Text = "vault-de-teste";
        var tokenBox = Box("Token de acesso");
        tokenBox.Text = SyncToken;
        Assert.Equal('•', tokenBox.PasswordChar);
        await Pump(60);
        Snapshot(rig.Window, "native-sync-settings-filled-phone.png");
        ClickButtonWithText(dialogs, "Salvar");
        Assert.NotNull(rig.View.NoteSync);
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        await Pump(120);
        var texts = dialogs.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        Assert.Contains(texts, t => t.StartsWith("Tudo sincronizado", StringComparison.Ordinal));
        Assert.Contains("Salvo. A sincronização está ligada.", texts);
        Assert.Equal("", tokenBox.Text);   // the token is not shown again
        Snapshot(rig.Window, "native-sync-settings-on-phone.png");
        AssertSyncActionsInView(rig);
        rig.Window.Width = 1180; rig.Window.Height = 980;
        await Pump(120);
        Snapshot(rig.Window, "native-sync-settings-on-desktop.png");
        rig.Window.Width = 412; rig.Window.Height = 860;
        await Pump(120);
        ClickButtonWithText(dialogs, "Sincronizar agora");
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        ClickButtonWithText(dialogs, "Fechar");
        await open;
        await ShowExplorerAsync(rig, "Alfa.md", "Beta.md");
        Assert.StartsWith("Tudo sincronizado", rig.View.Explorer.SyncLine, StringComparison.Ordinal);
        Snapshot(rig.Window, "native-sync-line-uptodate-phone.png");
        // the entry is in Configurações with the state
        var menu = rig.View.ShowSettingsAsync();
        await Pump(200);
        Assert.Contains(rig.View.Dialogs.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Sincronização");
        rig.View.Dialogs.Cancel();
        await menu;
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task NoteSyncUi_TheWorkerCarriesFoldersAndAttachments_AndSaysWhenOneIsTooBig() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        using var rig = await OpenSyncRigAsync();
        rig.Remote.MaxBody = 4096;
        Assert.Null(Enable(rig));
        Directory.CreateDirectory(Path.Combine(rig.Vault, "Vazia"));
        var photo = new byte[9000]; new Random(3).NextBytes(photo);
        Directory.CreateDirectory(Path.Combine(rig.Vault, "Fotos"));
        File.WriteAllBytes(Path.Combine(rig.Vault, "Fotos", "praia.png"), photo);
        var huge = new byte[(int)AttachmentManifest.MaxAttachmentBytes(4096) + 1]; new Random(4).NextBytes(huge);
        File.WriteAllBytes(Path.Combine(rig.Vault, "enorme.png"), huge);
        var status = await rig.View.SyncCoordinator!.SyncNowAsync();
        Assert.True(await SyncWait(() => rig.Remote.RecordsOf(AssetSyncEngine.AttachmentType) == 1));
        Assert.Contains("Vazia", rig.Remote.LiveKeys(AssetSyncEngine.FolderType));
        Assert.Contains("Fotos", rig.Remote.LiveKeys(AssetSyncEngine.FolderType));
        Assert.Equal(["Fotos/praia.png"], rig.Remote.LiveKeys(AssetSyncEngine.AttachmentType));
        status = await rig.View.SyncCoordinator!.SyncNowAsync();
        Assert.Equal(NoteSyncPhase.Conflict, status.Phase);
        Assert.Contains("enorme.png", status.Detail);
        Assert.Contains("no máximo", status.Detail);
        var open = rig.View.ShowSyncSettingsAsync();
        await Pump(200);
        Snapshot(rig.Window, "native-sync-settings-attachment-too-big-phone.png");
        ClickButtonWithText(rig.View.Dialogs, "Já vi os conflitos");
        await Pump(60);
        ClickButtonWithText(rig.View.Dialogs, "Fechar");
        await open;
        Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate));
        return true;
    }, CancellationToken.None));
}
