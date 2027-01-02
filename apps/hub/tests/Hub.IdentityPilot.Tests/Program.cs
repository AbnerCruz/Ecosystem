using Ecosystem.Identity.Client;
using HubApp;

// The branded host is an exact issuer, not a wildcard for sibling domains.
const string abiIssuer = "https://conta.abicruz.com.br/realms/eco";
var abi = PilotIdentityConfiguration.Parse(abiIssuer, "eco-hub", new string('A', 64));
if (abi.Callback.AbsoluteUri != "https://conta.abicruz.com.br/hub/account/callback")
    throw new InvalidOperationException("Incorrect Conta Abi callback");
foreach (var badIssuer in new[] { abiIssuer + "/other", abiIssuer.Replace("https:", "http:"),
    abiIssuer.Replace("conta.", "www."), abiIssuer.Replace(".br/", ".br.invalid/") })
{
    try { PilotIdentityConfiguration.Parse(badIssuer, "eco-hub", new string('A', 64)); }
    catch (InvalidOperationException e) when (e.Message == "pilot_configuration_invalid") { continue; }
    throw new InvalidOperationException("Unexpected Conta Abi issuer accepted");
}

// No discovery, token exchange or live configuration. Exercise the pilot against the restored assembly.
using var http = new HttpClient(new NoNetwork());
var issuer = new Uri("https://identity.invalid/");
var profile = new PilotIdentityConfiguration(issuer, "synthetic-hub", new(issuer, "hub/account/callback"), "");
var initial = PilotBrowserLogin.Binding.ForLogin(http, new(new(issuer, "authorize"), new(issuer, "token"),
    new(issuer, "revoke"), profile.ClientId, profile.Callback), new MemoryRefreshTokenStore(), profile);
var login = new PilotBrowserLogin(TimeProvider.System);
Uri? request = null;
await login.BeginAsync(_ => Task.FromResult(initial), url => request = url, default);
if (!login.Waiting || request is null || !profile.IsSameOrigin(request) ||
    !request.Query.Contains("code_challenge_method=S256") || !request.Query.Contains("client_id=synthetic-hub"))
    throw new InvalidOperationException("Hub PKCE request missing");
if (await login.CancelPendingAsync() != PilotBrowserLogin.CancelResult.Cancelled)
    throw new InvalidOperationException("Live attempt not cancelled");
if (login.Waiting || initial.Session.State != SessionState.SignedOut) throw new InvalidOperationException("Pending login retained");
var clock = new ManualClock();
var expiring = new PilotBrowserLogin(clock);
await expiring.BeginAsync(_ => Task.FromResult(initial), _ => { }, default);
clock.Elapsed = TimeSpan.FromMinutes(3);
if (expiring.Waiting || await expiring.CancelPendingAsync() != PilotBrowserLogin.CancelResult.Expired ||
    await expiring.CancelPendingAsync() != PilotBrowserLogin.CancelResult.None)
    throw new InvalidOperationException("Expired login was not discarded exactly once");
Console.WriteLine("PASS Hub pilot package: PKCE and cancellation, offline");

// Exercise the actual pilot and AccountSession with an in-memory issuer, including a new process.
using var fake = new SyntheticIssuer();
using var client = new HttpClient(fake);
var store = new MemoryRefreshTokenStore();
var endpoints = new IssuerEndpoints(new(issuer, "authorize"), new(issuer, "token"),
    new(issuer, "revoke"), profile.ClientId, profile.Callback, "openid");
Task<PilotBrowserLogin.Binding> Open(CancellationToken _) =>
    Task.FromResult(new PilotBrowserLogin.Binding(new AccountSession(client, endpoints, store), profile));

async Task<string> StartAsync(IRefreshTokenStore? destination = null)
{
    Uri? url = null;
    await login.BeginAsync(_ => Task.FromResult(PilotBrowserLogin.Binding.ForLogin(client, endpoints, destination ?? store, profile)),
        value => url = value, default);
    var state = url!.Query[1..].Split('&').Single(field => field.StartsWith("state=", StringComparison.Ordinal));
    return $"{profile.Callback}?{state}&iss={Uri.EscapeDataString(issuer.AbsoluteUri)}&code=synthetic";
}

try
{
    await login.BeginAsync(Open, _ => throw new InvalidOperationException("Started with the persistent store"), default);
    throw new InvalidOperationException("Unstaged browser login accepted");
}
catch (SessionException e) when (e.Code == "pilot_login_store_required") { }

