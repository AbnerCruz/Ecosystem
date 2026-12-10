using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Ecosystem.Sync.Server;
using Ecosystem.Sync.Tests;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

[assembly: AvaloniaTestApplication(typeof(AndroidJourneyLab.HeadlessApp))]

namespace AndroidJourneyLab;

public sealed class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp()
    {
        UrbeTokens.Motion.Reduced = true; // final states, as the product's own headless suite
        return AppBuilder.Configure<UrbeApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}

/// <summary>
/// Prova A, headless stand-in. A "device" is a real <see cref="MainView"/> over a real folder vault with its own private app-data
/// folder (where the connection and token live), talking HTTP to the real eco-sync server (Kestrel + SQLite) on loopback.
/// "Offline" = the server is stopped (connection refused), "reconnect" = the same server restarted on the same port and database.
/// Phone = 412x860 viewport; desktop = 1280x800. This is NOT the Android head: see README (LIMITATIONS).
/// </summary>
public sealed class JourneyTests : IDisposable
{
    internal static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp), AvaloniaTestIsolationLevel.PerAssembly);

    private static readonly string Shots = Environment.GetEnvironmentVariable("LAB_SHOTS") ?? Path.Combine(AppContext.BaseDirectory, "screens");
    private readonly string _root = Directory.CreateTempSubdirectory("prova-a-").FullName;
    private readonly List<Device> _devices = [];
    private readonly List<string> _log = [];
    public void Dispose() { foreach (var d in _devices) { try { d.View.SyncCoordinator?.StopAsync().Wait(TimeSpan.FromSeconds(5)); } catch { } d.Close(); } try { Directory.Delete(_root, true); } catch (IOException) { } }

    private void Log(string s) { _log.Add(s); Console.WriteLine("[prova-a] " + s); }

    private static readonly NoteSyncOptions Fast = new()
    {
        Debounce = TimeSpan.FromMilliseconds(60), MaxWait = TimeSpan.FromSeconds(2),
        RetryDelays = [TimeSpan.FromMilliseconds(300)], DeferredRetry = TimeSpan.FromMilliseconds(300)
    };

    private sealed class Device
    {
        public required string Name, Vault, AppData;
        public required double W, H;
        public MainView View = null!;
        public Window Window = null!;
        public List<string> Phases { get; } = [];
        public void Close() { try { Window.Close(); } catch { } }
        public string Disk(string rel) => File.ReadAllText(Path.Combine(Vault, rel));
        public bool Has(string rel) => File.Exists(Path.Combine(Vault, rel));
        public IEnumerable<string> Notes() => Directory.GetFiles(Vault, "*.md", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Vault, f).Replace('\\', '/')).Order();
        public NoteSyncStatus Status => View.SyncStatus;
    }

    /// <summary>Opens (or re-opens: a new process on the same folders) a device. The connection is saved in <c>AppData</c>, never in the vault.</summary>
    private async Task<Device> OpenAsync(string name, double w, double h, Device? previous = null)
    {
        var d = previous ?? new Device { Name = name, W = w, H = h, Vault = Path.Combine(_root, name, "vault"), AppData = Path.Combine(_root, name, "appdata") };
        Directory.CreateDirectory(d.Vault);
        d.View = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(d.Vault), Path.Combine(d.AppData, "sel.json")))
        {
            SyncDeviceStorage = new FolderAssistantStorage(Path.Combine(d.AppData, "assistant")),
            SyncOptions = Fast
        };
        d.Window = new Window { Width = w, Height = h, Content = d.View };
        d.Window.Show();
        d.View.SyncStatusChanged += s => { var t = s.Phase + (s.Offline ? "+offline" : ""); if (d.Phases.Count == 0 || d.Phases[^1] != t) d.Phases.Add(t); };
        await d.View.OpenVaultAsync();
        await Settle(d);
        if (previous is null) _devices.Add(d);
        return d;
    }

    private static async Task Settle(Device d)
    {
        for (int i = 0; i < 3; i++) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); d.Window.CaptureRenderedFrame(); await Task.Delay(10); }
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<bool> Until(Func<bool> cond, int ms = 15000)
    {
        for (int waited = 0; waited < ms; waited += 20) { Dispatcher.UIThread.RunJobs(); if (cond()) return true; await Task.Delay(20); }
        Dispatcher.UIThread.RunJobs();
        return cond();
    }

    private async Task Shot(Device d, string name, bool explorer = true)
    {
        if (explorer) { d.View.ShowNotes(); }
        await Settle(d); await Task.Delay(150); await Settle(d);
        Directory.CreateDirectory(Shots);
        var frame = d.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame");
        frame.Save(Path.Combine(Shots, name), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Log($"screenshot {name} [{d.Name}] sync-line=\"{d.View.Explorer.SyncLine}\" status={d.Status.Phase}{(d.Status.Offline ? "+offline" : "")} pending={d.Status.Pending}");
    }

    private static async Task Write(Device d, string path, string text)
    {
        d.View.OpenNoteByPath(path);
        Dispatcher.UIThread.RunJobs();
        d.View.Editor.SetMode(EditorMode.Fonte);
        d.View.Editor.Editor.Text = text;
        Assert.True(await d.View.Editor.SaveAsync());
        await d.View.Editor.CloseTabAsync(path);
        await Task.Delay(60); Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Creates through the product's own path (the "typed name" is a name, not a path: the folder is its own argument).</summary>
    private static async Task NewNote(Device d, string? folder, string name, string text)
    {
        var note = await d.View.CreateNoteAsync(folder, name, open: false);
        Assert.NotNull(note);
        await Write(d, (folder is null ? "" : folder + "/") + name, text);
    }

    private static string Enable(Device d, TestHost host, string space, string token) =>
        d.View.ApplySyncSettings(true, host.BaseAddress.ToString().TrimEnd('/'), space, token) ?? "ok";

    /// <summary>.urbe/notas.json (NoteLibrary.Serialize): {"notas":{"&lt;path&gt;":{"id":...}}}, the one authority of ids.</summary>
    private static Dictionary<string, string> NoteIds(Device d) =>
        JsonDocument.Parse(d.Disk(".urbe/notas.json")).RootElement.GetProperty("notas").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetProperty("id").GetString()!);

    [Fact]
    public async Task Journey_Account_OfflineCreateAndEdit_Reconnect_SameNotesOnDesktop() => Assert.True(await Session.Dispatch<bool>((Func<Task<bool>>)(async () =>
    {
        const string space = "numa-prova-a", token = "dev-token-android-prova-a";
        await using var host = await TestHost.StartAsync();
        // 1. "Create account": the only identity the dev server has is a static token (ADR-0053 leaves real accounts open).
        host.Tokens.Add(token, "conta-dev-prova-a", (space, SpaceAccess.ReadWrite));
        Log("1. conta de desenvolvimento: token estático registrado no servidor eco-sync (sem cadastro real; ADR-0053)");

        // 2. Phone opens its vault (one existing note), sync still OFF, then turns it on in Configurações > Sincronização.
        var phone = await OpenAsync("phone", 412, 860);
        File.WriteAllText(Path.Combine(phone.Vault, "Bem-vindo.md"), "# Bem-vindo\n\nNota que já existia no celular.\n");
        await phone.View.OpenVaultAsync(); await Settle(phone);
        await Shot(phone, "01-phone-sync-off.png");
        var open = phone.View.ShowSyncSettingsAsync(); await Until(() => false, 250);
        await Shot(phone, "02-phone-sync-settings-dialog.png", explorer: false);
        foreach (var b in phone.View.Dialogs.GetLogicalDescendants().OfType<Button>().Where(b => b.Content as string == "Fechar").ToList()) b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.WhenAny(open, Task.Delay(500));
        Assert.Equal("ok", Enable(phone, host, space, token));
        Assert.True(await Until(() => phone.Status.Phase == NoteSyncPhase.UpToDate), "first sync: " + phone.Status);
        await Shot(phone, "03-phone-synced-online.png");
        Log("2. phone: sync ligado, primeira sincronização OK: " + phone.Status.Label);

        // 3. OFFLINE: the server goes away. Phone creates 2 notes (one in a folder) and edits the existing one.
        await host.StopAsync();
        Log("3. servidor PARADO (offline)");
        await NewNote(phone, null, "Ideia offline.md", "# Ideia offline\n\nEscrita no ônibus, sem sinal.\n");
        await NewNote(phone, "Viagem", "Roteiro.md", "# Roteiro\n\n- dia 1: chegada\n- dia 2: museu ação ç é ü 🙂\n");
        await Write(phone, "Bem-vindo.md", "# Bem-vindo\n\nNota que já existia no celular.\n\nEditada offline.\n");
        Assert.True(await Until(() => phone.Status is { Phase: NoteSyncPhase.Pending, Offline: true }, 20000), "offline status: " + phone.Status);
        await Shot(phone, "04-phone-offline-pending.png");
        Log("3. phone offline: " + phone.Status.Label);
        Log("3. notas no disco do phone: " + string.Join(", ", phone.Notes()));
        Assert.True(phone.Status.Pending >= 3, "pendentes: " + phone.Status.Pending);
        Assert.Contains("Ideia offline.md", phone.Notes());

        // 3b. Process death while offline: the app is closed and opened again on the same folders; pending changes must survive.
        // The old MainView's worker is stopped first: an in-proc harness cannot kill a process, and two engines on one journal
        // (the old view is never torn down by closing its window: MainView.cs:2016 does not stop the coordinator) fail with
        // "Não foi possível gravar o diário de sincronização" in a retry loop (README, finding D1).
        await phone.View.SyncCoordinator!.StopAsync();
        phone.Close();
        await Task.Delay(300);
        phone = await OpenAsync("phone", 412, 860, previous: phone);
        Assert.True(await Until(() => phone.Status is { Phase: NoteSyncPhase.Pending } && phone.Status.Pending >= 3, 20000), "after restart: " + phone.Status);
        await Shot(phone, "05-phone-reopened-still-pending.png");
        Log("3b. phone reaberto (nova instância de MainView, mesmas pastas), servidor ainda parado: " + phone.Status.Label);

        // 3c. a SECOND edit of an already-pending note while offline (coalescing, last write wins)
        await Write(phone, "Ideia offline.md", "# Ideia offline\n\nEscrita no ônibus, sem sinal.\n\nSegunda edição, ainda offline.\n");

        // 4. RECONNECT: same server, same port, same database.
        await host.RestartAsync();
        Log("4. servidor RELIGADO (mesma porta e banco)");
        await phone.View.ReturnFromBackgroundAsync();
        Assert.True(await Until(() => phone.Status is { Phase: NoteSyncPhase.UpToDate }, 30000), "after reconnect: " + phone.Status + " phases=" + string.Join(">", phone.Phases));
        await Shot(phone, "06-phone-reconnected-synced.png");
        Log("4. phone: " + phone.Status.Label + "; fases: " + string.Join(" > ", phone.Phases));

        // 5. Desktop vault (empty) joins with the same account/space and receives everything.
        var desktop = await OpenAsync("desktop", 1280, 800);
        Assert.Equal("ok", Enable(desktop, host, space, token));
        Assert.True(await Until(() => desktop.Notes().Count() == 3 && desktop.Status.Phase == NoteSyncPhase.UpToDate, 30000), "desktop notes: " + string.Join(",", desktop.Notes()) + " " + desktop.Status);
        await Shot(desktop, "07-desktop-received.png");
        Assert.Equal(phone.Notes().ToList(), desktop.Notes().ToList());
        foreach (var n in phone.Notes()) Assert.Equal(phone.Disk(n), desktop.Disk(n));
        Assert.Contains("Segunda edição, ainda offline.", desktop.Disk("Ideia offline.md"));
        Assert.Contains("Editada offline.", desktop.Disk("Bem-vindo.md"));
        var pi = NoteIds(phone); var di = NoteIds(desktop);
        Log("5. ids phone=" + JsonSerializer.Serialize(pi) + " desktop=" + JsonSerializer.Serialize(di));
        Assert.Equal(3, pi.Count(kv => kv.Key.EndsWith(".md")));
        foreach (var (p, id) in pi) { Assert.True(di.ContainsKey(p), "desktop has no id for " + p); Assert.Equal(id, di[p]); }
        Log("5. desktop recebeu " + string.Join(", ", desktop.Notes()) + " (bytes idênticos aos do phone, ids iguais)");

        // 6. Reverse: desktop edits and creates; phone gets it.
        await Write(desktop, "Viagem/Roteiro.md", "# Roteiro\n\n- dia 1: chegada\n- dia 2: museu ação ç é ü 🙂\n- dia 3: volta (desktop)\n");
        Assert.True(await Until(() => desktop.Status.Phase == NoteSyncPhase.UpToDate && !host.Http.Equals(null)));
        await phone.View.ReturnFromBackgroundAsync();
        Assert.True(await Until(() => phone.Has("Viagem/Roteiro.md") && phone.Disk("Viagem/Roteiro.md").Contains("dia 3: volta"), 30000), "reverse: " + phone.Status);
        await Shot(phone, "08-phone-after-desktop-edit.png");
        Log("6. edição do desktop chegou ao phone");

        File.WriteAllText(Path.Combine(_root, "log.txt"), string.Join("\n", _log));
        File.Copy(Path.Combine(_root, "log.txt"), Path.Combine(Shots, "..", "journey.log"), true);
        return true;
    }), CancellationToken.None));

    [Fact]
    public async Task WrongToken_ShowsErrorNotSilentLoss_AndLocalNotesStay() => Assert.True(await Session.Dispatch<bool>((Func<Task<bool>>)(async () =>
    {
        await using var host = await TestHost.StartAsync();
        var phone = await OpenAsync("phone-badtoken", 412, 860);
        File.WriteAllText(Path.Combine(phone.Vault, "Local.md"), "# Local\n\ntexto\n");
        await phone.View.OpenVaultAsync(); await Settle(phone);
        Assert.Equal("ok", Enable(phone, host, "space-a", "token-que-nao-existe"));
        Assert.True(await Until(() => phone.Status.Phase == NoteSyncPhase.Error, 15000), "status: " + phone.Status);
        await Shot(phone, "09-phone-wrong-token-error.png");
        Log("wrong token: " + phone.Status.Label + " | " + phone.Status.Detail);
        Assert.Equal("# Local\n\ntexto\n", phone.Disk("Local.md"));
        return true;
    }), CancellationToken.None));

    /// <summary>
    /// Interface-level check of the Android storage layout (AndroidVaultStorage.OpenSyncStorage, AndroidVaultStorage.cs:73): the sync state
    /// lives in the app's private files, <c>files/sync/&lt;VaultKey(tree)&gt;</c>, one folder per vault, never in the SAF folder. The Android class
    /// itself cannot be compiled here (no workload); this exercises the same IAssistantStorage construction the head uses with the same
    /// consumers (NoteSyncSettings), plus the invariants: created only when written, per-vault isolation, off by default.
    /// </summary>
    [Fact]
    public void AndroidSyncStorageLayout_PerVaultPrivateFolder_OffByDefault_CreatedOnlyOnWrite()
    {
        var files = Path.Combine(_root, "files"); var assistant = Path.Combine(files, "assistant");
        IAssistantStorage Open(string tree) => new FolderAssistantStorage(Path.Combine(Path.GetDirectoryName(assistant) ?? assistant, "sync", ReaderSessionCatalog.VaultKey(tree)));
        var a = Open("content://com.android.externalstorage.documents/tree/primary%3ANumaA");
        var b = Open("content://com.android.externalstorage.documents/tree/primary%3ANumaB");
        Assert.False(NoteSyncSettings.IsEnabled(a));
        Assert.False(Directory.Exists(Path.Combine(files, "sync")), "nothing is created before a write");
        NoteSyncSettings.Set(a, true);
        Assert.True(NoteSyncSettings.IsEnabled(a));
        Assert.False(NoteSyncSettings.IsEnabled(b), "another vault's sync stays off");
        Assert.Single(Directory.GetDirectories(Path.Combine(files, "sync")));
        Assert.True(NoteSyncSettings.IsEnabled(Open("content://com.android.externalstorage.documents/tree/primary%3ANumaA")), "survives a new process (same key)");
        Log("android layout: files/sync/<sha256(tree)> per vault, opt-in persisted, created on first write");
    }
}
