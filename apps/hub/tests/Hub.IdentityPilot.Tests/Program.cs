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
var session = new AccountSession(http, new(new(issuer, "authorize"), new(issuer, "token"),
    new(issuer, "revoke"), profile.ClientId, profile.Callback), new MemoryRefreshTokenStore());
var login = new PilotBrowserLogin(TimeProvider.System);
Uri? request = null;
await login.BeginAsync(_ => Task.FromResult(new PilotBrowserLogin.Binding(session, profile)), url => request = url, default);
if (!login.Waiting || request is null || !profile.IsSameOrigin(request) ||
    !request.Query.Contains("code_challenge_method=S256") || !request.Query.Contains("client_id=synthetic-hub"))
    throw new InvalidOperationException("Hub PKCE request missing");
await login.CancelPendingAsync();
if (login.Waiting || session.State != SessionState.SignedOut) throw new InvalidOperationException("Pending login retained");
Console.WriteLine("PASS Hub pilot package: PKCE and cancellation, offline");

sealed class NoNetwork : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        => throw new InvalidOperationException("Unexpected network access");
}
