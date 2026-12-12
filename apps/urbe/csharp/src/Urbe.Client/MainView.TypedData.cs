using System.Security.Cryptography;
using System.Text;
using Urbe.Client.Ui;
using Urbe.Core.Data;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Client;

/// <summary>
/// "Tabela de dados" (ADR-0055 / NUM-R06): the command that opens the typed table over the vault's typed-data store. The store is
/// the app's own, in private storage, one directory per vault (ADR-0055: never in the vault folder); nothing is created until the
/// command is run. Every change is a typed operation the table view commits; this file only opens and closes the store.
/// </summary>
public sealed partial class MainView
{
    /// <summary>
    /// Where the typed-data stores live (one subfolder per vault). Null: the app's private local-data folder. The Android head and
    /// tests can set it.
    /// </summary>
    public static string? TypedDataFolder { get; set; }

    private SyncedTypedDataStore? _typedStore;
    private string? _typedStoreDir;

    /// <summary>The screen of the typed table, or null until the command has been run.</summary>
    public TypedDataPanel? TypedDataPanel { get; private set; }

    private string TypedDataDirectory()
    {
        var root = TypedDataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Urbe", "typed-data");
        var identity = _vault?.AtlasVaultSessionKey is { Length: > 0 } key ? key : _vault?.VaultName is { Length: > 0 } name ? name : "sem-vault";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16].ToLowerInvariant();
        return Path.Combine(root, hash);
    }

    /// <summary>Opens "Tabela de dados" on this vault's store; a store that cannot be opened is said in words.</summary>
    public void ShowTypedData()
    {
        if (_store is null) return;
        try
        {
            OpenTypedStore(TypedDataDirectory());
            if (TypedDataPanel is null)
            {
                TypedDataPanel = new TypedDataPanel(_typedStore!) { ZIndex = 3 };
                _stage.Children.Add(TypedDataPanel);
                TypedDataPanel.ShowSync(_typedStore!.PendingCount, _typedStore.Notices, _typedStore.BoundToOtherSpace);
            }
            TypedDataPanel.IsVisible = true;
            _syncCoordinator?.NotifyTypedDataChanged();   // opening the table also brings what other devices changed
        }
        catch (Exception ex) when (ex is DataStoreException or IOException or UnauthorizedAccessException)
        {
            ReleaseTypedData();
            ShowLifeNotice("Não foi possível abrir a tabela de dados: " + ex.Message, Ui.ToastKind.Warning);
        }
    }

    /// <summary>The store of <paramref name="dir"/>, open (another one open before is closed first); the screen is not touched.</summary>
    private void OpenTypedStore(string dir)
    {
        if (_typedStore is not null && _typedStoreDir == dir) return;
        ReleaseTypedData();
        _typedStore = OpenSyncedTypedData(dir);
        _typedStoreDir = dir;
        var store = _typedStore;
        _typedStore.Committed += () =>
        {
            _syncCoordinator?.NotifyTypedDataChanged();
            Avalonia.Threading.Dispatcher.UIThread.Post(RefreshOpenNoteTableBlocks);
            // a change made on this device waits to be sent: the caption says so now, not only after a sync that may not come (no connection)
            if (_typedStore == store && TypedDataPanel is { } shown)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (TypedDataPanel == shown && _typedStore == store) shown.ShowWaiting(store.PendingCount, store.Notices, store.BoundToOtherSpace); });
        };
    }

    /// <summary>
    /// A table already used on this device syncs from the moment sync starts, not only after "Tabela de dados" is opened again in this
    /// run of the app (the addendum to ADR-0055 kept that as a known limit, #1109): what waited when the app was closed goes out by
    /// itself, and what other devices changed comes in. A vault whose table was never synced here opens nothing and creates nothing.
    /// A store that cannot be opened stays closed here; opening the table says why.
    /// </summary>
    private void OpenTypedDataForSync(NoteSyncCoordinator coordinator)
    {
        if (_store is null || _typedStore is not null) return;
        var dir = TypedDataDirectory();
        if (!SyncedTypedDataStore.HasBoundSpace(Path.Combine(dir, "sync"))) return;   // synced here before: opened only, it waits to be opened
        try { OpenTypedStore(dir); }
        catch (Exception ex) when (ex is DataStoreException or IOException or UnauthorizedAccessException) { ReleaseTypedData(); return; }
        coordinator.NotifyTypedDataChanged();
    }

    /// <summary>
    /// The synced store lives in <c>sync/</c> beside the files of the table kept only on this device (before sync); those are brought
    /// in once, as one transaction, and left in place untouched.
    /// </summary>
    private static SyncedTypedDataStore OpenSyncedTypedData(string dir)
    {
        var synced = SyncedTypedDataStore.Open(Path.Combine(dir, "sync"));
        try
        {
            if (File.Exists(Path.Combine(dir, "data.snapshot.json")) || File.Exists(Path.Combine(dir, "data.log")))
            {
                using var local = FileTypedDataStore.Open(dir);
                synced.Adopt(local);
            }
            return synced;
        }
        catch { synced.Dispose(); throw; }
    }

    /// <summary>Wires the open table into a sync worker: it is synced after the notes, and what arrives is shown.</summary>
    private void AttachTypedDataSync(NoteSyncCoordinator coordinator)
    {
        coordinator.TypedData = () => _typedStore;
        var space = _syncSpaceName;
        coordinator.TypedDataSpace = () => space;
        coordinator.TypedDataChanged += () =>
        {
            if (_syncCoordinator != coordinator) return;
            OnTypedDataReceived();
        };
    }

    /// <summary>What a sync brought into the table (or refused): the screen says so, and an open note whose ```dados block reads a table (<c>tabela:</c>) shows the new values (P22, #1113).</summary>
    private void OnTypedDataReceived()
    {
        if (_typedStore is not { } store) return;
        TypedDataPanel?.ShowSync(store.PendingCount, store.Notices, store.BoundToOtherSpace);
        RefreshOpenNoteTableBlocks();
    }

    /// <summary>Closes the screen and the store (another vault, or the view leaving the screen); the files stay.</summary>
    private void ReleaseTypedData()
    {
        if (TypedDataPanel is not null) { TypedDataPanel.IsVisible = false; _stage.Children.Remove(TypedDataPanel); }
        TypedDataPanel = null;
        _typedStore?.Dispose();
        _typedStore = null;
        _typedStoreDir = null;
    }
}
