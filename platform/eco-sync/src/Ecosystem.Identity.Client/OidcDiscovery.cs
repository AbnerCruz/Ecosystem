using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Ecosystem.Identity.Client;

/// <summary>
/// OpenID Connect discovery (<c>/.well-known/openid-configuration</c>) for the configured issuer. The document must name
/// exactly that issuer (OIDC Discovery §4.3), every endpoint must be https (http only on loopback, for the laboratory), and
/// the issuer must advertise PKCE S256. Anything else is refused: the client never follows an issuer it was not configured for.
/// </summary>
public static class OidcDiscovery
{
    public sealed record Document(Uri Issuer, Uri Authorization, Uri Token, Uri? Revocation, Uri JwksUri);

    public static async Task<Document> FetchAsync(HttpClient http, Uri issuer, CancellationToken ct)
    {
        RequireSafe(issuer, "issuer");
        var url = new Uri(issuer.ToString().TrimEnd('/') + "/.well-known/openid-configuration");
        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode) throw new SessionException("discovery_unavailable");
        var d = await response.Content.ReadFromJsonAsync<Raw>(ct) ?? throw new SessionException("discovery_invalid");
        if (d.Issuer != issuer.ToString().TrimEnd('/') && d.Issuer != issuer.ToString()) throw new SessionException("discovery_issuer_mismatch");
        if (d.CodeChallengeMethods is null || !d.CodeChallengeMethods.Contains("S256")) throw new SessionException("discovery_no_pkce");
        var doc = new Document(issuer, Parse(d.AuthorizationEndpoint, "authorization_endpoint"), Parse(d.TokenEndpoint, "token_endpoint"),
            d.RevocationEndpoint is null ? null : Parse(d.RevocationEndpoint, "revocation_endpoint"), Parse(d.JwksUri, "jwks_uri"));
        return doc;
    }

    /// <summary>Client endpoints for a public client. Without a revocation endpoint, sign-out can only forget the tokens locally.</summary>
    public static IssuerEndpoints ToEndpoints(this Document d, string clientId, Uri redirectUri, string scope = "openid offline_access") =>
        new(d.Authorization, d.Token, d.Revocation ?? throw new SessionException("discovery_no_revocation"), clientId, redirectUri, scope);

    private static Uri Parse(string? value, string name)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var u)) throw new SessionException("discovery_invalid_" + name);
        RequireSafe(u, name);
        return u;
    }

    private static void RequireSafe(Uri u, string name)
    {
        if (u.Scheme == Uri.UriSchemeHttps) return;
        if (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback) return;   // laboratory on this machine only
        throw new SessionException("insecure_" + name);
    }

    private sealed record Raw(
        [property: JsonPropertyName("issuer")] string? Issuer,
        [property: JsonPropertyName("authorization_endpoint")] string? AuthorizationEndpoint,
        [property: JsonPropertyName("token_endpoint")] string? TokenEndpoint,
        [property: JsonPropertyName("revocation_endpoint")] string? RevocationEndpoint,
        [property: JsonPropertyName("jwks_uri")] string? JwksUri,
        [property: JsonPropertyName("code_challenge_methods_supported")] string[]? CodeChallengeMethods);
}
