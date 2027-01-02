using System.Net;
using System.Net.Http.Json;
using Ecosystem.Identity.Client;

internal static class RenewalChecks
{
    internal static async Task RunAsync(IssuerEndpoints endpoints)
    {
        using var caller = new CancellationTokenSource();
        var store = new MemoryRefreshTokenStore();
        store.Save("r0");
        using var issuer = new RotatingIssuer(caller);
        using var http = new HttpClient(issuer);
        var session = new AccountSession(http, endpoints, store);

        // A screen can close after the server consumed a single-use refresh.
        try
        {
            await session.GetAccessTokenAsync(caller.Token);
            throw new InvalidOperationException("Cancelled caller received access");
        }
        catch (OperationCanceledException) when (caller.IsCancellationRequested) { }
        if (store.Load() != "r1" || issuer.Count != 1)
            throw new InvalidOperationException("Cancellation lost the replacement refresh");
        session = new AccountSession(http, endpoints, store);
        if (await session.GetAccessTokenAsync(default) != "a2")
            throw new InvalidOperationException("Restart could not resume after cancellation");

        foreach (var error in new[] { "invalid_client", "issuer_unavailable" })
        {
            session.Invalidate();
            issuer.Error = error;
            try
            {
                await session.GetAccessTokenAsync(default);
                throw new InvalidOperationException("Issuer failure treated as a sign-out or success");
            }
            catch (SessionException e) when (e.Code == error) { }
            if (session.State != SessionState.SignedIn || store.Load() != "r2")
                throw new InvalidOperationException("Client or service failure erased the login");
        }
        issuer.Error = null;
        if (await session.GetAccessTokenAsync(default) != "a3")
            throw new InvalidOperationException("Failed to recover");
        var renewals = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => session.RenewAfterUnauthorizedAsync("a3", default)));
        if (issuer.Count != 4 || renewals.Any(value => value != "a4") || store.Load() != "r4")
            throw new InvalidOperationException("A delayed 401 discarded a newer bearer");
        try
        {
            await session.RenewAfterUnauthorizedAsync("a4", caller.Token);
            throw new InvalidOperationException("A cancelled call renewed the token");
        }
        catch (OperationCanceledException) when (caller.IsCancellationRequested) { }
        if (await session.GetAccessTokenAsync(default) != "a4" || issuer.Count != 4)
            throw new InvalidOperationException("Pre-cancelled renewal touched the session");
        issuer.Error = "invalid_grant";
        session.Invalidate();
        if (await session.GetAccessTokenAsync(default) != null ||
            session.State != SessionState.Ended || store.Load() != null)
            throw new InvalidOperationException("Revoked grant stayed available");
        Console.WriteLine("PASS recovery after cancellation, invalid_client, outage and revocation");
    }

    private sealed class RotatingIssuer(CancellationTokenSource caller) : HttpMessageHandler
    {
        internal int Count { get; private set; }
        internal string? Error { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var form = (await request.Content!.ReadAsStringAsync(ct)).Split('&');
            if (!form.Contains("refresh_token=r" + Count) || !form.Contains("grant_type=refresh_token"))
                throw new InvalidOperationException("Reuse of a spent refresh");
            if (Error is not null)
                return new(Error == "issuer_unavailable" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Unauthorized)
                    { Content = JsonContent.Create(new { error = Error }) };
            Count++;
            if (Count == 1) caller.Cancel();
            ct.ThrowIfCancellationRequested();
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                { access_token = "a" + Count, refresh_token = "r" + Count, token_type = "Bearer", expires_in = 300 }) };
        }
    }
}
