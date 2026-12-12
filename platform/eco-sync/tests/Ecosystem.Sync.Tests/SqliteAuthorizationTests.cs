using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// P12 (#1113): space grants and revocations survive a restart, the first owner provisions a space and nobody else can take it
/// over, and the real server executable runs with OIDC + the durable authorization file. Synthetic keys only (DEC-0074 open).
/// </summary>
public sealed class SqliteAuthorizationTests
{
    private const string Issuer = "https://id.lab.invalid/realms/eco", Audience = "eco-sync";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string TempDb(string name) => Path.Combine(Directory.CreateTempSubdirectory("eco-sync-authz-").FullName, name);

    [Fact]
    public void GrantsAndRevocations_SurviveARestart()
    {
        var db = TempDb("authz.db");
        var a = new SqliteAuthorization(db);
        a.Grant("conta-a", "space-a", SpaceAccess.ReadWrite, "conta-a");
        a.Grant("conta-b", "space-a", SpaceAccess.Read, "conta-a");
        a.RevokeSession("s-perdido");
        a.RevokeToken("jti-vazado");
        a.RevokeSubject("conta-z");

        var again = new SqliteAuthorization(db);                                    // a new process opening the same file
        Assert.Equal(SpaceAccess.ReadWrite, again.For("conta-a")["space-a"]);
        Assert.Equal(SpaceAccess.Read, again.For("conta-b")["space-a"]);
        Assert.Empty(again.For("conta-c"));
        Assert.True(again.IsRevoked("conta-a", "s-perdido", null));
        Assert.True(again.IsRevoked("conta-a", null, "jti-vazado"));
        Assert.True(again.IsRevoked("conta-z", null, null));
        Assert.False(again.IsRevoked("conta-a", "s-ok", "jti-ok"));
        Assert.False(again.IsRevoked("conta-a", null, null));
    }

    [Fact]
    public void AChangeByTheOperatorProcess_IsSeenByTheRunningServer_WithoutRestart()
    {
        var db = TempDb("authz.db");
        var server = new SqliteAuthorization(db);
        var operatorTool = new SqliteAuthorization(db);
        Assert.Empty(server.For("conta-b"));
        operatorTool.Grant("conta-b", "space-a", SpaceAccess.Read, "conta-a");
        Assert.Equal(SpaceAccess.Read, server.For("conta-b")["space-a"]);
        Assert.True(operatorTool.Revoke("conta-b", "space-a"));
        Assert.Empty(server.For("conta-b"));
        operatorTool.RevokeSession("s1");
        Assert.True(server.IsRevoked("conta-a", "s1", null));
    }

    [Fact]
    public void TheFirstOwnerProvisionsTheSpace_ASecondAccountCannotTakeItOver()
    {
        var a = new SqliteAuthorization(TempDb("authz.db"));
        Assert.True(a.Provision("conta-a", "space-a"));
        Assert.Equal(SpaceAccess.ReadWrite, a.For("conta-a")["space-a"]);
        Assert.False(a.Provision("conta-b", "space-a"));                           // taken: no grant for B
        Assert.Empty(a.For("conta-b"));
        Assert.False(a.Provision("conta-a", "space-a"));                           // idempotent for nobody: already exists
        Assert.True(a.Provision("conta-b", "space-b"));
        Assert.Equal(SpaceAccess.ReadWrite, a.For("conta-b")["space-b"]);
    }

    [Fact]
    public void ChangingAccess_ReplacesIt_AndBadInputIsRefused()
    {
        var a = new SqliteAuthorization(TempDb("authz.db"));
        a.Grant("conta-b", "space-a", SpaceAccess.ReadWrite, "conta-a");
        a.Grant("conta-b", "space-a", SpaceAccess.Read, "conta-a");
        Assert.Equal(SpaceAccess.Read, a.For("conta-b")["space-a"]);
        Assert.Single(a.For("conta-b"));
        Assert.Throws<ArgumentException>(() => a.Grant("conta-b", "espaço com espaço", SpaceAccess.Read, "conta-a"));
        Assert.Throws<ArgumentException>(() => a.Grant("", "space-a", SpaceAccess.Read, "conta-a"));
        Assert.Throws<ArgumentException>(() => a.Provision("conta-b", new string('x', 65)));
        Assert.Throws<ArgumentException>(() => a.RevokeSession(""));
        Assert.False(a.Revoke("conta-nada", "space-a"));
    }

    [Fact]
    public void TheOperatorCommand_ProvisionsGrantsShowsAndRefuses()
    {
        var a = new SqliteAuthorization(TempDb("authz.db"));
        int Run(params string[] args) => AuthzCommand.Run(a, args, TextWriter.Null, TextWriter.Null);
        Assert.Equal(0, Run("provision", "conta-a", "space-a"));
        Assert.Equal(1, Run("provision", "conta-b", "space-a"));
        Assert.Equal(0, Run("grant", "conta-b", "space-a", "r", "conta-a"));
        var shown = new StringWriter();
        Assert.Equal(0, AuthzCommand.Run(a, ["show", "conta-b"], shown, TextWriter.Null));
        Assert.Equal("space-a r", shown.ToString().Trim());
        Assert.Equal(0, Run("revoke", "conta-b", "space-a"));
        Assert.Equal(1, Run("revoke", "conta-b", "space-a"));
        Assert.Equal(0, Run("revoke-session", "s1"));
        Assert.True(a.IsRevoked("x", "s1", null));
        Assert.Equal(64, Run("grant", "conta-b", "space-a", "admin", "conta-a"));
        Assert.Equal(64, Run());
        Assert.Equal(1, Run("grant", "conta-b", "espaço inválido", "r", "conta-a"));
    }

