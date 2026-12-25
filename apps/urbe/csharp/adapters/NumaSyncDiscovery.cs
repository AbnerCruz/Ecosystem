using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Urbe.Core.Sync;

namespace Urbe.Client;

// Stored inside the same authenticated, device-bound record as the Numa refresh credential.
// A local folder selection is never evidence of live permission to push or pull.
public interface INumaLocalSelection
{
    string? LoadSelection();
    void SaveSelection(string? value);
}

// Native registration only. Neither the return from the browser nor a file in a vault
// may choose a token recipient, a space, a subject or an offline-edit policy.
public sealed class NumaSyncDiscovery
{
    private readonly Uri _origin;
    private readonly string _instance, _privateRoot;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 16 * 1024 };
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private sealed record Response(string Issuer, string Audience, string Client, string ServiceOrigin,
        string ServiceInstance, string Subject, string VaultId, string Space, bool AllowLocalEdits, string HistoryGeneration);

    public NumaSyncDiscovery(Uri origin, string instance, string privateRoot)
    {
        if (origin is not { IsAbsoluteUri: true } || origin.Scheme != Uri.UriSchemeHttps ||
            origin.Host.Length == 0 || origin.UserInfo.Length != 0 || origin.PathAndQuery != "/" ||
            origin.Fragment.Length != 0 || origin.OriginalString != origin.AbsoluteUri || !Token(instance) ||
            !Path.IsPathFullyQualified(privateRoot))
            throw new ArgumentException("Registro do Sync inválido.");
        (_origin, _instance, _privateRoot) = (origin, instance, privateRoot);
    }

    private static bool Token(string? value) => value is { Length: > 0 and <= 64 } &&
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
        using var result = await Http.SendAsync(request, ct).ConfigureAwait(false);
        if (result.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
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

internal sealed record NumaWorkspace(string Root, string Owner, NumaTableBinding Binding)
{
    internal string Notes => Path.Combine(Root, "Notas");
    internal string Queue => Path.Combine(Root, "queue");

    internal FolderVaultStorage Open(bool existingOnly = false)
    {
        if (existingOnly && (!Directory.Exists(Notes) || !Directory.Exists(Queue)))
            throw new NumaScopeChangedException();
        Directory.CreateDirectory(Root);
        var marker = Path.Combine(Root, "account.scope");
        var expected = Owner + "\n" + Binding.HistoryGeneration + "\n";
        if (!existingOnly && !Directory.EnumerateFileSystemEntries(Root).Any())
        {
            using var output = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(Encoding.UTF8.GetBytes(expected));
            output.Flush(true);
        }
        if (!File.Exists(marker) || File.ReadAllText(marker) != expected)
            throw new NumaScopeChangedException();
        Directory.CreateDirectory(Notes);
        // Always choose the computed directory. Never follow a previous path stored in a selection file.
        return new FolderVaultStorage(_ => Task.FromResult<string?>(Notes), Path.Combine(Root, "folder.json"));
    }
}

internal sealed class NumaScopeChangedException : IOException { }