var callback = await StartAsync();
if (await login.CompleteAsync(callback.Replace("state=", "state=other"), () => profile, default) != null ||
    !login.Waiting || fake.Calls != 0)
    throw new InvalidOperationException("Unrelated return consumed the pending login");
var completed = await login.CompleteAsync(callback, () => profile, default)
    ?? throw new InvalidOperationException("Valid browser return rejected");
if (store.Load() is not null ||
    await new PilotSessionLifetime().ResumeAsync(profile, store, Open, () => profile, default) || fake.Calls != 1)
    throw new InvalidOperationException("Unverified return survived process loss");
new PilotSessionLifetime().AcceptReturn(completed, () => profile);
if (await login.CancelPendingAsync() != PilotBrowserLogin.CancelResult.None)
    throw new InvalidOperationException("Stale cancel action reported a consumed login as cancelled");
if (login.Waiting || store.Load() != "first" ||
    await login.CompleteAsync(callback, () => profile, default) != null || fake.Calls != 1)
    throw new InvalidOperationException("Login must persist once and consume the callback");

var restarted = new PilotSessionLifetime();
if (!await restarted.ResumeAsync(profile, store, Open, () => profile, default) ||
    store.Load() != "rotated" || fake.Calls != 2)
    throw new InvalidOperationException("Relaunch did not rotate the saved session");
// Stop discovery before it returns. A new process must already see a signed-out store.
var discovery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var leaving = restarted.SignOutAsync(profile, store, async (pending, _) =>
{
    await discovery.Task;
    return new PilotBrowserLogin.Binding(new AccountSession(client, endpoints, pending), profile);
}, default);
if (leaving.IsCompleted || store.Load() is not null ||
    await new PilotSessionLifetime().ResumeAsync(profile, store, Open, () => profile, default))
    throw new InvalidOperationException("Local credential remained restorable during discovery");
discovery.SetResult();
if (!await leaving || store.Load() != null || fake.Calls != 3 ||
    await restarted.ResumeAsync(profile, store, Open, () => profile, default))
    throw new InvalidOperationException("Sign-out did not revoke and clear the session");

var next = await login.CompleteAsync(await StartAsync(), () => profile, default)
    ?? throw new InvalidOperationException("Unable to start a second session");
if (store.Load() is not null) throw new InvalidOperationException("Session stored before final verification");
try
{
    restarted.AcceptReturn(next, () => profile with { ClientId = "changed" });
    throw new InvalidOperationException("Changed installation accepted");
}
catch (SessionException e) when (e.Code == "pilot_installation_changed") { }
if (store.Load() != null || fake.Calls != 4)
    throw new InvalidOperationException("Installation change left a saved session");
Console.WriteLine("PASS Hub offline: callback, single exchange, relaunch, rotation, sign-out and trust loss");

// No network or issuer call is allowed until local removal succeeds.
foreach (var failure in new[] { "discovery", "cancelled", "changed-profile" })
{
    store.Save("rotated");
    IRefreshTokenStore? temporary = null;
    var confirmed = await restarted.SignOutAsync(profile, store, (pending, _) =>
    {
        temporary = pending;
        return failure switch
        {
            "discovery" => throw new HttpRequestException(),
            "cancelled" => throw new OperationCanceledException(),
            _ => Task.FromResult(new PilotBrowserLogin.Binding(new AccountSession(client, endpoints, pending),
                profile with { ClientId = "changed" }))
        };
    }, default);
    if (confirmed || temporary is null || temporary.Load() != null || store.Load() != null || fake.Calls != 4)
        throw new InvalidOperationException("Unexpected revocation result or retained credential");
}

var attempted = false;
Task<PilotBrowserLogin.Binding> UnexpectedOpen(IRefreshTokenStore _, CancellationToken ct)
{
    attempted = true;
    throw new InvalidOperationException("Unexpected discovery");
}
var unreadable = new FaultyStore(failRead: true);
if (await restarted.SignOutAsync(profile, unreadable, UnexpectedOpen, default) || !unreadable.Cleared)
    throw new InvalidOperationException("Unreadable session not cleared or falsely confirmed");
