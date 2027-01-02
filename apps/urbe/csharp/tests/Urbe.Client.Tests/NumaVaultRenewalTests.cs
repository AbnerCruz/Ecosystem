#if NUMA_IDENTITY_PILOT
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Ecosystem.Identity.Client;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed class NumaVaultRenewalTests
{
    private static readonly Uri Issuer = new("https://identity.invalid/realms/abi");
    private static readonly NumaTableBinding Vault = new(new(Issuer.AbsoluteUri, "subject-a", "instance", "space"),
        new("https://sync.invalid/"), "sync", "numa", "vault", "generation");

    [Fact]
    public async Task VaultChecksBindingAfterRenewal()
    {
        await Check([401, 200], discover: true);
        await Check([401, 200]);
        await Check([401, 200], changed: true);
        await Check([401, 401]);
        await Check([401], expired: true);
        await Check([403]);
        await Check([404]);
        await Check([401, 403]);
        await Check([401], activate: true);
    }

    private static async Task Check(int[] replies, bool discover = false, bool changed = false,
        bool expired = false, bool activate = false)
    {
        var wire = new Wire(replies, changed, expired, activate);
        using var http = new HttpClient(wire);
        var sync = new NumaSyncDiscovery(Vault.Origin, Vault.Scope.ServiceInstance, Path.GetTempPath(), http);
        var store = new MemoryRefreshTokenStore();
        store.Save("r0");
        using var owner = NumaAccount.ForBrowser(http, new(new(Issuer, "/auth"), new(Issuer, "/token"),
            new(Issuer, "/revoke"), Vault.Client, new(Issuer, "/return")), store,
            (_, _) => throw new Exception("Unexpected browser"),
            (bearer, _, ct) => sync.ReadAsync(bearer, Issuer, Vault.Audience, Vault.Client, ct),
            (bearer, ct) => sync.ActivateAsync(bearer, Issuer, Vault.Audience, Vault.Client, ct));

        var rejected = !expired && replies[^1] == 401;
        try
        {
            if (discover || activate)
            {
                if (await owner.DiscoverAsync(TestContext.Current.CancellationToken, activate) != Vault)
                    throw new Exception("Discovery lost the vault after a stale access token");
            }
            else
            {
                var access = await owner.VerifiedAccessAsync(Vault, TestContext.Current.CancellationToken);
                if (access != (replies[^1] == 200 && !changed ? "a2" : null))
                    throw new Exception("Sync did not receive exactly the revalidated bearer");
            }
            if (rejected) throw new Exception("A rejected bearer was mistaken for a revoked binding");
        }
        catch (IOException) when (rejected) { }
        var renewals = expired ? 2 : replies.Length;
        if (wire.Requests != replies.Length || wire.Issued != renewals || owner.SignedIn == expired ||
            store.Load() != (expired ? null : "r" + renewals))
            throw new Exception("Unexpected session state, extra rotation or request replay");
    }

    private sealed class Wire(int[] replies, bool changed, bool expired, bool activate) : HttpMessageHandler
    {
        internal int Issued, Requests;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri == new Uri(Issuer, "/token"))
            {
                if (request.Method != HttpMethod.Post || request.Headers.Authorization != null ||
                    !(await request.Content!.ReadAsStringAsync(ct)).Contains("refresh_token=r" + Issued))
                    throw new Exception("Invalid refresh request");
                if (++Issued == 2 && expired)
                    return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                    { access_token = "a" + Issued, token_type = "Bearer", expires_in = 300, refresh_token = "r" + Issued }) };
            }

            if (request.Method != (activate ? HttpMethod.Post : HttpMethod.Get) ||
                request.RequestUri != new Uri(Vault.Origin, "eco-sync/v1/me/vault" + (activate ? "/activate" : "")) ||
                request.Headers.Authorization?.ToString() != "Bearer a" + (Requests + 1))
                throw new Exception("Unexpected operation or rejected bearer reused");
            var response = new HttpResponseMessage((HttpStatusCode)replies[Requests++]);
            response.Headers.CacheControl = new() { NoStore = true };
            response.Content = new StringContent(NumaSyncDiscovery.Encode(changed
                ? Vault with { Scope = Vault.Scope with { Subject = "subject-b" } } : Vault), Encoding.UTF8, "application/json");
            return response;
        }
    }
}
#endif
