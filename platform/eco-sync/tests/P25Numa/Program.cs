using System.Diagnostics;
using System.Text.Json.Nodes;
using Ecosystem.Identity.Client;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.JsonWebTokens;
using Urbe.Client;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

try { await Run(); }
catch (Exception ex)
{
    // Never emit callback URLs, request content, credentials or token material.
    Console.Error.WriteLine("FAIL " + ex.GetType().Name +
        (ex is CheckFailed ? " " + ex.Message : ""));
    Environment.ExitCode = 1;
}

static async Task Run()
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(80));
    var ct = timeout.Token;
    using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
    var issuer = new Uri("http://127.0.0.1:17610/realms/eco-lab");
    var discovery = await OidcDiscovery.FetchAsync(http, issuer, ct);
    var keys = OidcResolverOptions.KeysFromJwks(await http.GetStringAsync(discovery.JwksUri, ct));
    var endpoint = discovery.ToEndpoints("sync-lab", new Uri("http://127.0.0.1:17614/callback"), "openid");
    async Task<AccountSession> Login(string account)
    {
        var session = new AccountSession(http, endpoint, new MemoryRefreshTokenStore())
            { RenewBefore = TimeSpan.FromSeconds(2) };
        var request = session.BeginLogin();
        var info = new ProcessStartInfo("python3", "-B login.py " + account)
            { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        using var process = Process.Start(info)!;
        await process.StandardInput.WriteLineAsync(request.Url.AbsoluteUri);
        process.StandardInput.Close();
        var callback = await process.StandardOutput.ReadLineAsync(ct);
        await process.WaitForExitAsync(ct);
        Check(process.ExitCode == 0 && callback != null, "PKCE callback");
        await session.CompleteLoginAsync(request, new Uri(callback!), ct);
        return session;
    }
    var db = "authz.db";
    var grants = new SqliteAuthorization(db);
    var reader = SqliteAuthorization.OpenExisting(db);
    var options = new OidcResolverOptions { Issuer = issuer.AbsoluteUri, Audience = "eco-sync",
        SigningKeys = keys, ClockSkew = TimeSpan.Zero };
    var serverResolver = new OidcAccessTokenResolver(options, reader, reader);
    // Separate verifier for the test host. No access to service grants or denylist.
    var verifier = new OidcAccessTokenResolver(options, new InMemorySpaceGrants(), new InMemorySessionRevocations());
    async ValueTask<string?> Subject(string bearer, CancellationToken cancellation)
    {
        var principal = await verifier.ResolveAsync(bearer, cancellation);
        return principal != null && new JsonWebToken(bearer).TryGetPayloadValue<string>("client_id", out var id)
            && id == "sync-lab" ? principal.Id : null;
    }
    async Task<string> Identity(AccountSession session) =>
        await Subject((await session.GetAccessTokenAsync(ct))!, ct) ?? throw new CheckFailed("validated identity");
    var a = await Login("A");
    var b = await Login("B");
    var author = await Identity(a);
    var other = await Identity(b);
    Check(author != other, "separate accounts");
    Console.WriteLine("PASS two real PKCE logins, distinct subjects, strict eco-sync audience");
    const string space = "p25";
    grants.Grant(author, space, SpaceAccess.ReadWrite, "lab");
    grants.Grant(other, space, SpaceAccess.ReadWrite, "lab");
    await using var app = EcoSyncServer.Create(new EcoSyncOptions
        { DatabasePath = "sync.db", Url = "http://127.0.0.1:0" }, serverResolver);
    await app.StartAsync(ct);
    try
    {
        var url = new Uri(app.Urls.Single());
        var sync = new NumaSessionSync(issuer, url, space, author, Subject);
        var second = new NumaSessionSync(issuer, url, space, other, Subject);
        var absent = new NumaSessionSync(issuer, null, space, author, Subject);
        using (var table = SyncedTypedDataStore.Open("device"))
        {
            table.Commit([DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)]))]);
            Check((await absent.SyncAsync(table, a, ct)).Interrupted && table.PendingCount == 1, "no service");
            Check((await sync.SyncAsync(table, null, ct)).Interrupted && table.PendingCount == 1, "no session");
            var wrong = await sync.SyncAsync(table, b, ct);
            Check(wrong.Interrupted && wrong.Pushed == 0 && table.PendingCount == 1 &&
                !SyncedTypedDataStore.HasBoundSpace("device"), "wrong account before first binding");
            var initial = await sync.SyncAsync(table, a, ct);
            Check(!initial.Interrupted && initial.Pushed == 1 && table.PendingCount == 0, "first commit");
            await a.SignOutAsync(ct);
            table.Commit([DataOp.Insert("Item", new Dictionary<string, object?> { ["amount"] = 42.5 }, id: "local")]);
            Check((await sync.SyncAsync(table, a, ct)).Interrupted && table.PendingCount == 1, "signed out");
        }
        using var resumed = SyncedTypedDataStore.Open("device");
        var swapped = await second.SyncAsync(resumed, b, ct);
        Check(swapped.Interrupted && swapped.OtherSpace && resumed.PendingCount == 1, "account switch");
        Console.WriteLine("PASS no service/session, sign-out, persisted edit and refusal of a second authorized account");
        a = await Login("A");
        Check(await Identity(a) == author && grants.Revoke(author, space), "same account");
        var denied = await sync.SyncAsync(resumed, a, ct);
        Check(denied.Interrupted && denied.Error?.Contains("404") == true && denied.Pushed == 0 &&
            resumed.PendingCount == 1, "revoked grant");
        using var observer = SyncedTypedDataStore.Open("observer");
        Check(!(await second.SyncAsync(observer, b, ct)).Interrupted && observer.GetType("Item") != null &&
            observer.Get("Item", "local") == null, "no denied mutation");
        grants.Grant(author, space, SpaceAccess.ReadWrite, "lab");
        var current = await a.GetAccessTokenAsync(ct);
        grants.RevokeToken(new JsonWebToken(current!).Id);
        var revoked = await sync.SyncAsync(resumed, a, ct);
        Check(revoked.Interrupted && revoked.Error?.Contains("401") == true && revoked.Pushed == 0 &&
            resumed.PendingCount == 1, "revoked access token");
        a.Invalidate();
        var sent = await sync.SyncAsync(resumed, a, ct);
        Check(!sent.Interrupted && sent.Pushed == 1 && resumed.PendingCount == 0, "refresh and retry");
        Check(!(await second.SyncAsync(observer, b, ct)).Interrupted &&
            observer.Get("Item", "local")!.Values["amount"]!.GetValue<double>() == 42.5, "observer value");
        using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(url, "eco-sync/v1/spaces/p25/pull"));
        req.Headers.Authorization = new("Bearer", await b.GetAccessTokenAsync(ct));
        using var response = await http.SendAsync(req, ct);
        response.EnsureSuccessStatusCode();
        var deltas = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!["deltas"]!.AsArray();
        Check(deltas.Count == 2 && deltas.All(d => (string?)d!["author"] == author), "attribution");
        Console.WriteLine("PASS grant and jti denied, renewed session, one retry, typed value and two deltas by original subject");
    }
    finally { await app.StopAsync(); }
}

static void Check(bool ok, string label) { if (!ok) throw new CheckFailed(label); }
sealed class CheckFailed(string label) : Exception(label);