    // ---------- the real executable, OIDC mode ----------

    private static string Jwks(RsaSecurityKey key)
    {
        var p = key.Rsa.ExportParameters(false);
        return new JsonObject
        {
            ["keys"] = new JsonArray(new JsonObject
            {
                ["kty"] = "RSA", ["use"] = "sig", ["alg"] = "RS256", ["kid"] = key.KeyId,
                ["n"] = Base64UrlEncoder.Encode(p.Modulus), ["e"] = Base64UrlEncoder.Encode(p.Exponent),
            }),
        }.ToJsonString();
    }

    private static string Token(RsaSecurityKey key, string sub, string sid)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Audience, IssuedAt = now, NotBefore = now.AddMinutes(-1), Expires = now.AddMinutes(5),
            Claims = new Dictionary<string, object> { ["sub"] = sub, ["sid"] = sid, ["jti"] = Guid.NewGuid().ToString("N") },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
    }

    private sealed class OidcServer(string dir) : IDisposable
    {
        private Process? _p;
        public int Port { get; } = FreePort();
        public string Errors { get; private set; } = "";
        private static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }

        public Process Launch(IDictionary<string, string> env)
        {
            var exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Ecosystem.Sync.Server.exe" : "Ecosystem.Sync.Server");
            var psi = new ProcessStartInfo(exe) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
            psi.Environment.Remove("ECO_SYNC_DEV_TOKENS");
            psi.Environment["ECO_SYNC_DB"] = Path.Combine(dir, "eco-sync.db");
            psi.Environment["ECO_SYNC_AUTHZ_DB"] = Path.Combine(dir, "authz.db");
            psi.Environment["ECO_SYNC_URL"] = $"http://127.0.0.1:{Port}";
            foreach (var (k, v) in env) psi.Environment[k] = v;
            _p = Process.Start(psi)!;
            _p.OutputDataReceived += (_, _) => { };
            _p.ErrorDataReceived += (_, e) => { if (e.Data is not null) Errors += e.Data + "\n"; };
            _p.BeginOutputReadLine(); _p.BeginErrorReadLine();
            return _p;
        }

        public async Task UpAsync()
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{Port}/"), Timeout = TimeSpan.FromSeconds(2) };
            for (var i = 0; i < 200; i++)
            {
                if (_p!.HasExited) throw new InvalidOperationException($"servidor terminou ({_p.ExitCode}): {Errors}");
                try { if ((await http.GetAsync("eco-sync/v1/info", Ct)).IsSuccessStatusCode) return; } catch (HttpRequestException) { } catch (TaskCanceledException) { }
                await Task.Delay(50, Ct);
            }
            throw new TimeoutException("servidor não subiu");
        }

        public void Kill() { if (_p is { HasExited: false }) { _p.Kill(entireProcessTree: true); _p.WaitForExit(); } _p = null; }
        public void Dispose() => Kill();
    }

    [Fact]
    public async Task TheExecutable_RefusesHalfAnOidcConfiguration()
    {
        var dir = Directory.CreateTempSubdirectory("eco-sync-authz-").FullName;
        using var s = new OidcServer(dir);
        var p = s.Launch(new Dictionary<string, string> { ["ECO_SYNC_OIDC_ISSUER"] = Issuer });
        await p.WaitForExitAsync(Ct);
        Assert.Equal(2, p.ExitCode);
    }

    [Fact]
    public async Task TheExecutable_WithOidc_UsesTheDurableGrants_AcrossARestart()
    {
        var dir = Directory.CreateTempSubdirectory("eco-sync-authz-").FullName;
        var key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k1" };
        var jwks = Path.Combine(dir, "jwks.json");
        await File.WriteAllTextAsync(jwks, Jwks(key), Ct);
        var env = new Dictionary<string, string> { ["ECO_SYNC_OIDC_ISSUER"] = Issuer, ["ECO_SYNC_OIDC_AUDIENCE"] = Audience, ["ECO_SYNC_OIDC_JWKS_FILE"] = jwks };

        var operatorTool = new SqliteAuthorization(Path.Combine(dir, "authz.db"));
        Assert.Equal(0, AuthzCommand.Run(operatorTool, ["provision", "conta-a", "space-a"], TextWriter.Null, TextWriter.Null));

        using var s = new OidcServer(dir);
        s.Launch(env);
        await s.UpAsync();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{s.Port}/"), Timeout = TimeSpan.FromSeconds(30) };
        var a = Token(key, "conta-a", "s-a");
        var b = Token(key, "conta-b", "s-b");

        var (st, j) = await W.Push(http, a, "space-a", W.Put("op1", "n1", "da conta A", null));
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Equal("conta-a", (string)j!["receipt"]!["author"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, b, "space-a")).Status);

        operatorTool.Grant("conta-b", "space-a", SpaceAccess.Read, "conta-a");          // from another process, live
        Assert.Equal(HttpStatusCode.OK, (await W.Pull(http, b, "space-a")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await W.Push(http, b, "space-a", W.Put("op2", "n2", "da conta B", null))).Status);

        s.Kill();                                                                         // restart: nothing lives only in memory
        s.Launch(env);
        await s.UpAsync();
        var (sp, page) = await W.Pull(http, b, "space-a");
        Assert.Equal(HttpStatusCode.OK, sp);
        Assert.Single(page!["deltas"]!.AsArray());

        operatorTool.RevokeSession("s-a");
        Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, a, "space-a")).Status);
        Assert.Equal(HttpStatusCode.OK, (await W.Pull(http, Token(key, "conta-a", "s-a2"), "space-a")).Status);   // other session still fine
        Assert.True(operatorTool.Revoke("conta-b", "space-a"));
        Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, b, "space-a")).Status);
    }
}
