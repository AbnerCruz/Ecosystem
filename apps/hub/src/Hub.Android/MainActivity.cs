using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using Hub.Core;

namespace HubApp;

/// <summary>
/// Tela única do Hub: lê o estado (Hub.Core), escolhe o que mostrar (SnapshotPolicy) e desenha o HubScreen. Leituras do repositório são somente leitura:
/// nada é gravado no repositório; cache e APKs conferidos ficam na área privada do app.
/// </summary>
[Activity(Label = "Abihub", Theme = "@android:style/Theme.Material.Light.NoActionBar", MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenLayout)]
public sealed partial class MainActivity : Activity
{
    // Ponto de partida do app: o repositório do Ecosystem é a única coisa que o Hub não descobre sozinho (HubOptions).
    static readonly HubOptions Options = new(new RepositoryRef("AbnerCruz", "Ecosystem"))
    {
#if HUB_PILOT_APP_LINK
        Distribution = AbiDistribution.Pilot()
#endif
    };
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    ScreenRenderer? _renderer;
    HubSnapshot? _snapshot;
    ReleaseNotesDialogs? _releaseNotes;
    LocalToolsDialog? _tools;
    Button? _refresh;
    TextView? _status;
    CancellationTokenSource? _load;
    bool _refreshing;
    bool _destroyed;
    bool _startupFailed;
    long _lastDirectRefresh;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        try { InitializeScreen(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        { HandleStartupFailure(error); }
    }

    private void InitializeScreen()
    {
        HubInstaller.Changed += InstallationChanged;

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetOnApplyWindowInsetsListener(new SystemBarsPadding());

        root.SetBackgroundColor(global::Android.Graphics.Color.ParseColor("#F1F5FB"));
        int gap = ScreenRenderer.Dp(this, 16);
        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetPadding(gap, gap, gap, 0);
        header.SetGravity(GravityFlags.CenterVertical);
        header.AddView(HomeStyle.Label(this, "Abihub", 27, true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _refresh = HomeStyle.ActionButton(this, "Atualizar");
        _refresh.Click += (_, _) => Refresh();
        header.AddView(_refresh);
        root.AddView(header);
        _status = HomeStyle.Label(this, "", 14);
        _status.SetPadding(gap, 0, gap, gap);
        root.AddView(_status);

        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.SetPadding(gap, 0, gap, gap);
#if HUB_IDENTITY_PILOT
        var account = HomeStyle.Card(this);
        account.AddView(HomeStyle.Label(this, "Conta Abi", 19, true));
        AddIdentityPilotControls(account);
        content.AddView(account);
#endif
        var productsContent = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.AddView(productsContent);
        var downloads = HomeStyle.Card(this);
        AddDownloads(downloads);
        AddGroup(content, "Downloads", downloads, HubDownloads.Session.Status.Active || HubInstaller.HasOperation(this));

        var local = HomeStyle.Card(this);
        _tools = new LocalToolsDialog(this);
        var tools = new Button(this) { Text = "Analisar texto" };
        tools.Click += (_, _) => _tools.Show();
        local.AddView(tools);
        AddIpcControls(local);
        AddGroup(content, "Ferramentas locais", local, false);
        var scroll = new ScrollView(this);
        scroll.AddView(content);
        root.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        SetContentView(root);

        _releaseNotes = new ReleaseNotesDialogs(this, ObserveLibraryInstallation);
        _renderer = new ScreenRenderer(this, productsContent, id => _releaseNotes.ShowHistory(_snapshot, id, _refreshing));

        Refresh(initial: true);
    }

    void AddGroup(LinearLayout parent, string name, LinearLayout group, bool expanded)
    {
        var toggle = HomeStyle.ActionButton(this, name);
        void Show(bool open)
        {
            group.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
            toggle.Text = name + (open ? "  −" : "  +");
            toggle.ContentDescription = (open ? "Recolher " : "Expandir ") + name;
        }
        Show(expanded);
        toggle.Click += (_, _) => Show(group.Visibility != ViewStates.Visible);
        parent.AddView(toggle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent) { BottomMargin = ScreenRenderer.Dp(this, 8) });
        parent.AddView(group);
    }

    void RenderLibrary() => _renderer?.Render(HubScreenBuilder.BuildLibrary(_snapshot, ObserveLibraryInstallation, _refreshing));

    private void HandleStartupFailure(Exception error)
    {
        _startupFailed = true;
        _load?.Cancel();
        // Callbacks de operações iniciadas antes da falha não podem visitar
        // controles parcialmente construídos. OnDestroy também é idempotente.
#if HUB_IDENTITY_PILOT
        PilotIdentityUi.Changed -= RenderIdentityPilot;
#endif
        UnobserveDownloads();
        HubInstaller.Changed -= InstallationChanged;
        ClearInstallationTrust();
        _refreshing = false;
        if (_refresh is not null) _refresh.Enabled = false;

        // Uma exceção gerenciada deve resultar em tela recuperável, não processo
        // encerrado nem instalação autorizada por estado incompleto.
        var diagnostic = HubStartupDiagnostic.From(error);
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(ScreenRenderer.Dp(this, 20), ScreenRenderer.Dp(this, 40),
            ScreenRenderer.Dp(this, 20), ScreenRenderer.Dp(this, 20));
        var title = new TextView(this) { Text = "Abihub não iniciou", TextSize = 22 };
        title.SetTypeface(null, global::Android.Graphics.TypefaceStyle.Bold);
        var detail = new TextView(this) { Text = diagnostic.Explanation, TextSize = 16 };
        var code = new TextView(this) { Text = "Diagnóstico: " + diagnostic.Id, TextSize = 14 };
        var hint = new TextView(this)
        {
            Text = "Os dados e aplicativos instalados não foram apagados. " +
                "Se o problema persistir, informe o código de diagnóstico.",
            TextSize = 14
        };
        var retry = new Button(this) { Text = "Tentar novamente" };
        retry.Click += (_, _) => Recreate(); // nova Activity; nenhuma instalação automática
        root.AddView(title);
        root.AddView(detail);
        root.AddView(code);
        root.AddView(hint);
        root.AddView(retry);
        SetContentView(root);
    }

    protected override void OnDestroy()
    {
#if HUB_IDENTITY_PILOT
        PilotIdentityUi.Changed -= RenderIdentityPilot;
#endif
        UnobserveDownloads();
        HubInstaller.Changed -= InstallationChanged;
        _prepareInstall?.Cancel();
        _checkingDownload?.Cancel();
        _installConfirmation?.Dismiss();
        _releaseNotes?.Dismiss();
        _tools?.Dismiss();
        _destroyed = true;
        _load?.Cancel();
        base.OnDestroy();
    }

    protected override void OnStart()
    {
        base.OnStart();
        if (_startupFailed) return;
        try
        {
            ObserveDownloads();
            HubInstaller.Recover(this);
            UpdateInstallationControls();
            RenderLibrary();
            _releaseNotes?.Refresh(_snapshot, _refreshing);
            PromptPendingIpcPairing();
            if (Options.Distribution is not null && _load is null && _checkingDownload is null &&
                System.Environment.TickCount64 - _lastDirectRefresh >= TimeSpan.FromMinutes(15).TotalMilliseconds &&
                !HubDownloads.Session.Status.Active && !HubInstaller.Preparing && !HubInstaller.HasOperation(this) &&
                !_checkingInstall && _installConfirmation is null && _awaitingNotificationPermission is null)
                Refresh();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        { HandleStartupFailure(error); }
    }

    protected override void OnStop()
    {
        UnobserveDownloads();
        _tools?.Dismiss();
        base.OnStop();
    }

    async void Refresh(bool initial = false)
    {
        if (_startupFailed || _destroyed) return;
        var cacheOnly = HubDownloads.Session.Status.Active;
        if (cacheOnly && !initial) return;
        if (!cacheOnly && Options.Distribution is not null) _lastDirectRefresh = System.Environment.TickCount64;
        _load?.Cancel();
        // Uma atualização anterior pode terminar depois da nova. Só a atualização
        // ainda ativa pode reabilitar controles ou publicar resultados.
        var request = new CancellationTokenSource();
        _load = request;
        var ct = request.Token;

        try
        {
            _refreshing = true;
            ClearInstallationTrust(); // nenhuma confiança da consulta anterior enquanto revalidamos
            if (!initial) RenderLibrary();
            _refresh!.Enabled = false;
            UpdateDownloadControls();
            _status!.Text = cacheOnly ? "Carregando biblioteca salva…" : "Atualizando…";
            _releaseNotes?.Refresh(_snapshot, true);

            bool Current() => !ct.IsCancellationRequested && !_destroyed && !_startupFailed
                && ReferenceEquals(_load, request);

            void Preview(HubSnapshot cached)
            {
                if (!Current()) return;
                _snapshot = cached;
                RenderLibrary();
                _releaseNotes?.Refresh(cached, true);
                ShowDownloadChoices(cached);
            }

            // Resolva o caminho na UI. A leitura em segundo plano não acessa a Activity.
            var cachePath = FilesDir?.AbsolutePath is { } dir
                ? System.IO.Path.Combine(dir, Options.Distribution is null ? "hub-snapshot.json" : "hub-abi-snapshot.json") : null;
            var (fresh, choice) = await SnapshotPolicy.LoadLibraryAsync(
                () => cachePath is null ? null : File.ReadAllText(cachePath),
                cacheOnly ? null : token => new HubLoader(Http, Options).LoadLibraryAsync(token, VisiblePackages),
                initial ? Preview : null, ct);
            if (!Current()) return;
            if (cachePath is not null && choice.ToCache is { } json)
            {
                await SnapshotCache.SaveAsync(cachePath, json, ct);
                if (!Current()) return;
            }
            _snapshot = choice.Show;
            _refreshing = false;
            RenderLibrary();
            _releaseNotes?.Refresh(_snapshot, false);
            ShowDownloadChoices(choice.Show);
            _status.Text = HubScreenBuilder.LibraryStatus(choice.Show, DateTime.Now);
            UpdateDownloadControls();

            if (cacheOnly) return;
            try { await RefreshInstallationTrust(fresh, ct); }
            catch (System.OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception)
            {
                // Falha de rede/parsing da aprovação não pode virar exceção solta
                // de async void nem autorização antiga para instalar/abrir.
                if (ct.IsCancellationRequested || _destroyed || _startupFailed || !ReferenceEquals(_load, request)) return;
                ClearInstallationTrust();
                _status.Text += " Confiança de instalação indisponível; instalação bloqueada.";
                UpdateInstallationControls();
            }
        }
        catch (System.OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception)
        {
            // Nunca inferir sucesso; manter apenas a última projeção já exibida.
            if (!_destroyed && !_startupFailed && !ct.IsCancellationRequested && ReferenceEquals(_load, request))
            {
                ClearInstallationTrust();
                _status!.Text = "Falha ao atualizar o Hub. Tente novamente; instalações bloqueadas.";
                UpdateInstallationControls();
            }
        }
        finally
        {
            if (ReferenceEquals(_load, request))
            {
                _load = null;
                _refreshing = false;
                if (!_destroyed && !_startupFailed)
                {
                    _releaseNotes?.Refresh(_snapshot, false);
                    UpdateDownloadControls();
                }
            }
            request.Dispose();
        }
    }

    /// <summary>Evita que o conteúdo fique sob as barras do sistema (Android 15+ desenha de borda a borda).</summary>
    sealed class SystemBarsPadding : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var bars = insets.GetInsets(WindowInsets.Type.SystemBars());
                v.SetPadding(bars.Left, bars.Top, bars.Right, bars.Bottom);
            }
            return insets;
        }
    }
}
