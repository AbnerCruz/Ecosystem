using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// P12 (#1113): space grants and revocations survive a restart, ownership is its own durable record (the first owner of a NEW space; preexisting history only by explicit operator
/// assignment), and the OIDC resolver composed with the durable store keeps working across a restart (library level, not wired in the executable). Synthetic keys only (DEC-0074 open).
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

    private sealed class History(params string[] spacesWithData) : ISpaceHistory
    {
        public bool? HasHistory(string space) => spacesWithData.Contains(space);
        public IReadOnlyList<string>? Spaces() => spacesWithData;
    }

    private sealed class UnreadableHistory : ISpaceHistory
    {
        public bool? HasHistory(string space) => null;
        public IReadOnlyList<string>? Spaces() => null;
    }

    private static readonly ISpaceHistory NoHistory = new History();

    [Fact]
    public void TheFirstOwnerProvisionsANewSpace_ASecondAccountCannotTakeItOver()
    {
        var a = new SqliteAuthorization(TempDb("authz.db"));
        Assert.Equal(ProvisionResult.Created, a.Provision("conta-a", "space-a", NoHistory));
        Assert.Equal("conta-a", a.OwnerOf("space-a"));
        Assert.Equal(SpaceAccess.ReadWrite, a.For("conta-a")["space-a"]);
        Assert.Equal(ProvisionResult.AlreadyOwned, a.Provision("conta-b", "space-a", NoHistory));
        Assert.Empty(a.For("conta-b"));
        Assert.False(a.AssignOwner("conta-b", "space-a", "operador"));            // an owner is never replaced
        Assert.Equal("conta-a", a.OwnerOf("space-a"));
    }

    [Fact]
    public void Ownership_IsItsOwnRecord_GrantChangesNeverRemoveIt_AndItSurvivesARestart()
    {
        var db = TempDb("authz.db");
        var a = new SqliteAuthorization(db);
        Assert.Equal(ProvisionResult.Created, a.Provision("conta-a", "space-a", NoHistory));
        a.Grant("conta-a", "space-a", SpaceAccess.Read, "conta-a");                // a weaker grant does not downgrade the owner
        Assert.Equal(SpaceAccess.ReadWrite, a.For("conta-a")["space-a"]);
        Assert.True(a.Revoke("conta-a", "space-a"));                                // removes the grant row only
        Assert.Equal(SpaceAccess.ReadWrite, a.For("conta-a")["space-a"]);
        Assert.False(a.Revoke("conta-a", "space-a"));                               // nothing more to revoke: ownership is not a grant
        a.Grant("conta-b", "space-a", SpaceAccess.Read, "conta-a");

        var again = new SqliteAuthorization(db);                                      // restart
        Assert.Equal("conta-a", again.OwnerOf("space-a"));
        Assert.Equal(SpaceAccess.ReadWrite, again.For("conta-a")["space-a"]);
        Assert.Equal(SpaceAccess.Read, again.For("conta-b")["space-a"]);
        Assert.Equal(ProvisionResult.AlreadyOwned, again.Provision("conta-b", "space-a", NoHistory));
    }

    [Fact]
    public void PreexistingHistoryWithoutOwner_IsNotGivenToWhoeverAsksFirst_OnlyToAnExplicitOperatorAssignment()
    {
        var a = new SqliteAuthorization(TempDb("authz.db"));
        var history = new History("space-antigo");
        Assert.Equal(ProvisionResult.HistoryWithoutOwner, a.Provision("conta-a", "space-antigo", history));
        Assert.Equal(ProvisionResult.HistoryWithoutOwner, a.Provision("conta-b", "space-antigo", history));
        Assert.Null(a.OwnerOf("space-antigo"));
        Assert.Empty(a.For("conta-a"));
        Assert.True(a.AssignOwner("conta-b", "space-antigo", "operador"));
        Assert.Equal("conta-b", a.OwnerOf("space-antigo"));
        Assert.Equal(SpaceAccess.ReadWrite, a.For("conta-b")["space-antigo"]);
        Assert.Equal(ProvisionResult.AlreadyOwned, a.Provision("conta-a", "space-antigo", history));
    }

    [Fact]
    public async Task TheSyncDatabaseProbe_SeesRealHistory()
    {
        var dir = Directory.CreateTempSubdirectory("eco-sync-authz-").FullName;
        var syncDb = Path.Combine(dir, "eco-sync.db");
        Assert.Null(new SyncDatabaseHistory(syncDb).HasHistory("space-a"));           // no file: unknown, not empty
        Assert.Null(new SyncDatabaseHistory(syncDb).Spaces());
        var key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k1" };
        var authz = new SqliteAuthorization(Path.Combine(dir, "authz.db"));
        authz.Grant("conta-x", "space-a", SpaceAccess.ReadWrite, "laboratorio");       // history written before any owner existed
        var port = FreePort();
        var app = await StartAsync(dir, port, key);
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(30) };
            Assert.Equal(HttpStatusCode.OK, (await W.Push(http, Token(key, "conta-x", "s"), "space-a", W.Put("op1", "n1", "antes do dono", null))).Status);
        }
        finally { await StopAsync(app); }
        var probe = new SyncDatabaseHistory(syncDb);
        Assert.True(probe.HasHistory("space-a"));
        Assert.False(probe.HasHistory("space-b"));
        Assert.Equal(ProvisionResult.HistoryWithoutOwner, authz.Provision("conta-y", "space-a", probe));
        Assert.Equal(new[] { "space-a" }, authz.Unowned(probe));                                 // after a restore: listed, closed to all
        Assert.Equal(ProvisionResult.Created, authz.Provision("conta-y", "space-b", probe));
        Assert.True(authz.AssignOwner("conta-x", "space-a", "operador"));
        Assert.Empty(authz.Unowned(probe)!);
        var foreign = Path.Combine(dir, "outro.db");                                     // a SQLite file without the sync schema
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + foreign)) { c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "CREATE TABLE x(a)"; cmd.ExecuteNonQuery(); }
        Assert.Null(new SyncDatabaseHistory(foreign).HasHistory("space-c"));
        Assert.Equal(ProvisionResult.HistoryUnknown, authz.Provision("conta-y", "space-c", new SyncDatabaseHistory(foreign)));
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    [Fact]
    public void UnknownHistory_IsNeverReadAsEmpty()
    {
        var a = new SqliteAuthorization(TempDb("authz.db"));
        Assert.Equal(ProvisionResult.HistoryUnknown, a.Provision("conta-a", "space-a", new UnreadableHistory()));
        Assert.Null(a.OwnerOf("space-a"));
        Assert.Empty(a.For("conta-a"));
        Assert.Null(a.Unowned(new UnreadableHistory()));
        Assert.Equal(1, AuthzCommand.Run(a, new UnreadableHistory(), ["provision", "conta-a", "space-a"], TextWriter.Null, TextWriter.Null));
        Assert.Equal(1, AuthzCommand.Run(a, new UnreadableHistory(), ["orphans"], TextWriter.Null, TextWriter.Null));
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
        Assert.Throws<ArgumentException>(() => a.Provision("conta-b", new string('x', 65), NoHistory));
        Assert.Throws<ArgumentException>(() => a.RevokeSession(""));
        Assert.False(a.Revoke("conta-nada", "space-a"));
    }

    [Fact]
    public void TheOperatorCommand_ProvisionsAssignsGrantsShowsAndRefuses()
    {
        var a = new SqliteAuthorization(TempDb("authz.db"));
        var history = new History("space-antigo");
        int Run(params string[] args) => AuthzCommand.Run(a, history, args, TextWriter.Null, TextWriter.Null);
        Assert.Equal(0, Run("provision", "conta-a", "space-a"));
        Assert.Equal(1, Run("provision", "conta-b", "space-a"));
        Assert.Equal(1, Run("provision", "conta-b", "space-antigo"));
        Assert.Equal(0, Run("assign-owner", "conta-b", "space-antigo", "operador"));
        Assert.Equal(1, Run("assign-owner", "conta-a", "space-antigo", "operador"));
        var owner = new StringWriter();
        Assert.Equal(0, AuthzCommand.Run(a, history, ["owner", "space-antigo"], owner, TextWriter.Null));
        Assert.Equal("conta-b", owner.ToString().Trim());
        Assert.Equal(0, Run("grant", "conta-b", "space-a", "r", "conta-a"));
        var shown = new StringWriter();
        Assert.Equal(0, AuthzCommand.Run(a, history, ["show", "conta-b"], shown, TextWriter.Null));
        Assert.Equal("space-a r\nspace-antigo rw", shown.ToString().Trim().ReplaceLineEndings("\n"));
        Assert.Equal(0, Run("revoke", "conta-b", "space-a"));
        Assert.Equal(1, Run("revoke", "conta-b", "space-a"));
        Assert.Equal(0, Run("revoke-session", "s1"));
        Assert.True(a.IsRevoked("x", "s1", null));
        Assert.Equal(64, Run("grant", "conta-b", "space-a", "admin", "conta-a"));
        Assert.Equal(64, Run());
        Assert.Equal(1, Run("grant", "conta-b", "espaço inválido", "r", "conta-a"));
    }

    [Fact]
    public void TheDevelopmentMode_RefusesToStart_OffLoopback_OrMixedWithOperationalSettings()
    {
        static string? None(string _) => null;
        Assert.Null(StartupGuard.DevModeProblem("http://127.0.0.1:5077", None));
        Assert.Null(StartupGuard.DevModeProblem("http://localhost:5077;http://[::1]:5078", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://0.0.0.0:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://*:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://+:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://192.168.0.10:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://127.0.0.1:5077;http://0.0.0.0:5078", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://127.0.0.1.lab.invalid:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://127.0.0.1:5077", k => k == "ECO_SYNC_OIDC_ISSUER" ? "https://id.lab.invalid" : null));
    }

    [Fact]
    public async Task TheExecutable_RefusesTheDevelopmentModeOffLoopback()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Ecosystem.Sync.Server.exe" : "Ecosystem.Sync.Server");
        var psi = new System.Diagnostics.ProcessStartInfo(exe) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        psi.Environment["ECO_SYNC_DB"] = TempDb("eco-sync.db");
        psi.Environment["ECO_SYNC_URL"] = "http://0.0.0.0:" + FreePort();
        psi.Environment["ECO_SYNC_DEV_TOKENS"] = "[{\"token\":\"t\",\"principal\":\"p\",\"spaces\":{\"space-a\":\"rw\"}}]";
        using var p = System.Diagnostics.Process.Start(psi)!;
        var stderr = p.StandardError.ReadToEndAsync(Ct);
        await p.WaitForExitAsync(Ct);
        Assert.Equal(2, p.ExitCode);
        Assert.Contains("loopback", await stderr);
    }

    private static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return port; }

    // ---------- the laboratory composition: OIDC resolver + durable grants, over HTTP, across a restart ----------
    // Library-level only: the executable does not wire OIDC until the P10 review and the P11 proof close.

    private static string Token(RsaSecurityKey key, string sub, string sid)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Audience, TokenType = "at+jwt", IssuedAt = now, NotBefore = now.AddMinutes(-1), Expires = now.AddMinutes(5),
            Claims = new Dictionary<string, object> { ["sub"] = sub, ["sid"] = sid, ["client_id"] = "numa-lab", ["jti"] = Guid.NewGuid().ToString("N") },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
    }

    private static async Task<WebApplication> StartAsync(string dir, int port, RsaSecurityKey key)
    {
        var authz = new SqliteAuthorization(Path.Combine(dir, "authz.db"));
        var publicOnly = new RsaSecurityKey(key.Rsa.ExportParameters(false)) { KeyId = key.KeyId };
        var resolver = new OidcAccessTokenResolver(new OidcResolverOptions { Issuer = Issuer, Audience = Audience, SigningKeys = [publicOnly] }, authz, authz);
        var app = EcoSyncServer.Create(new EcoSyncOptions { DatabasePath = Path.Combine(dir, "eco-sync.db"), Url = $"http://127.0.0.1:{port}" }, resolver);
        await app.StartAsync(Ct);
        return app;
    }

    private static async Task StopAsync(WebApplication app) { await app.StopAsync(Ct); await app.DisposeAsync(); }

    [Fact]
    public async Task OidcWithDurableGrants_SurvivesARestart_AndOperatorChangesApplyLive()
    {
        var dir = Directory.CreateTempSubdirectory("eco-sync-authz-").FullName;
        var key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k1" };
        var port = FreePort();
        var operatorTool = new SqliteAuthorization(Path.Combine(dir, "authz.db"));
        var history = new SyncDatabaseHistory(Path.Combine(dir, "eco-sync.db"));
        Assert.Equal(1, AuthzCommand.Run(operatorTool, history, ["provision", "conta-a", "space-a"], TextWriter.Null, TextWriter.Null));   // sync history not there yet: unknown
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(30) };
        var a = Token(key, "conta-a", "s-a");
        var b = Token(key, "conta-b", "s-b");

        var app = await StartAsync(dir, port, key);
        try
        {
            Assert.Equal(0, AuthzCommand.Run(operatorTool, history, ["provision", "conta-a", "space-a"], TextWriter.Null, TextWriter.Null));
            var (st, j) = await W.Push(http, a, "space-a", W.Put("op1", "n1", "da conta A", null));
            Assert.Equal(HttpStatusCode.OK, st);
            Assert.Equal("conta-a", (string)j!["receipt"]!["author"]!);
            Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, b, "space-a")).Status);
            operatorTool.Grant("conta-b", "space-a", SpaceAccess.Read, "conta-a");      // another instance of the store, live
            Assert.Equal(HttpStatusCode.OK, (await W.Pull(http, b, "space-a")).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await W.Push(http, b, "space-a", W.Put("op2", "n2", "da conta B", null))).Status);
        }
        finally { await StopAsync(app); }

        app = await StartAsync(dir, port, key);                                           // restart: nothing lived only in memory
        try
        {
            var (sp, page) = await W.Pull(http, b, "space-a");
            Assert.Equal(HttpStatusCode.OK, sp);
            Assert.Single(page!["deltas"]!.AsArray());
            operatorTool.RevokeSession("s-a");
            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, a, "space-a")).Status);
            Assert.Equal(HttpStatusCode.OK, (await W.Pull(http, Token(key, "conta-a", "s-a2"), "space-a")).Status);   // other session of A
            Assert.True(operatorTool.Revoke("conta-b", "space-a"));
            Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, b, "space-a")).Status);
        }
        finally
        {
            await StopAsync(app);
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
