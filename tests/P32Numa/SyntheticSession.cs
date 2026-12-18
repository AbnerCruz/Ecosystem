using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Ecosystem.Identity.Client;
using Urbe.Client;

// A disposable authority fixture, not an OAuth-to-service token conversion.
// All identity traffic terminates in this handler. The only network peer is the local message server.
internal sealed class SyntheticSession : HttpMessageHandler
{
    internal readonly AccountSession Account;
    internal readonly MessagesBinding Binding;
    private readonly string _initial, _other;
    internal bool ChangePrincipal;
    internal int Refreshes;
    private readonly HttpClient _identity;

    internal SyntheticSession(JsonObject seed)
    {
        var origin = new Uri(seed["url"]!.GetValue<string>());
        if (origin.Scheme != "http" || origin.Host != "127.0.0.1" || origin.UserInfo.Length != 0 ||
            origin.PathAndQuery != "/" || origin.Fragment.Length != 0) throw new InvalidOperationException("Expected loopback");
        _initial = seed["token"]!.GetValue<string>();
        _other = seed["other"]?.GetValue<string>() ?? _initial;
        Binding = new(origin, "https://identity.invalid", "numa-lab", "messages-lab", seed["subject"]!.GetValue<string>(),
            seed["instance"]!.GetValue<string>(), seed["principal"]!.GetValue<string>());
        _identity = new HttpClient(this, disposeHandler: false);
        var issuer = new Uri(Binding.Issuer);
        var store = new MemoryRefreshTokenStore();
        store.Save(Guid.NewGuid().ToString("N"));
        Account = new AccountSession(_identity, new IssuerEndpoints(new(issuer, "/authorize"), new(issuer, "/token"),
            new(issuer, "/revoke"), Binding.ClientId, new(issuer, "/return")), store);
    }

    internal MessagesInbox Connect(MessagesBinding? expected = null) =>
        SessionHost.Connect(Account, expected ?? Binding, (access, _) =>
            Task.FromResult<MessagesBinding?>(access == _initial || access == _other ? Binding : null));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (req.RequestUri!.AbsolutePath == "/revoke") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        if (req.RequestUri.AbsolutePath != "/token") throw new InvalidOperationException();
        Refreshes++;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
            Content = JsonContent.Create(new { access_token = ChangePrincipal ? _other : _initial, token_type = "Bearer",
                expires_in = 300, refresh_token = Guid.NewGuid().ToString("N") })
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _identity.Dispose();
        base.Dispose(disposing);
    }
}
