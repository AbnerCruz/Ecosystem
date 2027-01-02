#if NUMA_IDENTITY_PILOT
using System.Net;
using System.Net.Http.Json;
using Ecosystem.Identity.Client;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed class NumaSessionLifetimeTests
{
    [Theory]
    [InlineData(true, "expired")]
    [InlineData(false, "expired")]
    [InlineData(true, "unavailable")]
    [InlineData(false, "unavailable")]
    [InlineData(true, "rotated")]
    [InlineData(false, "rotated")]
    [InlineData(true, "unwritable")]
    [InlineData(false, "unwritable")]
    public async Task OnlyDefinitiveFailureEndsTheVaultLifetime(bool resume, string outcome)
    {
        using var screen = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var wire = new Issuer(screen, outcome);
        using var http = new HttpClient(wire);
        var store = new Store(outcome == "unwritable");
        using var account = NumaAccount.ForBrowser(http, new(new("https://issuer.invalid/auth"),
            new("https://issuer.invalid/token"), new("https://issuer.invalid/revoke"),
            "numa", new("https://issuer.invalid/return")), store,
            (_, _) => throw new InvalidOperationException("Unexpected login"),
            (_, _, _) => throw new InvalidOperationException("Unexpected vault access"));
        var lifetime = account.SignedOut;
        async Task Read()
        {
            if (resume) await account.ResumeAsync(screen.Token);
            else await account.DiscoverAsync(screen.Token);
        }

        if (outcome is "expired" or "rotated")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(Read);
        else
        {
            var error = await Assert.ThrowsAsync<SessionException>(Read);
            Assert.Equal(outcome == "unavailable" ? "issuer_unavailable" : "local_session_write_failed", error.Code);
        }
        Assert.Equal(1, wire.Requests);
        var ended = outcome is "expired" or "unwritable";
        Assert.Equal(ended, lifetime.IsCancellationRequested);
        Assert.Equal(!ended, account.SignedIn);
        Assert.Equal(ended ? null : outcome == "rotated" ? "r1" : "r0", store.Load());
    }

    private sealed class Store(bool unwritable) : IRefreshTokenStore
    {
        private string? _value = "r0";
        public string? Load() => _value;
        public void Save(string? value)
        {
            if (unwritable && value != null) throw new IOException();
            _value = value;
        }
    }

    private sealed class Issuer(CancellationTokenSource screen, string outcome) : HttpMessageHandler
    {
        internal int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (++Requests != 1 || request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath != "/token")
                throw new InvalidOperationException("Unexpected request");
            if (outcome is "expired" or "rotated") screen.Cancel();
            if (outcome == "unavailable") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            if (outcome == "expired") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                { Content = JsonContent.Create(new { error = "invalid_grant" }) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = JsonContent.Create(new { access_token = "a1", refresh_token = "r1", token_type = "Bearer", expires_in = 300 }) });
        }
    }
}
#endif
