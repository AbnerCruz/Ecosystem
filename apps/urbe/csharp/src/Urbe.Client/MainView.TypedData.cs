using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Urbe.Client.Ui;
using Urbe.Core.Data.Typed;

namespace Urbe.Client;

/// <summary>
/// "Tabela de dados" (ADR-0055 / NUM-R06): the command that opens the typed table over this vault's typed-data store.
/// The store is the app's own, in private storage, one directory per vault (ADR-0055: never in the vault folder);
/// nothing is created until the command is run. Every change is a typed operation the table view commits.
/// Sync of these files is not in this slice (P25).
/// </summary>
public sealed partial class MainView
{
    /// <summary>
    /// Where the typed-data stores live (one subfolder per vault). Null: the app's private local-data folder. The Android head and
    /// tests can set it.
    /// </summary>
    public static string? TypedDataFolder { get; set; }

    private FileTypedDataStore? _typedStore;
    private string? _typedStoreDir;
    private PhysicalTablePublicationLoop? _localTablePublication;
    private Action? _localTableCommit;
    private bool _recoveringPortableTables;

    /// <summary>The screen of the typed table, or null until the command has been run.</summary>
    public TypedDataPanel? TypedDataPanel { get; private set; }

    private string TypedDataDirectory() => TypedDataDirectoryFor(_vault?.AtlasVaultSessionKey is { Length: > 0 } key ? key : _vault?.VaultName is { Length: > 0 } name ? name : "sem-vault");

    private static string TypedDataRoot => TypedDataFolder ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Urbe", "typed-data");

