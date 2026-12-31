using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using Hub.Core;

namespace HubApp;

public sealed partial class MainActivity
{
    Spinner? _artifact;
    Button? _startDownload;
    Button? _cancelDownload;
    TextView? _downloadStatus;
    IReadOnlyList<ArtifactChoice> _choices = [];
    bool _observingDownloads;
    CancellationTokenSource? _checkingDownload;
    static bool _notificationPermissionRequested;
    ArtifactChoice? _awaitingNotificationPermission;
    const int NotificationPermissionRequest = 4202;

    void AddDownloads(LinearLayout root)
    {
        HubDownloads.Recover(this);
        var panel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.SetPadding(ScreenRenderer.Dp(this, 16), 0, ScreenRenderer.Dp(this, 16), ScreenRenderer.Dp(this, 8));
        panel.AddView(new TextView(this) { Text = "Baixar APK", TextSize = 16 });
        _artifact = new Spinner(this);
        _artifact.ItemSelected += (_, _) => UpdateDownloadControls(showSelection: true);
        panel.AddView(_artifact);
        var actions = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _startDownload = new Button(this) { Text = "Baixar e conferir", Enabled = false };
        _cancelDownload = new Button(this) { Text = "Cancelar", Enabled = false };
        _startDownload.Click += (_, _) => DownloadSelected();
        _cancelDownload.Click += (_, _) =>
        {
            if (_checkingDownload is not null) _checkingDownload.Cancel();
            else HubDownloads.Session.Cancel(HubDownloads.Session.Status.Operation);
        };
        actions.AddView(_startDownload, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        actions.AddView(_cancelDownload, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        panel.AddView(actions);
        _downloadStatus = new TextView(this) { TextSize = 13 };
        panel.AddView(_downloadStatus);
        AddInstallationControls(panel);
        root.AddView(panel);
    }

    void ShowDownloadChoices(HubSnapshot? snapshot)
    {
        if (HubDownloads.Session.Status.Active) return;
        var selected = SelectedArtifact();
        _choices = ArtifactCatalog.Choices(snapshot);
        if (Options.Distribution is not null)
            _choices = _choices.Where(c => !c.Stale && c.Asset.DirectCode is not null && ArtifactDownloader.Ineligible(c) is null).ToArray();
        var labels = _choices.Select(c => $"{c.ProductName} · {c.Tag} · {c.Asset.Name}").ToArray();
        if (labels.Length == 0) labels = ["Nenhum APK disponível no catálogo"];
        else if (Options.Distribution is not null)
            labels = ["Escolha um aplicativo", .. _choices.Select(c => $"{c.ProductName} · {ReleaseHistoryBuilder.Version(c.Tag, c.Channel.TagPrefix)}")];
        var adapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleSpinnerItem, labels);
        adapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        _artifact!.Adapter = adapter;
        if (Options.Distribution is not null) _artifact.SetSelection(ArtifactCatalog.DirectPosition(_choices, selected));
        UpdateDownloadControls(showSelection: true);
    }

    ArtifactChoice? SelectedArtifact()
    {
        int index = (_artifact?.SelectedItemPosition ?? -1) - (Options.Distribution is null ? 0 : 1);
        return index >= 0 && index < _choices.Count ? _choices[index] : null;
    }

    void UpdateDownloadControls(bool showSelection = false)
    {
        var choice = SelectedArtifact();
        var invalid = choice is null ? null : ArtifactDownloader.Ineligible(choice);
        bool busy = _checkingDownload is not null || HubDownloads.Session.Status.Active || HubInstaller.Preparing || _checkingInstall || _installConfirmation is not null || HubInstaller.HasOperation(this);
        _refresh!.Enabled = !busy && !_refreshing;
        _artifact!.Enabled = !busy && !_refreshing && _choices.Count > 0;
        _startDownload!.Enabled = !busy && !_refreshing && choice is not null && invalid is null &&
            (Options.Distribution is null || _approvedPackages.ContainsKey(choice.ProductId));
        _cancelDownload!.Enabled = _checkingDownload is not null || HubDownloads.Session.Status.Active && !HubDownloads.Session.Status.Cancelling;
        if (showSelection && !busy)
            _downloadStatus!.Text = choice is null ? (_choices.Count == 0 ? "Nenhum download disponível no momento." : "Selecione um aplicativo para conferir a versão.")
                : invalid?.Message ?? $"{choice.Asset.Size:N0} bytes · limite de {ArtifactDownloader.DefaultMaxBytes / 1024 / 1024} MiB."
                    + (choice.Stale ? " Metadados do último estado conhecido." : "");
        if (showSelection && !busy && HubDownloads.Session.Status is { Result: { } prior } previous)
            _downloadStatus!.Text += $"\nÚltima tentativa: {previous.Choice?.Asset.Name ?? "interrompida"} · {prior.Message}";
        UpdateInstallationControls();
    }

    void ObserveDownloads()
    {
        if (_observingDownloads) return;
        _observingDownloads = true;
        HubDownloads.Session.Changed += DownloadChanged;
        RenderDownloadStatus();
    }

    void UnobserveDownloads()
    {
        _observingDownloads = false;
        HubDownloads.Session.Changed -= DownloadChanged;
    }

    void DownloadChanged() => RunOnUiThread(() =>
    {
        if (!_destroyed && !_startupFailed && _observingDownloads) RenderDownloadStatus();
    });

    void RenderDownloadStatus()
    {
        var status = HubDownloads.Session.Status;
        if (_downloadStatus is null) return;
        if (status.Active)
            _downloadStatus.Text = status.Cancelling ? "Cancelando e descartando o arquivo incompleto…"
                : $"{status.Choice?.ProductName} · {status.Choice?.Asset.Name}\n"
                    + (status.Progress is { } p ? $"Baixando: {p.Bytes:N0} de {p.ExpectedBytes:N0} bytes."
                        : "Preparando download…")
                    + " Continua em segundo plano."
                    + (OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted
                        ? " Notificações bloqueadas; use Cancelar aqui ou o painel de apps ativos do Android." : "");
        else if (status.Result is { } result) _downloadStatus.Text = status.Choice is { } completed
            ? $"{completed.ProductName} · {completed.Asset.Name}\n{result.Message}" : result.Message;
        _refresh!.Enabled = !status.Active && !_refreshing;
        UpdateDownloadControls();
    }

    void DownloadSelected()
    {
        if (_destroyed || _refreshing || HubInstaller.Preparing || _checkingInstall || _installConfirmation is not null || HubInstaller.HasOperation(this) || HubDownloads.Session.Status.Active || SelectedArtifact() is not { } choice) return;
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && !_notificationPermissionRequested &&
            CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            _notificationPermissionRequested = true;
            _awaitingNotificationPermission = choice;
            RequestPermissions([Android.Manifest.Permission.PostNotifications], NotificationPermissionRequest);
            return;
        }
        StartDownload(choice);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != NotificationPermissionRequest) return;
        var choice = _awaitingNotificationPermission;
        _awaitingNotificationPermission = null;
        if (!_destroyed && choice is not null) StartDownload(choice);
    }

    async void StartDownload(ArtifactChoice choice)
    {
        bool Available() => !_destroyed && !_startupFailed && !_refreshing && !_checkingInstall &&
            _installConfirmation is null && !HubInstaller.Preparing && !HubInstaller.HasOperation(this) &&
            !HubDownloads.Session.Status.Active && choice == SelectedArtifact();
        if (_checkingDownload is not null || !Available()) return;
        if (Options.Distribution is not null)
        {
            using var request = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            _checkingDownload = request;
            UpdateDownloadControls();
            _downloadStatus!.Text = "Conferindo a versão publicada…";
            try
            {
                // The Android notification permission dialog can outlive an earlier approval.
                var fresh = await LoadTrust(choice, request.Token);
                request.Token.ThrowIfCancellationRequested();
                if (!Available()) return;
                if (!ArtifactCatalog.CanQueueDirect(choice, SelectedArtifact(),
                    _approvedPackages.GetValueOrDefault(choice.ProductId), fresh))
                {
                    _approvedPackages.Remove(choice.ProductId);
                    _downloadStatus.Text = "Versão ou aprovação indisponível. Atualize a biblioteca.";
                    RenderLibrary();
                    return;
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (!_destroyed) _downloadStatus.Text = "Conferência interrompida. Nenhum download iniciado.";
                return;
            }
            finally
            {
                _checkingDownload = null;
                if (!_destroyed && !_startupFailed) UpdateDownloadControls();
            }
        }
        if (!Available() || HubDownloads.Session.Queue(choice) is not { } operation) return;
        try
        {
            var intent = new Intent(this, typeof(ArtifactDownloadService))
                .SetAction(ArtifactDownloadService.StartAction)
                .PutExtra(ArtifactDownloadService.OperationExtra, operation.ToString());
            StartForegroundService(intent);
        }
        catch (Exception)
        { HubDownloads.Session.FailQueued(operation, "O Android não permitiu iniciar o download. Abra o Hub e tente novamente."); }
        RenderDownloadStatus();
    }
}
