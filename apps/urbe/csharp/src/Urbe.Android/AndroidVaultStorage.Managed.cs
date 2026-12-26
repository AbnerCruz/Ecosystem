using System.Text.Json;
using Android.Provider;
using AndroidUri = Android.Net.Uri;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.AndroidHost;

public sealed partial class AndroidVaultStorage
{
    private const string ManagedPreferenceKey = "urbe.native.android.numa.managed.v1";
    private const string LocalFolderName = "Local", ContainerName = "Numa", WitnessName = ".numa-installation.json";
    private sealed record ManagedScope(string ParentGrant, string ContainerId, string ChildId, string ChildName, string Witness);
    private readonly ManagedScope? _fixedScope;
    private ManagedScope? _managedLocalScope;
    public AndroidVaultStorage() { }
    private AndroidVaultStorage(ManagedScope scope) => _fixedScope = scope;
    private static ManagedScope? ReadManagedPreference() =>
        Preferences.GetString(ManagedPreferenceKey, null) is { } json
            ? JsonSerializer.Deserialize<ManagedScope>(json) ?? throw new IOException("Seleção Numa inválida.") : null;
    public string? VaultDisplayPath
    {
        get
        {
            if (!IsConnected) return null;
            try
            {
                if ((_fixedScope ?? _managedLocalScope) is { } managed)
                {
                    var parent = AndroidUri.Parse(managed.ParentGrant);
                    if (parent?.Authority == "com.android.externalstorage.documents" && DocumentsContract.GetTreeDocumentId(parent) is { } id)
                        return ManagedNumaFolder.DescribeExternalFolder(id, ContainerName, managed.ChildName);
                    return "Pasta escolhida / " + ContainerName + " / " + managed.ChildName;
                }
                if (_tree?.Authority == "com.android.externalstorage.documents" && DocumentsContract.IsTreeUri(_tree) &&
                    DocumentsContract.GetTreeDocumentId(_tree) is { } ordinary)
                    return ManagedNumaFolder.DescribeExternalFolder(ordinary);
            }
            catch (Java.Lang.Exception) { /* Never expose a raw URI or derive permissions from a label. */ }
            try { return VaultName; } catch (IOException) { return null; }
        }
    }
    public string? ManagedContentSelection => _fixedScope is { } scope ? JsonSerializer.Serialize(scope) : null;
    public bool HasManagedNumaFolder => _fixedScope == null && _tree != null &&
        _managedLocalScope is { } local && ValidateScope(local).Equals(_tree);

