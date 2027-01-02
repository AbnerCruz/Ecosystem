#if NUMA_IDENTITY_PILOT
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ecosystem.Identity.Client;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed class NumaSubjectRenewalTests
{
    private static readonly Uri Issuer = new("https://identity.invalid/realms/eco");

    [Fact]
    public async Task UserInfoChecksSubjectAfterRenewal()
    {
        foreach (var scenario in new[] { "renew", "rejected", "changed", "forbidden" })
        {
            var wire = new Wire(scenario);
            using var http = new HttpClient(wire);
            var store = new MemoryRefreshTokenStore();
            store.Save("r0");
            using var owner = NumaAccount.ForBrowser(http, new(new(Issuer, "/auth"), new(Issuer, "/token"),
                new(Issuer, "/revoke"), "numa", new(Issuer, "/return")), store,
                (_, _) => throw new Exception("Unexpected browser"));
            var subject = await owner.VerifiedSubjectAsync(http, Issuer, "numa", "sync", TestContext.Current.CancellationToken);
            if (subject != (scenario == "renew" ? "subject-a" : null) || !owner.SignedIn ||
                wire.Issued != (scenario == "forbidden" ? 1 : 2) || wire.Requests != (scenario is "changed" or "forbidden" ? 1 : 2))
                throw new Exception("Unexpected UserInfo session or subject after " + scenario);
        }
    }

    private sealed class Wire(string scenario) : HttpMessageHandler
    {
        internal int Issued, Requests;
        private string? _bearer;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Post && request.RequestUri == new Uri(Issuer, "/token"))
            {
                if (++Issued > 2) throw new Exception("Repeated renewal");
                var subject = Issued == 2 && scenario == "changed" ? "subject-b" : "subject-a";
                var payload = JsonSerializer.SerializeToUtf8Bytes(new
                    { iss = Issuer.AbsoluteUri, client_id = "numa", aud = "sync", sub = subject, seq = Issued });
                _bearer = "test." + System.Buffers.Text.Base64Url.EncodeToString(payload) + ".test";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new
                    { access_token = _bearer, token_type = "Bearer", expires_in = 300, refresh_token = "r" + Issued }) });
            }
            if (request.Method != HttpMethod.Get || request.RequestUri?.AbsoluteUri !=
                Issuer.AbsoluteUri + "/protocol/openid-connect/userinfo" ||
                request.Headers.Authorization?.Parameter != _bearer || ++Requests != Issued)
                throw new Exception("Unexpected UserInfo request");
            var status = scenario == "forbidden" ? HttpStatusCode.Forbidden :
                Requests == 1 || scenario == "rejected" ? HttpStatusCode.Unauthorized : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(status) { Content = JsonContent.Create(new { sub = "subject-a" }) });
        }
    }
}
#endif
