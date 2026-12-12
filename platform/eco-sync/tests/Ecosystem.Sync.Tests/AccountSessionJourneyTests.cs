using System.Net;
using System.Net.Sockets;
using Ecosystem.Identity.Client;
using Ecosystem.Sync.Server;
using Microsoft.AspNetCore.Builder;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// P11 (#1113), laboratory journey: one account signs in on two clients (two sessions), both reach the same space on the
/// eco-sync server through the P10 resolver and the P12 durable store, tokens renew by rotation, and ending a session at the
/// issuer closes it at the server at once while the other session keeps working. The issuer is the test-only
/// <see cref="LabIssuer"/>, not a provider choice (DEC-0074).
/// </summary>
public sealed class AccountSessionJourneyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Lab : IAsyncDisposable
    {
        public required LabIssuer Issuer { get; init; }
        public required SqliteAuthorization Authz { get; init; }
        public required SyncDatabaseHistory History { get; init; }
        public required WebApplication Sync { get; init; }
        public required HttpClient Http { get; init; }
        public required string Dir { get; init; }

        public static async Task<Lab> StartAsync()
        {
            var dir = Directory.CreateTempSubdirectory("eco-sync-p11-").FullName;
            var issuer = await LabIssuer.StartAsync(Ct);
            var authz = new SqliteAuthorization(Path.Combine(dir, "authz.db"));
            issuer.SessionEnded = authz.RevokeSession;                                     // back-channel logout stand-in
            var resolver = new OidcAccessTokenResolver(new OidcResolverOptions { Issuer = issuer.Url, Audience = LabIssuer.Audience, SigningKeys = [issuer.PublicKey] }, authz, authz);
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
            var sync = EcoSyncServer.Create(new EcoSyncOptions { DatabasePath = Path.Combine(dir, "eco-sync.db"), Url = $"http://127.0.0.1:{port}" }, resolver);
            await sync.StartAsync(Ct);
            return new Lab
            {
                Issuer = issuer, Authz = authz, History = new SyncDatabaseHistory(Path.Combine(dir, "eco-sync.db")), Sync = sync, Dir = dir,
                Http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(30) },
            };
        }

        public HttpClient Browser { get; } = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        public HttpClient IssuerHttp { get; } = new() { Timeout = TimeSpan.FromSeconds(30) };

        public AccountSession NewSession(IRefreshTokenStore? store = null) => new(IssuerHttp, Issuer.Endpoints, store ?? new MemoryRefreshTokenStore());

        /// <summary>The user agent's part: open the authorization URL as the synthetic subject and bring back the redirect.</summary>
        public async Task<Uri> BrowseAsync(AuthorizationRequest request, string subject)
        {
            using var response = await Browser.GetAsync(request.Url + "&login_hint=" + Uri.EscapeDataString(subject), Ct);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            return response.Headers.Location!;
        }

        public async Task<AccountSession> SignInAsync(string subject, IRefreshTokenStore? store = null)
        {
            var s = NewSession(store);
            var request = s.BeginLogin();
            await s.CompleteLoginAsync(request, await BrowseAsync(request, subject), Ct);
            Assert.Equal(SessionState.SignedIn, s.State);
            return s;
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose(); Browser.Dispose(); IssuerHttp.Dispose();
            await Sync.StopAsync(Ct); await Sync.DisposeAsync();
            await Issuer.DisposeAsync();
            try { Directory.Delete(Dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task OneAccount_TwoClients_SameSpace_AndSigningOutOneClosesOnlyThatSession()
    {
        await using var lab = await Lab.StartAsync();
        var android = await lab.SignInAsync("conta-a");
        var desktop = await lab.SignInAsync("conta-a");
        Assert.Equal(ProvisionResult.Created, lab.Authz.Provision("conta-a", "space-a", lab.History));

        var aToken = await android.GetAccessTokenAsync(Ct);
        var (st, j) = await W.Push(lab.Http, aToken, "space-a", W.Put("op1", "n1", "escrito no Android", null));
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Equal("conta-a", (string)j!["receipt"]!["author"]!);
        var (sp, page) = await W.Pull(lab.Http, await desktop.GetAccessTokenAsync(Ct), "space-a");
        Assert.Equal(HttpStatusCode.OK, sp);
        Assert.Single(page!["deltas"]!.AsArray());                                          // the desktop sees the Android write

        var other = await lab.SignInAsync("conta-b");                                       // another account: signed in, but no space
        Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(lab.Http, await other.GetAccessTokenAsync(Ct), "space-a")).Status);

        await android.SignOutAsync(Ct);
        Assert.Equal(SessionState.SignedOut, android.State);
        Assert.Null(await android.GetAccessTokenAsync(Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(lab.Http, aToken, "space-a")).Status);   // closed now, not at exp
        Assert.Equal(HttpStatusCode.OK, (await W.Pull(lab.Http, await desktop.GetAccessTokenAsync(Ct), "space-a")).Status);
    }

    [Fact]
    public async Task RefreshRotates_AndAReplayedRefreshTokenEndsTheSessionEverywhere()
    {
        await using var lab = await Lab.StartAsync();
        var store = new MemoryRefreshTokenStore();
        var s = lab.NewSession(store);
        var request = s.BeginLogin();
        await s.CompleteLoginAsync(request, await lab.BrowseAsync(request, "conta-a"), Ct);
        Assert.Equal(ProvisionResult.Created, lab.Authz.Provision("conta-a", "space-a", lab.History));
        var first = await s.GetAccessTokenAsync(Ct);
        var firstRefresh = store.Load();

        s.Invalidate();                                                                      // e.g. after a 401, or near expiry
        var second = await s.GetAccessTokenAsync(Ct);
        Assert.NotEqual(first, second);
        Assert.NotEqual(firstRefresh, store.Load());                                         // rotated
        Assert.Equal(HttpStatusCode.OK, (await W.Pull(lab.Http, second, "space-a")).Status);

        var replay = new MemoryRefreshTokenStore(); replay.Save(firstRefresh);
        var replayed = new AccountSession(lab.IssuerHttp, lab.Issuer.Endpoints, replay);
        Assert.Null(await replayed.GetAccessTokenAsync(Ct));                                 // the old one is refused...
        Assert.Equal(SessionState.Ended, replayed.State);
        Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(lab.Http, second, "space-a")).Status);   // ...and the whole session is closed at the server
        s.Invalidate();
        Assert.Null(await s.GetAccessTokenAsync(Ct));                                        // the legitimate client must sign in again
        Assert.Equal(SessionState.Ended, s.State);
        Assert.Null(store.Load());
    }

    [Fact]
    public async Task SessionSurvivesAnAppRestart_ThroughTheSealedFileStore_AndKeepsRotating()
    {
        await using var lab = await Lab.StartAsync();
        var path = Path.Combine(lab.Dir, "cliente", "refresh.token");
        var protector = new TestProtector();
        var before = await lab.SignInAsync("conta-a", new FileRefreshTokenStore(path, protector));
        Assert.Equal(ProvisionResult.Created, lab.Authz.Provision("conta-a", "space-a", lab.History));
        Assert.Equal(HttpStatusCode.OK, (await W.Pull(lab.Http, await before.GetAccessTokenAsync(Ct), "space-a")).Status);
        var stored = new FileRefreshTokenStore(path, protector).Load();
        Assert.NotNull(stored);

        var after = lab.NewSession(new FileRefreshTokenStore(path, protector));          // the app starts again: no access token in memory
        Assert.Equal(SessionState.SignedIn, after.State);
        var token = await after.GetAccessTokenAsync(Ct);
        Assert.NotNull(token);
        Assert.Equal(HttpStatusCode.OK, (await W.Pull(lab.Http, token, "space-a")).Status);
        Assert.NotEqual(stored, new FileRefreshTokenStore(path, protector).Load());       // the renewal rotated the token on disk

        await after.SignOutAsync(Ct);
        Assert.False(File.Exists(path));
        Assert.Equal(SessionState.SignedOut, lab.NewSession(new FileRefreshTokenStore(path, protector)).State);
    }

    [Fact]
    public async Task ConcurrentCallers_ShareOneRenewal()
    {
        await using var lab = await Lab.StartAsync();
        var store = new MemoryRefreshTokenStore();
        var s = await lab.SignInAsync("conta-a", store);
        s.Invalidate();
        var tokens = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => s.GetAccessTokenAsync(Ct)));
        Assert.Single(tokens.Distinct());                                                     // one rotation, not eight (which would trip reuse detection)
        Assert.Equal(SessionState.SignedIn, s.State);
    }

    [Fact]
    public async Task LoginIsRefused_OnStateMismatch_WrongVerifier_CodeReplay_OrIssuerError()
    {
        await using var lab = await Lab.StartAsync();

        var s1 = lab.NewSession();
        var r1 = s1.BeginLogin();
        var redirect1 = await lab.BrowseAsync(r1, "conta-a");
        var otherRequest = s1.BeginLogin();                                                  // a different state
        Assert.Equal("state_mismatch", (await Assert.ThrowsAsync<SessionException>(() => s1.CompleteLoginAsync(otherRequest, redirect1, Ct))).Code);
        Assert.Equal(SessionState.SignedOut, s1.State);

        var s2 = lab.NewSession();
        var r2 = s2.BeginLogin();
        var redirect2 = await lab.BrowseAsync(r2, "conta-a");
        var wrongVerifier = r2 with { CodeVerifier = s2.BeginLogin().CodeVerifier };
        Assert.Equal("invalid_grant", (await Assert.ThrowsAsync<SessionException>(() => s2.CompleteLoginAsync(wrongVerifier, redirect2, Ct))).Code);
        Assert.Equal("invalid_grant", (await Assert.ThrowsAsync<SessionException>(() => s2.CompleteLoginAsync(r2, redirect2, Ct))).Code);   // the code was spent

        var s3 = lab.NewSession();
        var r3 = s3.BeginLogin();
        var redirect3 = await lab.BrowseAsync(r3, "conta-a");
        await s3.CompleteLoginAsync(r3, redirect3, Ct);
        var token = await s3.GetAccessTokenAsync(Ct);
        Assert.Equal(ProvisionResult.Created, lab.Authz.Provision("conta-a", "space-a", lab.History));
        var replay = lab.NewSession();
        await Assert.ThrowsAsync<SessionException>(() => replay.CompleteLoginAsync(r3, redirect3, Ct));   // same code twice
        Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(lab.Http, token, "space-a")).Status);    // and that session is closed

        var s4 = lab.NewSession();
        var r4 = s4.BeginLogin();
        using var response = await lab.Browser.GetAsync(r4.Url, Ct);                         // no subject: the issuer answers with an error
        Assert.Equal("login_required", (await Assert.ThrowsAsync<SessionException>(() => s4.CompleteLoginAsync(r4, response.Headers.Location!, Ct))).Code);
    }

    [Fact]
    public async Task Discovery_GivesTheClientItsEndpoints_AndTheServerItsKeys_WhichRotateWithoutRestart()
    {
        await using var lab = await Lab.StartAsync();
        var doc = await OidcDiscovery.FetchAsync(lab.IssuerHttp, new Uri(lab.Issuer.Url), Ct);
        var keys = await HttpJwksKeySource.CreateAsync(lab.IssuerHttp, doc.JwksUri, TimeSpan.FromHours(1), Ct);
        var resolver = new OidcAccessTokenResolver(new OidcResolverOptions { Issuer = lab.Issuer.Url, Audience = LabIssuer.Audience, KeySource = keys }, lab.Authz, lab.Authz);

        var s = new AccountSession(lab.IssuerHttp, doc.ToEndpoints(LabIssuer.ClientId, LabIssuer.RedirectUri), new MemoryRefreshTokenStore());
        var request = s.BeginLogin();
        await s.CompleteLoginAsync(request, await lab.BrowseAsync(request, "conta-a"), Ct);
        var before = await s.GetAccessTokenAsync(Ct);
        Assert.Equal("conta-a", (await resolver.ResolveAsync(before!, Ct))!.Id);

        lab.Issuer.RotateKey(retireOld: true);
        s.Invalidate();
        var after = await s.GetAccessTokenAsync(Ct);                                         // signed with the new key
        Assert.Null(await resolver.ResolveAsync(after!, Ct));                                // not yet known to the server
        Assert.True(await keys.RefreshNowAsync(Ct));
        Assert.NotNull(await resolver.ResolveAsync(after!, Ct));
        Assert.Null(await resolver.ResolveAsync(before!, Ct));                               // the retired key no longer verifies

        lab.Issuer.JwksUnavailable = true;                                                   // issuer's JWKS down: refresh fails, keys stay
        Assert.False(await keys.RefreshNowAsync(Ct));
        Assert.NotNull(keys.LastError);
        Assert.NotNull(await resolver.ResolveAsync(after!, Ct));
    }

    [Fact]
    public async Task Discovery_IsRefused_ForAnotherIssuer_OrAnInsecureAddress()
    {
        await using var lab = await Lab.StartAsync();
        lab.Issuer.AdvertisedIssuer = "https://id.outro.invalid";
        Assert.Equal("discovery_issuer_mismatch", (await Assert.ThrowsAsync<SessionException>(() => OidcDiscovery.FetchAsync(lab.IssuerHttp, new Uri(lab.Issuer.Url), Ct))).Code);
        Assert.Equal("insecure_issuer", (await Assert.ThrowsAsync<SessionException>(() => OidcDiscovery.FetchAsync(lab.IssuerHttp, new Uri("http://id.lab.invalid/realms/eco"), Ct))).Code);
        await Assert.ThrowsAsync<ArgumentException>(() => HttpJwksKeySource.CreateAsync(lab.IssuerHttp, new Uri("http://id.lab.invalid/jwks"), null, Ct));
    }
}
