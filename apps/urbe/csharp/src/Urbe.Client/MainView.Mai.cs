using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Mai;
using Urbe.Core.Sync;

namespace Urbe.Client;

/// <summary>Where the link to the executor of durable work stands, as the screen says it.</summary>
public enum MaiLinkState { Off, NotSet, Checking, Online, Unreachable, Refused }

/// <summary>What "Pedir à Mai" needs from the host: the facts, the state, and the actions. Everything here is opt-in; the Numa never needs it (NN-003).</summary>
public interface IMaiHost
{
    /// <summary>A vault folder is open on this device (the connection is kept per vault).</summary>
    bool Available { get; }
    bool Enabled { get; }
    MaiConnection? Connection { get; }
    MaiLinkState State { get; }
    /// <summary>The sentence behind <see cref="State"/> (why it is unreachable or refused), or null.</summary>
    string? Message { get; }
    IReadOnlyList<MaiJob> Jobs { get; }
    bool SyncOn { get; }
    IDisposable Watch(Action changed);
    Task RefreshAsync();
    /// <summary>Sends the request; the sentence to show when it could not be sent, else null.</summary>
    Task<string?> SubmitAsync(MaiCourseRequest request);
    Task<string?> DecideAsync(string approvalId, bool approve);
    Task<string?> CancelAsync(MaiJob job);
    /// <summary>Saves and applies. A token left empty keeps the saved one. The sentence to show when it cannot be applied, else null.</summary>
    string? Apply(bool enabled, string url, string token, string linkId, string agentId, string folder);
    Task<string?> TestAsync();
    void Forget();
    bool HasNote(string path);
    void OpenNote(string path);
    Task SyncNowAsync();
}

/// <summary>
/// "Pedir à Mai": the person asks for work that needs a long, durable run (for example a course), the Mai does it with the app closed, and
/// what comes back arrives as ordinary notes through the sync that already exists. Off by default; with no Mai (or no answer) nothing
/// else in the Numa changes.
/// </summary>
public sealed partial class MainView
{
    private MaiHostImpl? _mai;
    private MaiDeviceStore? _maiDevice;

    /// <summary>The executor this vault talks to when set (tests, tools); otherwise the one the saved connection builds over HTTP.</summary>
    public IMaiClient? MaiClient { get; set; }

    /// <summary>Builds the client for a saved connection; the default speaks the job contract over HTTP (<see cref="HttpMaiClient"/>).</summary>
    public Func<MaiConnection, IMaiClient>? MaiClientFactory { get; set; }

    /// <summary>How often the open "Pedir à Mai" screen asks for the state of the jobs.</summary>
    public TimeSpan MaiPollInterval { get; set; } = TimeSpan.FromSeconds(4);

    private MaiDeviceStore MaiDevice => _maiDevice ??= new MaiDeviceStore(SyncDeviceStorage ??= UrbeApp.AssistantFolder is { } folder ? new FolderAssistantStorage(folder) : new MemoryAssistantStorage());

    public IMaiHost Mai => _mai ??= new MaiHostImpl(this);

    public Task ShowMaiAsync() => Dialogs.MaiAsync(Mai, MaiPollInterval);

    private sealed class MaiHostImpl(MainView view) : IMaiHost
    {
        private readonly object _gate = new();
        private MaiLinkState _state = MaiLinkState.Off;
        private string? _message;
        private IReadOnlyList<MaiJob> _jobs = [];
        private string? _vaultKeyOfJobs;
        private event Action? Changed;

        private string? Key => view.SyncVaultKey;
        public bool Available => view._vault is not null && Key is not null;
        public MaiConnection? Connection { get { try { return Key is { } k ? view.MaiDevice.Load(k) : null; } catch (IOException) { return null; } } }
        public bool Enabled => Connection is { Enabled: true };
        public MaiLinkState State => Current();
        public string? Message => _message;
        public IReadOnlyList<MaiJob> Jobs => _jobs;
        public bool SyncOn => view._noteSync is not null;

        private MaiLinkState Current()
        {
            var c = Connection;
            if (c is null) return MaiLinkState.NotSet;
            if (!c.Enabled) return MaiLinkState.Off;
            return _state is MaiLinkState.Off or MaiLinkState.NotSet ? MaiLinkState.Checking : _state;
        }

        public IDisposable Watch(Action changed)
        {
            Changed += changed;
            return new Stop(() => Changed -= changed);
        }
        private sealed class Stop(Action stop) : IDisposable { public void Dispose() => stop(); }
        private void Raise() => Changed?.Invoke();

        private IMaiClient? Client()
        {
            if (view.MaiClient is { } injected) return injected;
            if (Connection is not { Enabled: true } c) return null;
            if (view.MaiClientFactory is { } factory) return factory(c);
            return new HttpMaiClient(new HttpClient { BaseAddress = c.BaseAddress, Timeout = TimeSpan.FromSeconds(20) }, () => Connection ?? c);
        }

