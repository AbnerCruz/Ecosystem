using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Ecosystem.Identity.Client;
using HubApp;

internal static class BrowserProbe
{
    internal static async Task Run(PilotIdentityConfiguration profile)
    {
        var clock = new Clock();
        var browser = new PilotBrowserLogin(clock);
        var transport = new SyntheticHandler(profile);
        using var http = new HttpClient(transport);
        var vault = new Vault();
        var endpoints = new IssuerEndpoints(new(profile.Issuer, "/authorize"), new(profile.Issuer, "/token"),
            new(profile.Issuer, "/revoke"), profile.ClientId, profile.Callback, "openid");
        AccountSession Open() => new(http, endpoints, vault);
        Task<PilotBrowserLogin.Binding> Bind(CancellationToken _) => Task.FromResult(new PilotBrowserLogin.Binding(Open(), profile));
        Task<AccountSession?> Return(string url) => browser.CompleteAsync(url, () => profile, default);
        async Task<string> Begin()
        {
            Uri? launched = null;
            await browser.BeginAsync(Bind, url => launched = url, default);
            var query = Fields(launched!.Query[1..]);
            Check(query["client_id"] == profile.ClientId && query["redirect_uri"] == profile.Callback.AbsoluteUri &&
                query["code_challenge_method"] == "S256" && !query.ContainsKey("code_verifier"));
            transport.Challenge = query["code_challenge"];
            return $"{profile.Callback}?state={query["state"]}&code=synthetic";
        }

        string? failedLaunch = null;
        try
        {
            await browser.BeginAsync(Bind, url =>
            {
                failedLaunch = $"{profile.Callback}?state={Fields(url.Query[1..])["state"]}&code=synthetic";
                throw new InvalidOperationException("synthetic launch failure");
            }, default);
            throw new Exception("launch failure expected");
        }
        catch (InvalidOperationException e) when (e.Message == "synthetic launch failure") { }
        Check(failedLaunch is not null && await Return(failedLaunch) is null);
        var stale = await Begin();
        var pending = await Begin();
        foreach (var wrong in new[] { stale, pending.Replace("https:", "http:"), pending.Replace("/hub/", "/other/"),
            pending.Replace("eco.synthetic", "other.synthetic"), pending + "#fragment", pending + "&state=extra",
            pending + "&%63ode=duplicate", pending + "&iss=wrong" })
            Check(await Return(wrong) is null);
        Check(transport.Calls == 0 && vault.Load() is null);
        await browser.CancelPendingAsync();
        Check(await Return(pending) is null);
        pending = await Begin();
        clock.Advance();
        Check(await Return(pending) is null);
        pending = await Begin();
        Check(await browser.CompleteAsync(pending, () => profile with { ClientId = "different" }, default) is null);
        Check(await Return(pending) is null);
        pending = await Begin();
        try
        {
            await browser.CompleteAsync(pending, () => throw new SessionException("pilot_app_link_not_verified"), default);
            throw new Exception("trust failure expected");
        }
        catch (SessionException e) when (e.Code == "pilot_app_link_not_verified") { }
        Check(await Return(pending) is null);
        pending = await Begin();
        Check(await new PilotBrowserLogin(clock).CompleteAsync(pending, () => profile, default) is null);
        Check(await Return(pending + "&error=access_denied") is null && await Return(pending) is null);
        Check(transport.Calls == 0 && vault.Load() is null);
        Console.WriteLine("PASS launch failure, unrelated, replaced, cancelled, expired, lost trust, absent attempt and denied returns: no exchange");

        pending = await Begin();
        vault.DenyWrite = true;
        try { await Return(pending); throw new Exception("write failure expected"); }
        catch (SessionException e) when (e.Code == "local_session_write_failed") { }
        Check(await Return(pending) is null && vault.Load() is null && transport.Calls == 1);
        vault.DenyWrite = false;
        Console.WriteLine("PASS store write failure consumed the attempt without retaining a session");

        pending = await Begin() + "&iss=" + Uri.EscapeDataString(profile.Issuer.AbsoluteUri);
        var results = await Task.WhenAll(Return(pending), Return(pending));
        Check(results.Count(s => s?.State == SessionState.SignedIn) == 1 && transport.Calls == 2 && vault.Load() == "r1");
        try { await Begin(); throw new Exception("existing session replaced"); }
        catch (SessionException e) when (e.Code == "pilot_session_already_present") { }
        var lifetime = new PilotSessionLifetime();
        lifetime.AcceptReturn(new(results.Single(s => s != null)!, profile), vault, () => profile);
        Check(await lifetime.ResumeAsync(profile, vault, Bind, () => profile, default) && transport.Calls == 2);
        var reopened = new PilotSessionLifetime();
        Check(await reopened.ResumeAsync(profile, vault, Bind, () => profile, default) && vault.Load() == "r2");
        Check(await reopened.ResumeAsync(profile, vault, Bind, () => profile, default) && transport.Calls == 3);
        Check(await reopened.SignOutAsync(vault, Bind, default));
        Check(await reopened.SignOutAsync(vault, Bind, default));
        Check(transport.Calls == 4 && vault.Load() is null && Open().State == SessionState.SignedOut);
        Console.WriteLine("PASS single PKCE exchange, restart, repeated resume, one rotation and one revocation");
        var fresh = await Return(await Begin());
        try
        {
            reopened.AcceptReturn(new(fresh!, profile), vault, () => throw new SessionException("pilot_app_link_not_verified"));
            throw new Exception("post-exchange trust failure expected");
        }
        catch (SessionException e) when (e.Code == "pilot_app_link_not_verified") { }
        Check(vault.Load() == null);
        vault.Save("r1");
        Check(!await reopened.SignOutAsync(vault, _ => throw new SessionException("pilot_app_link_not_verified"), default));
        Check(vault.Load() == null && transport.Calls == 5);
        Console.WriteLine("PASS trust loss after exchange clears new session and unavailable discovery permits local logout");
    }

