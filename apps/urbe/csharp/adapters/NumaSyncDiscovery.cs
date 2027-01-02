using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Urbe.Core.Sync;
using Urbe.Core.Data.Typed;

namespace Urbe.Client;

// Stored inside the same authenticated, device-bound record as the Numa refresh credential.
// A local folder selection is never evidence of live permission to push or pull.
public interface INumaLocalSelection
{
    string? LoadSelection();
    void SaveSelection(string? value);
}

// Neither a definitive grant refusal (null) nor a transport failure authorizing offline fallback.
internal sealed class NumaBearerRejectedException() : IOException("O Sync recusou a credencial de acesso.");

// Native registration only. Neither the return from the browser nor a file in a vault
// may choose a token recipient, a space, a subject or an offline-edit policy.
public sealed class NumaSyncDiscovery
{
    private readonly Uri _origin;
    private readonly string _instance, _privateRoot;
    private readonly HttpClient _http;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 16 * 1024 };
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private sealed record Response(string Issuer, string Audience, string Client, string ServiceOrigin,
        string ServiceInstance, string Subject, string VaultId, string Space, bool AllowLocalEdits, string HistoryGeneration);

    public NumaSyncDiscovery(Uri origin, string instance, string privateRoot) : this(origin, instance, privateRoot, Http) { }
    internal HttpMessageHandler? DataHandler { get; }
    internal NumaSyncDiscovery(Uri origin, string instance, string privateRoot, HttpClient transport,
        HttpMessageHandler? dataHandler = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        if (origin is not { IsAbsoluteUri: true } || origin.Scheme != Uri.UriSchemeHttps ||
            origin.Host.Length == 0 || origin.UserInfo.Length != 0 || origin.PathAndQuery != "/" ||
            origin.Fragment.Length != 0 || origin.OriginalString != origin.AbsoluteUri || !Token(instance) ||
            !Path.IsPathFullyQualified(privateRoot))
            throw new ArgumentException("Registro do Sync inválido.");
        (_origin, _instance, _privateRoot) = (origin, instance, privateRoot);
        _http = transport;
        DataHandler = dataHandler;
    }

    internal static bool Token(string? value) => value is { Length: > 0 and <= 64 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':');

    internal ValueTask<NumaTableBinding?> ReadAsync(string bearer, Uri issuer, string audience,
        string client, CancellationToken ct) => ResolveAsync(bearer, issuer, audience, client, ct, activate: false);

    internal ValueTask<NumaTableBinding?> ActivateAsync(string bearer, Uri issuer, string audience,
        string client, CancellationToken ct) => ResolveAsync(bearer, issuer, audience, client, ct, activate: true);

    private async ValueTask<NumaTableBinding?> ResolveAsync(string bearer, Uri issuer, string audience,
        string client, CancellationToken ct, bool activate)
    {
        using var request = new HttpRequestMessage(activate ? HttpMethod.Post : HttpMethod.Get,
            new Uri(_origin, activate ? "eco-sync/v1/me/vault/activate" : "eco-sync/v1/me/vault"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        using var result = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (result.StatusCode == HttpStatusCode.Unauthorized) throw new NumaBearerRejectedException();
        if (result.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        if ((int)result.StatusCode >= 500 || result.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
            throw new HttpRequestException("Confirmação do cofre temporariamente indisponível.", null, result.StatusCode);
        if (result.StatusCode != HttpStatusCode.OK || result.Headers.CacheControl?.NoStore != true ||
            result.Content.Headers.ContentType?.MediaType != "application/json")
            throw new IOException("Confirmação do cofre indisponível.");
        var current = JsonSerializer.Deserialize<Response>(await result.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), Json);
        ct.ThrowIfCancellationRequested();
        return Validate(current, issuer, audience, client);
    }

    internal static string Encode(NumaTableBinding binding) =>
        JsonSerializer.Serialize(new Response(binding.Scope.Issuer, binding.Audience, binding.Client,
            binding.Origin.AbsoluteUri, binding.Scope.ServiceInstance, binding.Scope.Subject,
            binding.VaultId, binding.Scope.Space, true, binding.HistoryGeneration!), Json);

    internal NumaTableBinding? Decode(string value, Uri issuer, string audience, string client) =>
        Validate(JsonSerializer.Deserialize<Response>(value, Json), issuer, audience, client);

    private NumaTableBinding? Validate(Response? current, Uri issuer, string audience, string client)
    {
        if (current is not { AllowLocalEdits: true } || current.Issuer != issuer.AbsoluteUri ||
            current.Client != client || current.Audience != audience || current.ServiceOrigin != _origin.AbsoluteUri ||
            current.ServiceInstance != _instance || !Token(current.VaultId) || !Token(current.Space) ||
            !Token(current.HistoryGeneration) || string.IsNullOrWhiteSpace(current.Subject) ||
            current.Subject.Length > 256 || current.Subject.Any(char.IsControl)) return null;

        return new(new TypedSyncAccountScope(current.Issuer, current.Subject, _instance, current.Space),
            _origin, audience, client, current.VaultId, current.HistoryGeneration);
    }

    // Keep the generation OUT of the folder key: a restore must stop in front of the original
    // pending queue, not start an empty replica in another directory and replay old edits.
    internal NumaWorkspace Workspace(NumaTableBinding binding)
    {
        var scope = binding.Scope;
        var owner = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[]
        {
            scope.Issuer, scope.Subject, binding.Client, binding.Audience, binding.Origin.AbsoluteUri,
            scope.ServiceInstance, binding.VaultId, scope.Space
        })));
        var root = Path.Combine(_privateRoot, "account-v1", owner);
        return new(root, owner, binding);
    }
}