        private bool Usable(out IMaiClient client)
        {
            client = null!;
            if (Connection is not { Enabled: true } && view.MaiClient is null) return false;
            if (Client() is not { } c) return false;
            client = c;
            return true;
        }

        public async Task RefreshAsync()
        {
            if (Key != _vaultKeyOfJobs) { _vaultKeyOfJobs = Key; _jobs = []; }
            if (!Usable(out var client)) { _state = Connection is null ? MaiLinkState.NotSet : MaiLinkState.Off; _message = null; _jobs = []; Raise(); return; }
            try
            {
                var jobs = await client.ListAsync().ConfigureAwait(true);
                _jobs = jobs.OrderByDescending(j => j.CreatedAt, StringComparer.Ordinal).ToList();
                _state = MaiLinkState.Online; _message = null;
            }
            catch (MaiUnreachableException e) { _state = MaiLinkState.Unreachable; _message = e.Message; }
            catch (MaiRefusedException e) { _state = MaiLinkState.Refused; _message = e.Message; }
            Raise();
        }

        private async Task<string?> Guard(Func<IMaiClient, Task> action, string? unconfirmedMessage = null)
        {
            if (!Usable(out var client)) return "A Mai está desligada neste vault.";
            try { await action(client).ConfigureAwait(true); }
            catch (MaiUnreachableException e) { _state = MaiLinkState.Unreachable; _message = e.Message; Raise(); return unconfirmedMessage ?? ("Sem resposta da Mai agora. Nada foi enviado; tente de novo quando ela voltar. (" + e.Message + ")"); }
            catch (MaiRefusedException e) { return e.Message; }
            await RefreshAsync().ConfigureAwait(true);
            return null;
        }

        public Task<string?> SubmitAsync(MaiCourseRequest request)
            => request.Problem() is { } p ? Task.FromResult<string?>(p) : Guard(c => c.SubmitAsync(request));
        public Task<string?> DecideAsync(string approvalId, bool approve)
            => Guard(c => c.ApproveAsync(approvalId, approve), "Não deu para confirmar sua decisão. Atualize a lista para ver se a ação ainda está pendente.");
        public Task<string?> CancelAsync(MaiJob job)
            => Guard(c => c.CancelAsync(job.ExecutionId), "Não deu para confirmar o cancelamento. Confira o estado do pedido antes de tentar novamente.");

        public string? Apply(bool enabled, string url, string token, string linkId, string agentId, string folder)
        {
            if (Key is not { } key) return "Abra a pasta do vault para usar a Mai.";
            try
            {
                var saved = view.MaiDevice.Load(key);
                var effective = string.IsNullOrWhiteSpace(token) ? saved?.Token ?? "" : token.Trim();
                if (enabled || !string.IsNullOrWhiteSpace(url))
                {
                    if (MaiConnection.Problem(url, effective, linkId, agentId, folder) is { } problem) return problem;
                    view.MaiDevice.Save(key, new MaiConnection(url.Trim(), effective, linkId.Trim(), agentId.Trim(), folder.Trim(), enabled));
                }
                else if (saved is not null) view.MaiDevice.Save(key, saved with { Enabled = false });
            }
            catch (IOException e) { return e.Message; }
            _state = MaiLinkState.Checking; _message = null; _jobs = [];
            Raise();
            return null;
        }

        public async Task<string?> TestAsync()
        {
            if (Connection is not { } c) return "Salve a conexão primeiro.";
            try
            {
                var client = view.MaiClient ?? view.MaiClientFactory?.Invoke(c) ?? new HttpMaiClient(new HttpClient { BaseAddress = c.BaseAddress, Timeout = TimeSpan.FromSeconds(20) }, () => Connection ?? c);
                var probe = await client.ProbeAsync().ConfigureAwait(true);
                if (probe.Folder != c.Folder && Key is { } key) view.MaiDevice.Save(key, c with { Folder = probe.Folder });
                return null;
            }
            catch (MaiUnreachableException e) { return e.Message; }
            catch (MaiRefusedException e) { return e.Message; }
        }

        public void Forget()
        {
            if (Key is { } key) { try { view.MaiDevice.Forget(key); } catch (IOException) { } }
            _state = MaiLinkState.NotSet; _jobs = []; _message = null;
            Raise();
        }

        public bool HasNote(string path) => view._store?.Get(path) is { } d && d.Path == path;
        public void OpenNote(string path) => view.OpenNoteByPath(path);
        public async Task SyncNowAsync() { if (view._syncCoordinator is { } c) await c.SyncNowAsync(); }
    }
}
