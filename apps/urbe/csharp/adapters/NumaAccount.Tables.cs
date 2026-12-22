using Ecosystem.Identity.Client;
using Urbe.Client.Ui;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Client;

// An opaque id is never derived from the local folder. The pre-existing offline grant
// and the live Sync confirmation are independent requirements.
public sealed record NumaTableBinding(TypedSyncAccountScope Scope, Uri Origin, string Audience, string Client, string VaultId);
internal sealed record NumaVaultSession(NumaAccount Account, NumaTableBinding Binding, CancellationToken OfflineGrantEnd);

public sealed partial class MainView
{
    // Set by the trusted native host before constructing the view. Never infer access from a folder.
    public static NumaDeviceLogin? DeviceLogin { internal get; set; }
    private NumaDeviceLogin? _device = DeviceLogin;
    internal Task AccountStartup { get; private set; } = Task.CompletedTask;
    private CancellationTokenSource? _accountConnection;

    public void ResumeDeviceLogin()
    {
        _device ??= DeviceLogin;
        if (_device is not null && !TableResumePaused && AccountStartup.IsCompleted && !_device.Busy)
            StartVaultAccount();
    }

    partial void StartVaultAccount()
    {
        if (_device != null)
            AccountStartup = ConnectAsync(_typedVaultKey, _tablesGeneration, _device, requested: false);
    }

    private IEnumerable<DialogItem> IdentityActions()
    {
        if (_device is not { } device) yield break;
        if (device.Busy)
        {
            if (!device.CanCancel) yield break;
            yield return new DialogItem("Cancelar entrada na Conta Abi", Run: () =>
            {
                device.CancelOpening();
                return Task.CompletedTask;
            });
            yield break;
        }
        var hasSession = device.HasSession;
        var stored = !hasSession && device.MayHaveStoredSession;
        if (!hasSession)
            yield return new DialogItem(stored ? "Retomar Conta Abi" : "Entrar com a Conta Abi", Run: () =>
                AccountStartup = ConnectAsync(_typedVaultKey, _tablesGeneration, device, requested: true));
        if (hasSession || stored)
            yield return new DialogItem("Sair da Conta Abi neste aparelho", Detail: "Os arquivos locais permanecem no cofre.",
                Run: async () =>
                {
                    try
                    {
                        await Task.WhenAll(device.SignOutAsync(), CloseAccountTablesAsync());
                        ShowLifeNotice("Você saiu da Conta Abi neste aparelho.");
                    }
                    catch (SessionException e) when (e.Code == "remote_revocation_unconfirmed")
                    { ShowLifeNotice("Sessão local encerrada. A revogação no servidor continua sem confirmação.", ToastKind.Warning); }
                    catch (Exception e) when (e is SessionException or IOException or DataStoreException or UnauthorizedAccessException)
                    { ShowLifeNotice("Não foi possível confirmar a saída completa neste aparelho.", ToastKind.Warning); }
                });
    }

    partial void EndVaultAccount()
    {
        var previous = _accountConnection;
        _accountConnection = null;
        previous?.Cancel();
        previous?.Dispose();
    }

    private async Task ConnectAsync(string? key, long generation, NumaDeviceLogin device, bool requested)
    {
        bool SameVault() => generation == _tablesGeneration && key == _typedVaultKey &&
            key == _vault?.AtlasVaultSessionKey && _snapshot is { IsReadOnly: false };
        CancellationTokenSource? connection = null;
        var bound = false;
        try
        {
            if (!await device.ConnectAsync(requested)) return;
            if (requested) ShowLifeNotice("Conta Abi conectada.");
            if (string.IsNullOrEmpty(key) || !SameVault() || _store == null || _accountTables != null ||
                device.ForVault(key) is not { } host) return;
            var account = host.Account;
            var expected = host.Binding;
            connection = CancellationTokenSource.CreateLinkedTokenSource(account.SignedOut, host.OfflineGrantEnd);
            _accountConnection = connection;
            var lifetime = connection.Token;
            if (await account.VerifiedAccessAsync(expected, lifetime) is null)
            {
                if (SameVault() && !lifetime.IsCancellationRequested)
                    ShowLifeNotice("Sincronização não confirmada para este cofre. Os dados locais continuam disponíveis.", ToastKind.Warning);
                return;
            }
            if (!SameVault() || lifetime.IsCancellationRequested) return;

            // ReadVerifiedToken runs on the existing Sync worker, never on the UI thread.
            string? Read(CancellationToken ct)
            {
                using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime);
                try
                {
                    var token = account.VerifiedAccessAsync(expected, pending.Token).GetAwaiter().GetResult();
                    if (token is null && !lifetime.IsCancellationRequested) connection.Cancel();
                    return pending.IsCancellationRequested ? null : token;
                }
                catch (Exception e) when (e is SessionException or System.Text.Json.JsonException)
                { throw new IOException("Sessão da Conta Abi indisponível."); }
            }

            // Bind closes the previous lease. Do not let that cleanup cancel this pending one.
            _accountConnection = null;
            bound = await BindAccountTablesAsync(key, new(expected.Scope, expected.Origin, Read), lifetime, sendOnCommit: true);
            if (!bound) return;
            _accountConnection = connection;
            // Populate an empty device using the normal authenticated sync. Never replay a queue at startup.
            if (!TableResumePaused && _accountTables is { HasPending: false } tables &&
                tables.OnDevice(store => store.Seq) == 0)
                await SyncAccountTablesAsync(tables, automatic: false);
        }
        catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException or
            SessionException or System.Text.Json.JsonException or InvalidOperationException or DataStoreException)
        {
            if (generation == _tablesGeneration && connection?.IsCancellationRequested != true)
                ShowLifeNotice("Conta Abi indisponível. Os dados locais continuam acessíveis.", ToastKind.Warning);
        }
        finally
        {
            if (!bound)
            {
                if (ReferenceEquals(_accountConnection, connection)) _accountConnection = null;
                connection?.Dispose();
            }
        }
    }
}