internal sealed partial record NumaWorkspace(string Root, string Owner, NumaTableBinding Binding, string? Slot = null)
{
    internal string Notes => Path.Combine(Root, "Notas");
    internal string Queue => Path.Combine(Root, Slot == null ? "queue" : "queue-" + Slot);
    private string Marker => Path.Combine(Root, "account.scope");
    private string Contents => Owner + "\n" + Binding.HistoryGeneration + "\n" + (Slot == null ? "" : Slot + "\n");

    internal NumaWorkspace Current()
    {
        if (!File.Exists(Marker)) return this;
        var fields = File.ReadAllText(Marker).Split('\n');
        if (fields.Length is not (3 or 4) || fields[^1] != "" || fields[0] != Owner ||
            !NumaSyncDiscovery.Token(fields[1]) || fields.Length == 4 &&
            (!Guid.TryParseExact(fields[2], "N", out var id) || id.ToString("N") != fields[2]))
            throw new NumaScopeChangedException();
        // Only the local generation and an optional opaque slot can come from disk.
        // The owner and every credential recipient remain those of the verified binding.
        return this with { Binding = Binding with { HistoryGeneration = fields[1] }, Slot = fields.Length == 4 ? fields[2] : null };
    }

    private string ActiveContent => Path.Combine(Root, "account-content.v1.json");
    private string PendingContent => Path.Combine(Root, "account-content.pending.json");
    internal bool HasPhysicalContent => File.Exists(ActiveContent);
    internal bool MatchesMountedStorage(IUrbeVaultStorage? storage)
    {
        if (storage is not IAccountFileStorage { IsConnected: true } account) return false;
        try
        {
            return HasPhysicalContent
                ? ReadPointer(ActiveContent) is { } pointer && account.ManagedContentSelection == pointer.Selection
                : account.ManagedContentSelection == null && account.AtlasVaultSessionKey == Notes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }
    internal bool HasPendingPhysicalMigration => !HasPhysicalContent && File.Exists(PendingContent);
    private sealed record ContentPointer(string FolderName, string Selection);
    private ContentPointer? ReadPointer(string path)
    {
        if (!File.Exists(path)) return null;
        var pointer = JsonSerializer.Deserialize<ContentPointer>(File.ReadAllText(path)) ?? throw new IOException("Seleção física inválida.");
        var prefix = "Conta-" + Owner;
        if (pointer.FolderName is not { } name || !name.StartsWith(prefix + "-", StringComparison.Ordinal) ||
            name.Length != prefix.Length + 13 || name[(prefix.Length + 1)..].Any(c => !char.IsAsciiHexDigitLower(c)) ||
            string.IsNullOrWhiteSpace(pointer.Selection)) throw new IOException("Identidade física inválida.");
        return pointer;
    }
    private string NewContentName() => "Conta-" + Owner + "-" + Guid.NewGuid().ToString("N")[..12];
    private static void WritePointer(string path, ContentPointer pointer)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".partial";
        using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        { output.Write(JsonSerializer.SerializeToUtf8Bytes(pointer)); output.Flush(true); }
        File.Move(temporary, path, overwrite: false);
    }

    internal void ArchivePendingMigration()
    {
        if (!HasPendingPhysicalMigration) return;
        File.Move(PendingContent, PendingContent + "." + Guid.NewGuid().ToString("N") + ".preserved", overwrite: false);
    }

