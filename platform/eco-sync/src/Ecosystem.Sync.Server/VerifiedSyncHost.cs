using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Server;

/// <summary>
/// Explicit, loopback-only P10/P12 composition. The trusted caller owns a private root per service
/// instance. No request, token claim or ambient setting supplies an issuer, key, client or database.
/// The production entry point remains disabled pending DEC-0074.
/// </summary>
public static partial class VerifiedSyncHost
{
    // Grants, revocations and authors are keyed by subject, which is local to an issuer.
    // Derive both paths from the same trusted namespace. Key rotation does not move that namespace.
    public static string AuthorizationPath(string instanceRoot, string issuer, string audience) =>
        Path.Combine(DirectoryFor(instanceRoot, issuer, audience), "authorization.db");

    public static string HistoryPath(string instanceRoot, string issuer, string audience) =>
        Path.Combine(DirectoryFor(instanceRoot, issuer, audience), "history.db");

    private static string DirectoryFor(string instanceRoot, string issuer, string audience)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        if (!Path.IsPathFullyQualified(instanceRoot)) throw new ArgumentException("Expected a private absolute directory.", nameof(instanceRoot));
        var identity = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new[] { issuer, audience });
        return Path.Combine(Path.GetFullPath(instanceRoot), Convert.ToHexString(SHA256.HashData(identity)));
    }

    public static WebApplication CreateLaboratory(string instanceRoot, string issuer, string audience,
        IEnumerable<RsaSecurityKey> publicKeys, IEnumerable<string> clients)
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ECO_SYNC_DEV_TOKENS")))
            throw new InvalidOperationException("Static development tokens cannot accompany verified identity.");
        ArgumentNullException.ThrowIfNull(publicKeys);
        ArgumentNullException.ThrowIfNull(clients);
        var path = AuthorizationPath(instanceRoot, issuer, audience);
        if (!File.Exists(path)) throw new InvalidOperationException("Authorization must be provisioned before startup.");
        var authority = SqliteAuthorization.OpenExisting(path);
        var resolver = new EcoAccessTokenResolver(issuer, audience, publicKeys, clients, authority, authority);
        // Reuse the guarded laboratory builder, including Kestrel configuration isolation.
        return EcoSyncServer.CreateLaboratory(new EcoSyncOptions
        {
            DatabasePath = HistoryPath(instanceRoot, issuer, audience), RequireExistingHistory = true
        }, resolver);
    }
}
