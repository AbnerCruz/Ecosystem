using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Institution.Core.Execution;

/// <summary>Non-secret connector settings (secrets stay in the SecretStore, referenced by name).</summary>
public sealed record GitHubConfig(string ApiUrl, string AppId, string InstallationId, string KeySecret, string GitHost, bool AllowLocalRemotes)
{
    public static GitHubConfig? From(JsonObject? o) => o == null ? null : new(
        o["api_url"]?.ToString() ?? "https://api.github.com", o["app_id"]?.ToString() ?? "", o["installation_id"]?.ToString() ?? "",
        o["key_secret"]?.ToString() ?? "github-app-key", o["git_host"]?.ToString() ?? "github.com", o["allow_local_remotes"]?.GetValue<bool>() ?? false);
}

/// <summary>A short-lived installation token. Lives only in memory, only inside one server-side operation.</summary>
public sealed class InstallationToken(string value, DateTimeOffset expires, JsonObject? permissions)
{
    internal string Value { get; } = value;
    public DateTimeOffset Expires { get; } = expires;
    public JsonObject? Permissions { get; } = permissions;
    public override string ToString() => "[installation-token]";
}

/// <summary>
/// GitHub App client. The app's private key is read from the SecretStore only to sign a 9-minute JWT; the JWT is used only to
/// mint installation tokens narrowed to one repository and the minimum permissions. Nothing here is ever handed to an agent or sandbox.
/// </summary>
public sealed class GitHubClient(GitHubConfig cfg, SecretStore secrets, IClock clock, Func<HttpMessageHandler>? handlerFactory)
{
    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private HttpClient Http()
    {
        var u = new Uri(cfg.ApiUrl);
        if (handlerFactory == null && u.Scheme != "https") throw new DomainException("github_config", "The GitHub API address must use https", 400);
        return Egress.CreateClient(handlerFactory);
    }

    public string CreateJwt()
    {
        var pem = secrets.Get(cfg.KeySecret) ?? throw new DomainException("credentials_missing", $"GitHub App key secret '{cfg.KeySecret}' is not set", 503);
        using var rsa = RSA.Create();
        try { rsa.ImportFromPem(pem); } catch { throw new DomainException("github_config", "GitHub App key is not a valid PEM private key", 503); }
        var now = clock.Now.ToUnixTimeSeconds();
        var h = B64(Encoding.UTF8.GetBytes("""{"alg":"RS256","typ":"JWT"}"""));
        var p = B64(Encoding.UTF8.GetBytes(new JsonObject { ["iat"] = now - 60, ["exp"] = now + 540, ["iss"] = cfg.AppId }.ToJsonString()));
        var sig = rsa.SignData(Encoding.ASCII.GetBytes(h + "." + p), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return h + "." + p + "." + B64(sig);
    }

    public async Task<JsonNode?> SendAsync(HttpMethod m, string path, string bearer, JsonObject? body, CancellationToken ct, params string[] scrub)
    {
        using var http = Http();
        using var req = new HttpRequestMessage(m, new Uri(new Uri(cfg.ApiUrl.TrimEnd('/') + "/"), path.TrimStart('/')));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        req.Headers.UserAgent.ParseAdd("InstitutionPlatform/0.1");
        if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var resp = await http.SendAsync(req, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var msg = Scrub(text.Length > 300 ? text[..300] : text, scrub.Append(bearer).ToArray());
            throw new DomainException("github_error", $"GitHub answered {(int)resp.StatusCode}: {msg}", (int)resp.StatusCode is 404 or 403 or 422 or 401 ? (int)resp.StatusCode : 502);
        }
        return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
    }

    /// <summary>Mints a token narrowed to the given repositories (names) and permissions. repos == null: installation-wide (only for repo creation).</summary>
    public InstallationToken Mint(string[]? repoNames, params (string perm, string level)[] permissions)
    {
        var jwt = CreateJwt();
        var body = new JsonObject { ["permissions"] = new JsonObject(permissions.Select(p => KeyValuePair.Create(p.perm, (JsonNode?)p.level))) };
        if (repoNames != null) body["repositories"] = new JsonArray(repoNames.Select(n => (JsonNode)n).ToArray());
        var r = SendAsync(HttpMethod.Post, $"app/installations/{cfg.InstallationId}/access_tokens", jwt, body, CancellationToken.None, jwt).GetAwaiter().GetResult() as JsonObject
            ?? throw new DomainException("github_error", "Empty token answer", 502);
        return new InstallationToken(r["token"]?.ToString() ?? throw new DomainException("github_error", "No token in answer", 502),
            DateTimeOffset.TryParse(r["expires_at"]?.ToString(), out var e) ? e : clock.Now.AddMinutes(55), r["permissions"] as JsonObject);
    }

    public JsonNode? Api(InstallationToken t, HttpMethod m, string path, JsonObject? body = null)
        => SendAsync(m, path, t.Value, body, CancellationToken.None).GetAwaiter().GetResult();

    public static string Scrub(string text, params string[] values)
    {
        foreach (var v in values) if (!string.IsNullOrEmpty(v) && v.Length >= 6) text = text.Replace(v, "[redacted]").Replace(Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + v)), "[redacted]");
        return text;
    }

    // ---------------- git (server side only) ----------------
    public sealed record GitResult(int Exit, string Out, string Err);

    public static GitResult Git(string dir, string home, InstallationToken? token, string remoteUrl, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        foreach (var a in new[] { "-c", "core.hooksPath=/dev/null", "-c", "protocol.ext.allow=never", "-c", "core.fsmonitor=false", "-c", "credential.helper=" }) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["HOME"] = home; psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1"; psi.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null"; psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        // The token travels in the process environment only (never argv, never .git/config, never a remote URL).
        if (token != null && remoteUrl.StartsWith("https://"))
        {
            psi.Environment["GIT_CONFIG_COUNT"] = "1"; psi.Environment["GIT_CONFIG_KEY_0"] = "http.extraheader";
            psi.Environment["GIT_CONFIG_VALUE_0"] = "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token.Value));
        }
        using var p = Process.Start(psi)!;
        p.StandardInput.Close();
        var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(120_000)) { try { p.Kill(true); } catch { } throw new DomainException("git_timeout", "git timed out", 504); }
        var tv = token?.Value ?? "";
        var so = Scrub(o.GetAwaiter().GetResult(), tv); var se = Scrub(e.GetAwaiter().GetResult(), tv);
        return new GitResult(p.ExitCode, so.Length > 20000 ? so[..20000] : so, se.Length > 4000 ? se[..4000] : se);
    }
}