    /// <summary>Explicit same-account copy; caller must freeze editing and drain Sync.</summary>
    internal async Task MigrateLegacyContentAsync(IManagedNumaFolderHost managed, CancellationToken token)
    {
        if (HasPhysicalContent || !Directory.Exists(Notes) || !Directory.Exists(Queue))
            throw new IOException("O cofre anterior não está disponível para migração.");
        var source = await OpenAsync(null, existingOnly: true, token).ConfigureAwait(false);
        if (await source.PickAsync(token).ConfigureAwait(false) is not { IsReadOnly: false })
            throw new IOException("O cofre anterior não está disponível para migração.");
        var selection = ReadPointer(PendingContent);
        var name = selection?.FolderName ?? NewContentName();
        var content = await managed.OpenAccountContentAsync(selection?.Selection, name, token).ConfigureAwait(false);
        if (string.IsNullOrEmpty(content.Selection) || (selection != null && content.Selection != selection.Selection))
            throw new IOException("O destino da migração não foi confirmado.");
        if (selection == null) WritePointer(PendingContent, new(name, content.Selection));
        if (await content.Storage.PickAsync(token).ConfigureAwait(false) is not { IsReadOnly: false })
            throw new IOException("A pasta escolhida não está disponível para migração.");
        var copiedRevision = await ManagedVaultMigration.CopyAndVerifyAsync(source, content.Storage, token).ConfigureAwait(false);
        if (content.Storage is not IPhysicalTypedSnapshotStorage { PhysicalSnapshotIdentity: { } identity } physical)
            throw new IOException("A nova pasta não aceita dados portáveis de tabelas.");
        using (var tables = SyncedTypedDataStore.OpenForAccount(Path.Combine(Queue, "tables"), Binding.Scope))
        {
            var publisher = new PhysicalTableSnapshotPublisher(physical, identity, Path.Combine(Queue, "physical-tables", "receipt.json"));
            await publisher.PublishAsync(tables.PortableSnapshot(), token).ConfigureAwait(false);
        }
        await content.Storage.VerifyContentAsync(token).ConfigureAwait(false);
        if (await content.Storage.ReloadAsync(token).ConfigureAwait(false) is not { IsReadOnly: false })
            throw new IOException("A nova pasta não pôde ser reaberta.");
        await ManagedVaultMigration.VerifyStillCurrentAsync(source, content.Storage, copiedRevision, token).ConfigureAwait(false);
        if (File.ReadAllText(Marker) != Contents)
            throw new NumaScopeChangedException();
        token.ThrowIfCancellationRequested();
        // All bytes verified; same private queue and owner marker, original untouched.
        File.Move(PendingContent, ActiveContent, overwrite: false);
    }

    internal async Task<IAccountFileStorage> OpenAsync(IManagedNumaFolderHost? managed, bool existingOnly, CancellationToken token)
    {
        var selectionFile = ActiveContent;
        if ((existingOnly || Slot != null) && ((!Directory.Exists(Notes) && !File.Exists(selectionFile)) || !Directory.Exists(Queue)))
            throw new NumaScopeChangedException();
        // A selected recovery slot was fully materialized before publication. Never
        // silently initialize a missing journal in an already selected slot.
        if (Slot != null && (!File.Exists(Path.Combine(Queue, "previous.scope")) ||
            !File.Exists(Path.Combine(Queue, "notes", SyncJournal.FileName)) ||
            !File.Exists(Path.Combine(Queue, "attachments", SyncJournal.FileName)) ||
            !File.Exists(Path.Combine(Queue, "tables", "sync.json"))))
            throw new NumaScopeChangedException();
        Directory.CreateDirectory(Root);
        var marker = Marker;
        var expected = Contents;
        if (!existingOnly && !Directory.EnumerateFileSystemEntries(Root).Any())
        {
            using var output = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(Encoding.UTF8.GetBytes(expected));
            output.Flush(true);
        }
        if (!File.Exists(marker) || File.ReadAllText(marker) != expected)
            throw new NumaScopeChangedException();
        if (Directory.Exists(Queue) && !Directory.Exists(Notes) && !File.Exists(selectionFile))
            throw new NumaScopeChangedException();
        // Only the private recorded association can identify physical account content.
        // Legacy private workspaces remain intact until explicit migration.
        if (File.Exists(selectionFile) || (!Directory.Exists(Notes) && managed?.HasManagedNumaFolder == true))
        {
            if (managed is null || (existingOnly && !File.Exists(selectionFile))) throw new IOException("A pasta física do cofre não está disponível.");
            var recorded = ReadPointer(selectionFile);
            var name = recorded?.FolderName ?? NewContentName();
            var content = await managed.OpenAccountContentAsync(recorded?.Selection, name, token);
            if (string.IsNullOrEmpty(content.Selection) || (recorded != null && content.Selection != recorded.Selection))
                throw new IOException("A identidade da pasta do cofre não foi confirmada.");
            token.ThrowIfCancellationRequested();
            if (recorded == null) WritePointer(selectionFile, new(name, content.Selection));
            return content.Storage;
        }
        if (managed != null && !Directory.Exists(Notes)) throw new IOException("Selecione primeiro uma pasta Numa neste aparelho.");
        Directory.CreateDirectory(Notes);
        // Legacy storage, never adopt a local folder on login.
        return new FolderVaultStorage(_ => Task.FromResult<string?>(Notes), Path.Combine(Root, "folder.json"));
    }
}

internal sealed class NumaScopeChangedException : IOException { }