    private static string TypedDataDirectoryFor(string identity)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16].ToLowerInvariant();
        return Path.Combine(TypedDataRoot, hash);
    }

    private byte[]? SnapshotTypedDataForExport(string directory)
    {
        if (_typedStore is not null && _typedStoreDir == directory)
            return _typedStore.ConsistentSnapshot();
        return FileTypedDataStore.ReadSnapshotForExport(directory);
    }

    private bool CanRecoverPortableTables
    {
        get
        {
#if NUMA_IDENTITY_PILOT
            if (_workspace != null) return false;
#endif
            if (_recoveringPortableTables || !VaultWritable || _typedStore != null || string.IsNullOrEmpty(_vault?.AtlasVaultSessionKey)) return false;
            try { var directory = TypedDataDirectory(); return !LocalTablePublicationFence.IsDraining(directory) && FileTypedDataStore.IsEmptyLocalRecoveryTarget(directory); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    private static string PhysicalTableReceipt(string directory) => Path.Combine(directory, "physical-tables", "receipt.json");

    private bool RequiresPhysicalRecovery(string directory) => _typedStore == null &&
        _vault is IPhysicalTypedSnapshotStorage { PhysicalSnapshotIdentity: not null } &&
        File.Exists(PhysicalTableReceipt(directory)) && FileTypedDataStore.IsEmptyLocalRecoveryTarget(directory);

    // The user can choose a portable .numa file after reinstall, even if this device's
    // private receipt no longer exists. Import into a fresh LOCAL store, never into an
    // account journal or confirmed store. No identity can be inferred from the filename.
    private Task RecoverPortableTablesAsync() => RecoverPortableTablesAsync(fromReceipt: false);

    private async Task RecoverPortableTablesAsync(bool fromReceipt)
    {
        if (!CanRecoverPortableTables || _vault is not { AtlasVaultSessionKey: { } key } folder)
        {
            ShowLifeNotice("Escolha uma pasta local sem tabelas existentes para recuperar uma cópia.", Ui.ToastKind.Warning);
            return;
        }
        var directory = TypedDataDirectory();
        bool SameLocalFolder()
        {
#if NUMA_IDENTITY_PILOT
            if (_workspace != null) return false;
#endif
            return VaultWritable && ReferenceEquals(_vault, folder) && _vault?.AtlasVaultSessionKey == key &&
                _typedStore == null && TypedDataDirectory() == directory;
        }
        _recoveringPortableTables = true;
        try
        {
            byte[] bytes;
            string name;
            if (fromReceipt)
            {
                if (folder is not IPhysicalTypedSnapshotStorage { PhysicalSnapshotIdentity: { } identity } physical) return;
                bytes = await new PhysicalTableSnapshotPublisher(physical, identity, PhysicalTableReceipt(directory))
                    .ReadVerifiedLatestAsync(CancellationToken.None);
                name = "Última cópia verificada desta pasta";
            }
            else
            {
                if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } picker) return;
                var selected = await picker.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    // .numa is not a registered Android MIME type. Let the provider
                    // display arbitrary files; the content digest/format below is decisive.
                    Title = "Recuperar tabelas (.numa)", AllowMultiple = false
                });
                if (selected.Count != 1) return;
                name = selected[0].Name;
                await using var input = await selected[0].OpenReadAsync();
                using var output = new MemoryStream();
                var buffer = new byte[64 * 1024];
                int count;
                while ((count = await input.ReadAsync(buffer)) > 0)
                {
                    if (output.Length + count > FileTypedDataStore.MaxPortableRecoveryBytes)
                        throw new IOException("A cópia excede o limite de recuperação neste aparelho.");
                    output.Write(buffer, 0, count);
                }
                bytes = output.ToArray();
            }
            var info = await Task.Run(() => FileTypedDataStore.VerifyPortableSnapshot(bytes));
            if (!SameLocalFolder()) return;
            if (!await Dialogs.ConfirmAsync("Recuperar tabelas neste aparelho?",
                $"{name}: {info.Types} tabelas, {info.Entities} registros. Somente conteúdo local; nenhuma conta, diário de envio ou acesso no servidor será recuperado. Nenhuma tabela existente será substituída.", "Recuperar")) return;
            if (!SameLocalFolder()) return;
            await Task.Run(() => FileTypedDataStore.RecoverPortableSnapshotToEmptyLocalStore(bytes, directory));
            if (!SameLocalFolder()) return;
            ShowLifeNotice("Cópia de tabelas recuperada apenas neste aparelho.");
            ShowTypedData();
        }
        catch (Exception ex) when (ex is DataStoreException or IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException or NotSupportedException)
        { ShowLifeNotice("A cópia não pôde ser recuperada. Os arquivos originais foram preservados.", Ui.ToastKind.Warning); }
        finally { _recoveringPortableTables = false; }
    }

    // Explicit lifecycle/picker barrier. A deadline does not cancel a copy that is in
    // progress, nor invalidate the already durable app-private source. The caller can
    // warn or defer a folder change if the physical publication could not be confirmed.
    private async Task<bool> FlushPhysicalTablesAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var local = _localTablePublication;
            _localTableCommit?.Invoke();  // retry a previous capture/write failure from the private source
            var localReady = local?.DrainAsync(timeout.Token) ?? Task.FromResult(true);
            var accountReady = _accountTables?.FlushPhysicalTablesAsync(timeout.Token) ?? Task.FromResult(true);
            if ((await Task.WhenAll(localReady, accountReady)).All(confirmed => confirmed)) return true;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        ShowLifeNotice("Tabelas guardadas neste aparelho; a cópia na pasta Numa ainda não foi confirmada.", Ui.ToastKind.Warning);
        return false;
    }

    /// <summary>Opens "Tabela de dados" on this vault's store; a store that cannot be opened is said in words.</summary>
    public void ShowTypedData()
    {
        if (_store is null) return;
#if NUMA_IDENTITY_PILOT
        if (_workspace != null)
        {
            if (AccountTableActions().FirstOrDefault()?.Run is { } open) _ = open();
            else ShowLifeNotice("Tabela da conta indisponível durante a sincronização ou sem acesso confirmado.", Ui.ToastKind.Warning);
            return;
        }
#endif
        try
        {
            var directory = TypedDataDirectory();
            if (RequiresPhysicalRecovery(directory))
            {
                if (!_recoveringPortableTables) _ = RecoverPortableTablesAsync(fromReceipt: true);
                return;
            }
            OpenTypedStore(directory);
            if (TypedDataPanel is null)
            {
                TypedDataPanel = new TypedDataPanel(_typedStore!) { ZIndex = 3 };
                TypedDataPanel.Table.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshOpenNoteTableBlocks);
                _stage.Children.Add(TypedDataPanel);
            }
            if (_localTablePublication is { } physical) TypedDataPanel.SetSyncText(physical.Status);
            TypedDataPanel.IsVisible = true;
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
        if (LocalTablePublicationFence.IsDraining(dir)) throw new IOException("A cópia das tabelas anteriores está terminando. Abra novamente em instantes.");
        if (RequiresPhysicalRecovery(dir)) throw new IOException("Existe uma cópia física verificável. Abra Tabela de dados para recuperar antes de criar tabelas novas.");
        ReleaseTypedData();
        _typedStore = FileTypedDataStore.Open(dir);
        _typedStoreDir = dir;
        if (_vault is IPhysicalTypedSnapshotStorage { PhysicalSnapshotIdentity: { } identity } physical)
        {
            var opened = _typedStore;
            var publication = _localTablePublication = new PhysicalTablePublicationLoop(
                new PhysicalTableSnapshotPublisher(physical, identity, PhysicalTableReceipt(dir)));
            publication.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_localTablePublication == publication) TypedDataPanel?.SetSyncText(publication.Status);
            });
            _localTableCommit = () =>
            {
                try { publication.Queue(opened.PortableSnapshot()); }
                catch (Exception ex) when (ex is IOException or DataStoreException or InvalidOperationException)
                { publication.MarkCaptureFailed(); }
            };
            opened.Committed += _localTableCommit;
            _localTableCommit();
        }
    }

    /// <summary>Closes the screen and the store (another vault, or the view leaving the screen); the files stay.</summary>
    private void ReleaseTypedData()
    {
        if (TypedDataPanel is not null) { TypedDataPanel.IsVisible = false; _stage.Children.Remove(TypedDataPanel); }
        TypedDataPanel = null;
        if (_typedStore != null && _localTableCommit != null) _typedStore.Committed -= _localTableCommit;
        _localTableCommit = null;
        if (_localTablePublication is { } publication)
        {
            var drain = publication.CompleteAsync();
            if (_typedStoreDir is { } directory) LocalTablePublicationFence.Track(directory, drain);
        }
        _localTablePublication = null;
        _typedStore?.Dispose();
        _typedStore = null;
        _typedStoreDir = null;
    }
}