    private AndroidUri? CurrentTree()
    {
        if (_tree is { } tree && (_fixedScope ?? _managedLocalScope) is { } scope && !ValidateScope(scope).Equals(tree))
            throw new IOException("A pasta física do Numa mudou.");
        return _tree;
    }
    private static AndroidUri ParentGrant(string uri)
    {
        var tree = AndroidUri.Parse(uri) ?? throw new IOException("Pasta selecionada inválida.");
        if (tree.Authority != "com.android.externalstorage.documents" || tree.Scheme != "content" ||
            tree.PathSegments?.Count != 2 || !DocumentsContract.IsTreeUri(tree))
            throw new IOException("Escolha uma pasta no armazenamento local do aparelho.");
        if (Resolver.PersistedUriPermissions?.Any(p => p.Uri?.Equals(tree) == true && p.IsReadPermission && p.IsWritePermission) != true)
            throw new UnauthorizedAccessException("A permissão permanente da pasta Numa não está disponível.");
        return tree;
    }
    private static ManagedNumaFolder.Entry[] Entries(AndroidUri tree, AndroidUri directory) =>
        Children(tree, directory).Select(x => new ManagedNumaFolder.Entry(x.DocumentId, x.Name, x.MimeType == DirectoryMime)).ToArray();
    private static string CreateManagedChild(AndroidUri tree, AndroidUri parent, string name)
    {
        var made = ManagedNumaFolder.CreateFresh(() => Entries(tree, parent), requested =>
        {
            var uri = DocumentsContract.CreateDocument(Resolver, parent, DirectoryMime, requested) ?? throw new IOException("Não foi possível criar " + requested);
            if (uri.Authority != tree.Authority) throw new IOException("Provedor de documentos inválido.");
            return DocumentsContract.GetDocumentId(uri) ?? throw new IOException("Pasta sem identidade.");
        }, name);
        if (Children(tree, DocumentUri(tree, made.Id)).Count != 0) throw new IOException("A nova pasta não está vazia.");
        return made.Id;
    }
    private static string WriteWitness(AndroidUri tree, string child)
    {
        var directory = DocumentUri(tree, child);
        var value = Guid.NewGuid().ToString("N");
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value));
        var file = DocumentsContract.CreateDocument(Resolver, directory, "application/json", WitnessName) ?? throw new IOException("Não foi possível confirmar a pasta criada.");
        if (DocumentsContract.GetDocumentId(file) is not { } id ||
            !Children(tree, directory).Any(e => e.DocumentId == id && e.Name == WitnessName && e.MimeType != DirectoryMime))
            throw new IOException("O provedor não confirmou a identidade da pasta.");
        PutBytes(file, bytes);
        if (!ReadBytes(file).AsSpan().SequenceEqual(bytes)) throw new IOException("Não foi possível confirmar a gravação da pasta.");
        return value;
    }
    private static bool ReadWitness(AndroidUri marker, string value)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value));
        using var input = Resolver.OpenInputStream(marker);
        if (input == null) return false;
        var observed = new byte[bytes.Length];
        int offset = 0;
        while (offset < observed.Length)
        {
            int count = input.Read(observed, offset, observed.Length - offset);
            if (count <= 0) return false;
            offset += count;
        }
        return input.ReadByte() == -1 && observed.AsSpan().SequenceEqual(bytes);
    }
    private static AndroidUri ValidateScope(ManagedScope scope)
    {
        try
        {
            var tree = ParentGrant(scope.ParentGrant);
            ManagedNumaFolder.Confirm(Entries(tree, Root(tree)), scope.ContainerId, ContainerName);
            ManagedNumaFolder.Confirm(Entries(tree, DocumentUri(tree, scope.ContainerId)), scope.ChildId, scope.ChildName);
            if (scope.ChildId == scope.ContainerId || scope.ChildId == DocumentsContract.GetTreeDocumentId(tree)) throw new IOException("Identidade da pasta Numa inválida.");
            var directory = DocumentUri(tree, scope.ChildId);
            var marker = FindChild(tree, directory, WitnessName) ?? throw new IOException("A pasta física do Numa foi substituída ou perdeu sua identificação.");
            // A path-based provider may reuse the same document ID after replacement.
            // The random non-secret witness is checked as well, never as account authority.
            if (scope.Witness is not { Length: 32 } || !Guid.TryParseExact(scope.Witness, "N", out _) || !ReadWitness(marker, scope.Witness))
                throw new IOException("A identificação da pasta física do Numa não confere.");
            return directory;
        }
        catch (Java.Lang.Exception ex) { throw new IOException("A pasta física do Numa não está disponível.", ex); }
    }
    public Task VerifyContentAsync(CancellationToken token) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        if (_fixedScope != null && CurrentTree() == null) throw new IOException("A pasta física do cofre não está aberta.");
    }, token);
    public Task<VaultSnapshot?> RestoreManagedNumaFolderAsync(CancellationToken token) =>
        _fixedScope == null && ReadManagedPreference() != null ? RestoreAsync(token) : Task.FromResult<VaultSnapshot?>(null);
    public async Task<VaultSnapshot?> PickNewNumaFolderAsync(CancellationToken token, bool replaceRemembered = false)
    {
        if (_fixedScope != null || _tree != null) throw new IOException("A pasta atual não será substituída por esta configuração.");
        var activity = MainActivity.Current ?? throw new IOException("Activity indisponível.");
        var parent = await activity.PickVaultFolderAsync();
        if (parent is null) return null;
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (_tree != null || (!replaceRemembered && ReadManagedPreference() != null))
                    throw new IOException("A pasta Numa já foi selecionada. Reabra a pasta original.");
                var tree = ParentGrant(parent.ToString()!);
                var container = CreateManagedChild(tree, Root(tree), ContainerName);
                var local = CreateManagedChild(tree, DocumentUri(tree, container), LocalFolderName);
                var scope = new ManagedScope(tree.ToString()!, container, local, LocalFolderName, WriteWitness(tree, local));
                var selected = ValidateScope(scope);
                var snapshot = ReadScopedSnapshot(selected, token);
                token.ThrowIfCancellationRequested();
                if (Preferences.Edit()?.PutString(PreferenceKey, selected.ToString())
                    ?.PutString(ManagedPreferenceKey, JsonSerializer.Serialize(scope))?.Commit() != true)
                    throw new IOException("Não foi possível guardar a seleção da pasta Numa.");
                _managedLocalScope = scope;
                SetScopedSnapshot(selected, snapshot.Files, snapshot.Folders, snapshot.Listing);
                return snapshot.Snapshot;
            }, token).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
    private static (VaultSnapshot Snapshot, List<VaultFile> Files, List<string> Folders, List<string> Listing) ReadScopedSnapshot(AndroidUri selected, CancellationToken token)
    {
        var listing = new List<string>(); var folders = new List<string>();
        var files = ReadFiles(selected, token, listing: listing, folders: folders);
        return (VaultReader.Read(files, UrbeApp.InstalledVersion), files, folders, listing);
    }
    private void SetScopedSnapshot(AndroidUri selected, List<VaultFile> files, List<string> folders, List<string> listing)
    { _tree = selected; _baseline = Snapshot(files); _folderListing = folders; _listing = listing; }
    public async Task<ManagedNumaContent> OpenAccountContentAsync(string? recordedSelection, string newFolderName, CancellationToken token)
    {
        if (_fixedScope != null) throw new IOException("Seleção de conta inválida.");
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                ManagedScope scope;
                if (recordedSelection != null)
                {
                    scope = JsonSerializer.Deserialize<ManagedScope>(recordedSelection) ?? throw new IOException("Seleção do cofre inválida.");
                    if (scope.ChildName != newFolderName) throw new IOException("O cofre não corresponde à conta.");
                }
                else
                {
                    if (_managedLocalScope is not { } local || _tree?.Equals(ValidateScope(local)) != true)
                        throw new IOException("Selecione primeiro a pasta Numa.");
                    var tree = ParentGrant(local.ParentGrant);
                    var id = CreateManagedChild(tree, DocumentUri(tree, local.ContainerId), newFolderName);
                    scope = local with { ChildId = id, ChildName = newFolderName, Witness = WriteWitness(tree, id) };
                }
                ValidateScope(scope);
                return new ManagedNumaContent(JsonSerializer.Serialize(scope), new AndroidVaultStorage(scope));
            }, token).ConfigureAwait(false);
        }
        catch (Java.Lang.Exception ex) { throw new IOException("Não foi possível abrir a pasta física do cofre.", ex); }
        finally { _gate.Release(); }
    }
    private async Task<VaultSnapshot?> OpenFixedScopeAsync(CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var selected = ValidateScope(_fixedScope!);
                var result = ReadScopedSnapshot(selected, token);
                SetScopedSnapshot(selected, result.Files, result.Folders, result.Listing);
                return result.Snapshot;
            }, token).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
}
