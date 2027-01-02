using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Ecosystem.Identity.Client;

/// <summary>Endpoints and client identity of the issuer. Public client: no secret, PKCE required.</summary>
public sealed record IssuerEndpoints(Uri Authorization, Uri Token, Uri Revocation, string ClientId, Uri RedirectUri, string Scope = "openid offline_access");

/// <summary>Where the refresh token lives between runs. The platform supplies secure storage (keystore, DPAPI...); the default keeps it in memory.</summary>
public interface IRefreshTokenStore
{
    string? Load();
    void Save(string? refreshToken);
}

public sealed class MemoryRefreshTokenStore : IRefreshTokenStore
{
    private string? _value;
    public string? Load() => _value;
    public void Save(string? refreshToken) => _value = refreshToken;
}

/// <summary>One authorization request: the browser goes to <see cref="Url"/>; the redirect brings back code and state.</summary>
public sealed record AuthorizationRequest(Uri Url, string State, string CodeVerifier);

public enum SessionState { SignedOut, SignedIn, Ended }

/// <summary>
/// One account session on one client. Login is authorization code + PKCE (S256); access tokens are short and renewed with the
/// refresh token, which rotates (the new one replaces the old in the store). Concurrent callers share one renewal. An issuer
/// answer of invalid_grant ends the session (revoked, expired or reuse detected): the client must sign in again, it never
/// keeps using a token the issuer refused. Sign out revokes the refresh token at the issuer (RFC 7009) and clears the store.
/// Tokens are never logged or echoed in errors.
/// </summary>
public sealed class AccountSession(HttpClient http, IssuerEndpoints endpoints, IRefreshTokenStore store, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _accessExpires;

    /// <summary>Renew when the access token has less than this left.</summary>
    public TimeSpan RenewBefore { get; init; } = TimeSpan.FromSeconds(60);

    public SessionState State { get; private set; } = store.Load() is null ? SessionState.SignedOut : SessionState.SignedIn;

    public AuthorizationRequest BeginLogin()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var query = string.Join("&", new[]
        {
            ("response_type", "code"), ("client_id", endpoints.ClientId), ("redirect_uri", endpoints.RedirectUri.ToString()),
            ("scope", endpoints.Scope), ("state", state), ("code_challenge", challenge), ("code_challenge_method", "S256"),
        }.Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2)));
        return new AuthorizationRequest(new Uri(endpoints.Authorization + "?" + query), state, verifier);
    }

    /// <summary>Completes the login from the redirect. Refused (and nothing stored) when the state does not match or the redirect carries an error.</summary>
    public async Task CompleteLoginAsync(AuthorizationRequest request, Uri redirect, CancellationToken ct)
    {
        var q = ParseQuery(redirect.Query);
        if (!q.TryGetValue("state", out var state) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(state), Encoding.ASCII.GetBytes(request.State)))
            throw new SessionException("state_mismatch");
        if (q.TryGetValue("error", out var error)) throw new SessionException(error);
        if (!q.TryGetValue("code", out var code) || code.Length == 0) throw new SessionException("no_code");
        var tokens = await TokenRequestAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = endpoints.RedirectUri.ToString(),
            ["client_id"] = endpoints.ClientId, ["code_verifier"] = request.CodeVerifier,
        }, ct) ?? throw new SessionException("invalid_grant");
        Accept(tokens);
    }

    /// <summary>A valid access token, renewed if needed; null when the session is signed out or was ended by the issuer.</summary>
    public Task<string?> GetAccessTokenAsync(CancellationToken ct) => AcquireAsync(null, ct);

    /// <summary>After a 401, replace only the rejected bearer. A delayed 401 must not
    /// discard a newer token. The caller still has to recheck the resource and binding.</summary>
    public Task<string?> RenewAfterUnauthorizedAsync(string rejectedAccessToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rejectedAccessToken);
        return AcquireAsync(rejectedAccessToken, ct);
    }

    private async Task<string?> AcquireAsync(string? rejected, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (State != SessionState.SignedIn) return null;
            ct.ThrowIfCancellationRequested();
            if (rejected is not null && rejected == _accessToken) Invalidate();
            if (Fresh()) return _accessToken;
            var refresh = store.Load();
            if (refresh is null) { State = State == SessionState.Ended ? SessionState.Ended : SessionState.SignedOut; return null; }
            // The issuer consumes a single-use refresh at dispatch. A cancelled
            // screen must not discard its replacement. Keep the HTTP timeout and
            // serialize sign-out until the rotation is safely in the native store.
            ct.ThrowIfCancellationRequested();
            var tokens = await TokenRequestAsync(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = endpoints.ClientId,
            }, CancellationToken.None);
            if (tokens is null) { End(); return null; }
            Accept(tokens);
            ct.ThrowIfCancellationRequested();
            return _accessToken;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Forces the next call to renew (for example after the resource server answered 401).</summary>
    public void Invalidate() { _accessToken = null; _accessExpires = default; }

    public async Task SignOutAsync(CancellationToken ct)
    {
        // Local logout is not conditional on connectivity or the caller's remote cancellation.
        await _gate.WaitAsync();
        try
        {
            string? refresh;
            Invalidate();
            State = SessionState.SignedOut;
            try { refresh = store.Load(); }
            finally { store.Save(null); }
            if (refresh is null) return;
            using var body = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refresh, ["token_type_hint"] = "refresh_token", ["client_id"] = endpoints.ClientId });
            try
            {
                using var response = await http.PostAsync(endpoints.Revocation, body, ct);
                if (!response.IsSuccessStatusCode) throw new SessionException("remote_revocation_unconfirmed");
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            { throw new SessionException("remote_revocation_unconfirmed"); }
        }
        finally { _gate.Release(); }
    }

    private bool Fresh() => _accessToken is not null && _clock.GetUtcNow() < _accessExpires - RenewBefore;

    private void Accept(TokenResponse t)
    {
        if (string.IsNullOrEmpty(t.AccessToken) || !string.Equals(t.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase) || t.ExpiresIn <= 0)
            throw new SessionException("bad_token_response");
        var expires = _clock.GetUtcNow().AddSeconds(t.ExpiresIn);
        try
        {
            if (!string.IsNullOrEmpty(t.RefreshToken)) store.Save(t.RefreshToken);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Invalidate();
            State = SessionState.Ended;
            try { store.Save(null); }
            catch (Exception cleanup) when (cleanup is not OutOfMemoryException)
            { throw new SessionException("local_session_clear_failed"); }
            throw new SessionException("local_session_write_failed");
        }
        _accessToken = t.AccessToken;
        _accessExpires = expires;
        State = SessionState.SignedIn;
    }

    private void End()
    {
        Invalidate();
        State = SessionState.Ended;
        store.Save(null);
    }

    /// <summary>The token answer, or null only on invalid_grant. A client configuration error does not revoke a user grant.</summary>
    private async Task<TokenResponse?> TokenRequestAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var body = new FormUrlEncodedContent(form);
        using var response = await http.PostAsync(endpoints.Token, body, ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            var err = await response.Content.ReadFromJsonAsync<TokenError>(ct);
            if (err?.Error is "invalid_grant") return null;
            throw new SessionException(err?.Error ?? "token_error");
        }
        if (!response.IsSuccessStatusCode) throw new SessionException("issuer_unavailable");
        return await response.Content.ReadFromJsonAsync<TokenResponse>(ct) ?? throw new SessionException("bad_token_response");
    }

    private static Dictionary<string, string> ParseQuery(string query) =>
        query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .GroupBy(p => Uri.UnescapeDataString(p[0]))
            .ToDictionary(g => g.Key, g => g.Count() == 1 && g.First().Length == 2 ? Uri.UnescapeDataString(g.First()[1].Replace('+', ' ')) : "");

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("token_type")] string? TokenType,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken);

    private sealed record TokenError([property: JsonPropertyName("error")] string? Error);
}

/// <summary>A login or renewal failure. The message is an OAuth error code, never a token.</summary>
public sealed class SessionException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
