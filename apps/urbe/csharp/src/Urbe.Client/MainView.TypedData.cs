using System.Security.Cryptography;
using System.Text;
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

        try
        {
            if (!Directory.EnumerateFileSystemEntries(directory).Any())
                return null;
        }
        catch (DirectoryNotFoundException) { return null; }

        OpenTypedStore(directory);
        return _typedStore!.ConsistentSnapshot();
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
            OpenTypedStore(TypedDataDirectory());
            if (TypedDataPanel is null)
            {
                TypedDataPanel = new TypedDataPanel(_typedStore!) { ZIndex = 3 };
                TypedDataPanel.Table.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshOpenNoteTableBlocks);
                _stage.Children.Add(TypedDataPanel);
            }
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
        ReleaseTypedData();
        _typedStore = FileTypedDataStore.Open(dir);
        _typedStoreDir = dir;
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