    private static void Check(bool passed)
    {
        if (!passed) throw new Exception("browser contract mismatch");
    }

    private static Dictionary<string, string> Fields(string raw) => raw.Split('&').Select(pair => pair.Split('=', 2))
        .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));

    private sealed class Clock : TimeProvider
    {
        private long _now;
        public override long GetTimestamp() => _now;
        public void Advance() => _now += 180 * TimestampFrequency;
    }

    private sealed class Vault : IRefreshTokenStore
    {
        private string? _value;
        internal bool DenyWrite;
        public string? Load() => _value;
        public void Save(string? value)
        {
            if (DenyWrite && value != null) throw new IOException();
            _value = value;
        }
    }

    private sealed class SyntheticHandler(PilotIdentityConfiguration profile) : HttpMessageHandler
    {
        internal int Calls;
        internal string? Challenge;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Calls++;
            await Task.Yield();
            Check(req.Method == HttpMethod.Post && profile.IsSameOrigin(req.RequestUri!));
            var form = Fields(await req.Content!.ReadAsStringAsync(ct));
            Check(form["client_id"] == profile.ClientId);
            if (req.RequestUri!.AbsolutePath == "/revoke")
            {
                Check(form["token"] == "r2");
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            Check(req.RequestUri.AbsolutePath == "/token");
            var renew = form["grant_type"] == "refresh_token";
            if (renew) Check(form["refresh_token"] == "r1");
            else
            {
                Check(form["grant_type"] == "authorization_code" && form["code"] == "synthetic" &&
                    form["redirect_uri"] == profile.Callback.AbsoluteUri);
                var hash = SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]));
                Check(Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_') == Challenge);
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { access_token = renew ? "a2" : "a1", refresh_token = renew ? "r2" : "r1",
                    token_type = "Bearer", expires_in = 300 })
            };
        }
    }
}
