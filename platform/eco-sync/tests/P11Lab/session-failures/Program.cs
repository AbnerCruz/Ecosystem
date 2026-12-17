using System.Net;
using System.Net.Http.Json;
using Ecosystem.Identity.Client;

var endpoint = new Uri("https://issuer.invalid/");
var ep = new IssuerEndpoints(new Uri(endpoint, "authorize"), new Uri(endpoint, "token"),
    new Uri(endpoint, "revoke"), "synthetic", new Uri("https://callback.invalid/login"));
foreach (var mode in new[] { "offline", "http503", "cancelled", "ok", "save", "old-access", "clear", "read" })
{
    var vault = new TestStore();
    using var http = new HttpClient(new TestTransport(mode));
    var s = new AccountSession(http, ep, vault);
    var start = s.BeginLogin();
    var completion = new Uri(ep.RedirectUri + "?code=synthetic&state=" + start.State);
    if (mode == "save")
    {
        vault.FailWrite = true;
        await ExpectCode("local_session_write_failed", () => s.CompleteLoginAsync(start, completion, default));
        Check(vault.Value is null && s.State == SessionState.Ended &&
            await s.GetAccessTokenAsync(default) is null, "failed first write left an active session");
        Console.WriteLine($"PASS {mode}");
        continue;
    }
    await s.CompleteLoginAsync(start, completion, default);
    Check(vault.Value is not null, "fixture login failed");
    if (mode == "old-access")
    {
        vault.FailWrite = true;
        s.Invalidate();
        await ExpectCode("local_session_write_failed", () => s.GetAccessTokenAsync(default));
        Check(vault.Value is null && await s.GetAccessTokenAsync(default) is null, "failed rotation left a session");
    }
    else if (mode == "clear")
    {
        vault.FailClear = true;
        await ExpectCode("fixture_clear", () => s.SignOutAsync(default));
        Check(s.State == SessionState.SignedOut && await s.GetAccessTokenAsync(default) is null && vault.Value is not null,
            "failed persistent cleanup was not distinguished from memory logout");
    }
    else if (mode == "read")
    {
        vault.FailRead = true;
        await ExpectCode("fixture_read", () => s.SignOutAsync(default));
        Check(vault.Value is null && s.State == SessionState.SignedOut, "read failure prevented cleanup");
    }
    else
    {
        using var cancellation = new CancellationTokenSource();
        if (mode == "cancelled") cancellation.Cancel();
        if (mode == "ok") await s.SignOutAsync(cancellation.Token);
        else await ExpectCode("remote_revocation_unconfirmed", () => s.SignOutAsync(cancellation.Token));
        Check(vault.Value is null && s.State == SessionState.SignedOut &&
            await s.GetAccessTokenAsync(default) is null &&
            new AccountSession(http, ep, vault).State == SessionState.SignedOut,
            "logout retained locally usable refresh or access state");
    }
    Console.WriteLine($"PASS {mode}");
}
static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
static async Task ExpectCode(string code, Func<Task> action)
{
    try { await action(); }
    catch (SessionException ex) when (ex.Code == code) { return; }
    throw new Exception($"Expected {code}");
}
sealed class TestStore : IRefreshTokenStore
{
    public string? Value;
    public bool FailWrite, FailClear, FailRead;
    public string? Load() => FailRead ? throw new SessionException("fixture_read") : Value;
    public void Save(string? v)
    {
        if (v is null && FailClear) throw new SessionException("fixture_clear");
        if (v is not null && FailWrite) throw new IOException("synthetic store failure");
        Value = v;
    }
}
sealed class TestTransport(string mode) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (request.RequestUri?.AbsolutePath == "/revoke")
        {
            if (mode == "offline") throw new HttpRequestException("fixture offline");
            return Task.FromResult(new HttpResponseMessage(mode == "http503" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK));
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { access_token = "synthetic-access", token_type = "Bearer", expires_in = 300, refresh_token = "synthetic-refresh" })
        });
    }
}
