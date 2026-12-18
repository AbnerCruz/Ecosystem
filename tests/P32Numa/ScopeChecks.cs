using Ecosystem.Identity.Client;
using Urbe.Client;

internal static class ScopeChecks
{
    internal static void Run()
    {
        using var http = new HttpClient(new Offline());
        var issuer = new Uri("https://issuer.invalid");
        var profile = new MessagesBinding(new Uri("https://service.invalid"), issuer.AbsoluteUri,
            "client", "messages", "one", "instance", "principal");
        var store = new MemoryRefreshTokenStore();
        store.Save(Guid.NewGuid().ToString("N"));
        var account = new AccountSession(http, new IssuerEndpoints(new(issuer, "/auth"), new(issuer, "/token"),
            new(issuer, "/revoke"), profile.ClientId, new(issuer, "/return")), store);
        using var owner = new NumaAccount(account);
        static Task<MessagesBinding?> Refuse(string value, CancellationToken ct) => throw new Exception("Unexpected request");
        using var first = owner.Connect(profile, Refuse);
        if (!first.IsActive) throw new Exception("Session absent");
        try
        {
            owner.Connect(profile with { Origin = new Uri("http://127.0.0.1") }, Refuse);
            throw new Exception("Native HTTP accepted");
        }
        catch (ArgumentException) { }
        if (first.IsActive) throw new Exception("Old account retained");
        var scopes = new NativeMessagesSession[32];
        Parallel.For(0, scopes.Length, i => scopes[i] = owner.Connect(profile, Refuse));
        if (scopes.Count(s => s.IsActive) != 1) throw new Exception("Concurrent publication");
        foreach (var scope in scopes) scope.Dispose();
        for (var i = 0; i < 32; i++)
        {
            using var logout = new CancellationTokenSource();
            NativeMessagesSession? attempt = null;
            Parallel.Invoke(() =>
            {
                try { attempt = NativeMessagesSession.Attach(profile, account.GetAccessTokenAsync, Refuse, logout.Token); }
                catch (OperationCanceledException) when (logout.IsCancellationRequested) { }
            }, logout.Cancel);
            if (attempt?.IsActive == true) throw new Exception("Publication after logout");
        }
        using var second = owner.Connect(profile, Refuse);
        using var current = owner.Connect(profile, Refuse);
        second.Dispose();
        if (!current.IsActive || second.IsActive) throw new Exception("Stale disposal");
        try
        {
            var signOut = owner.SignOutAsync(default);
            if (current.IsActive) throw new Exception("Access after logout");
            signOut.GetAwaiter().GetResult();
            throw new Exception("Offline revocation reported as confirmed");
        }
        catch (SessionException e) when (e.Code == "remote_revocation_unconfirmed") { }
        if (store.Load() != null || account.State != SessionState.SignedOut) throw new Exception("Logout incomplete");
        Console.WriteLine("PASS native scope replacement, insecure origin rejection and offline logout without remote confirmation");
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new HttpRequestException();
    }
}