try
{
    await restarted.SignOutAsync(profile, new FaultyStore(failRead: false), UnexpectedOpen, default);
    throw new InvalidOperationException("Failed local removal was hidden");
}
catch (SessionException e) when (e.Code == "local_session_clear_failed") { }
if (!await restarted.SignOutAsync(profile, store, UnexpectedOpen, default) || attempted)
    throw new InvalidOperationException("Sign-out without a usable credential contacted the issuer");
Console.WriteLine("PASS Hub offline: durable sign-out before discovery, cancellation, profile change and store failures");

// Never replace a session that appeared while the browser was open.
var competing = await login.CompleteAsync(await StartAsync(), () => profile, default)
    ?? throw new InvalidOperationException("Missing browser exchange");
store.Save("existing");
try
{
    restarted.AcceptReturn(competing, () => profile);
    throw new InvalidOperationException("A different saved session was replaced");
}
catch (SessionException e) when (e.Code == "pilot_session_already_present") { }
if (store.Load() != "existing") throw new InvalidOperationException("Existing session lost");
try
{
    await StartAsync();
    throw new InvalidOperationException("Login started over a saved session");
}
catch (SessionException e) when (e.Code == "pilot_session_already_present") { }
store.Save(null);

// Simulate a write that completed with the wrong bytes. Never report a linked session.
var damaged = new DamagedStore();
var badWrite = await login.CompleteAsync(await StartAsync(damaged), () => profile, default)
    ?? throw new InvalidOperationException("Missing exchange for readback");
try
{
    restarted.AcceptReturn(badWrite, () => profile);
    throw new InvalidOperationException("Corrupt persistence accepted");
}
catch (SessionException e) when (e.Code == "pilot_session_not_persisted") { }
if (!damaged.Cleared || damaged.Load() != null)
    throw new InvalidOperationException("Failed write remained restorable");

// The very same accepted instance must persist rotations, even without a restart.
var accepted = await login.CompleteAsync(await StartAsync(), () => profile, default)
    ?? throw new InvalidOperationException("Missing accepted exchange");
restarted.AcceptReturn(accepted, () => profile);
accepted.Session.Invalidate();
if (await accepted.Session.GetAccessTokenAsync(default) is null || store.Load() != "rotated")
    throw new InvalidOperationException("Rotation did not reach the persistent store");
Console.WriteLine("PASS Hub offline: deferred persistence, competing session, readback and live rotation");

await RenewalChecks.RunAsync(endpoints);

sealed class DamagedStore : IRefreshTokenStore
{
    private string? _value;
    internal bool Cleared { get; private set; }
    public string? Load() => _value;
    public void Save(string? value)
    {
        Cleared = value is null;
        _value = Cleared ? null : "inconsistent";
    }
}

sealed class ManualClock : TimeProvider
{
    internal TimeSpan Elapsed { get; set; }
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Elapsed.Ticks;
}

sealed class FaultyStore(bool failRead) : IRefreshTokenStore
{
    internal bool Cleared { get; private set; }
    public string? Load() => failRead ? throw new SessionException("local_session_read_failed") : "rotated";
    public void Save(string? value)
    {
        if (!failRead) throw new SessionException("local_session_clear_failed");
        Cleared = value is null;
    }
}

sealed class SyntheticIssuer : HttpMessageHandler
{
    internal int Calls { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls++;
        var form = (await request.Content!.ReadAsStringAsync(ct)).Split('&');
        if (request.Method != HttpMethod.Post || request.RequestUri?.Host != "identity.invalid" ||
            !form.Contains("client_id=synthetic-hub"))
            throw new InvalidOperationException("Unexpected issuer request");
        if (request.RequestUri.AbsolutePath == "/revoke" && form.Contains("token=rotated"))
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        if (request.RequestUri.AbsolutePath != "/token") throw new InvalidOperationException("Unexpected endpoint");
        var refresh = form.Contains("grant_type=authorization_code") && form.Contains("code=synthetic") &&
            form.Any(p => p.StartsWith("code_verifier=", StringComparison.Ordinal) && p.Length > "code_verifier=".Length)
            ? "first" : form.Contains("grant_type=refresh_token") && form.Contains("refresh_token=first")
                ? "rotated" : throw new InvalidOperationException("Unexpected token request");
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = System.Net.Http.Json.JsonContent.Create(new
            {
                access_token = "synthetic", refresh_token = refresh, token_type = "Bearer", expires_in = 3600
            })
        };
    }
}

sealed class NoNetwork : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        => throw new InvalidOperationException("Unexpected network access");
}
