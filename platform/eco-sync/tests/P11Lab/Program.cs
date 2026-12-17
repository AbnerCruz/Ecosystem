using System.Text.Json;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.JsonWebTokens;

// Disposable lab only. Tokens arrive via stdin, never via command line or files.
using var input = await JsonDocument.ParseAsync(Console.OpenStandardInput());
var data = input.RootElement;
var keys = OidcResolverOptions.KeysFromJwks(data[0].GetRawText());
var grants = new InMemorySpaceGrants();
var revoked = new InMemorySessionRevocations();
var clients = new[] { "hub-lab", "numa-lab" };
var tokens = new[] { data[1][0].GetString()!, data[2][0].GetString()! };
var consumers = new List<OidcAccessTokenResolver>();
string? subject = null;
for (int i = 0; i < clients.Length; i++)
{
    var options = new OidcResolverOptions
    {
        Issuer = "http://127.0.0.1:17610/realms/eco-lab",
        Audience = "api-" + clients[i], SigningKeys = keys, ClockSkew = TimeSpan.Zero
    };
    var standard = new OidcAccessTokenResolver(options, grants, revoked);
    Check(await standard.ResolveAsync(tokens[i], default) is null, "unexpected default profile");
    // The pinned lab realm emits JWT + azp. Require signed Bearer and the expected
    // authorized party in addition to issuer, signature, lifetime and API audience.
    consumers.Add(new OidcAccessTokenResolver(options with
    {
        AccessTokenTypes = ["JWT"], ClientIdClaim = "azp"
    }, grants, revoked));
    var principal = await Read(i, tokens[i]);
    Check(principal is { Spaces.Count: 0 }, "initial access");
    subject ??= principal!.Id;
    Check(subject == principal!.Id, "subject mismatch");
    Check(await Read(i, tokens[1-i]) is null, "cross audience");
    Check(await Read(i, data[i+1][1].GetString()!) is null, "ID used as access");
}
Console.WriteLine("PASS default profile refused both, lab consumers matched subject and denied cross audience and ID");
grants.Grant(subject!, "shared", SpaceAccess.Read);
for (int i = 0; i < 2; i++)
{
    var user = await Read(i, tokens[i]);
    Check(user is { Spaces.Count: 1 } && user.Spaces["shared"] == SpaceAccess.Read, "read grant");
}
grants.Revoke(subject!, "shared");
foreach (int i in new[] { 0, 1 })
    Check(await Read(i, tokens[i]) is { Spaces.Count: 0 }, "removed grant");
revoked.RevokeToken(new JsonWebToken(tokens[0]).Id);
Check(await Read(0, tokens[0]) is null && await Read(1, tokens[1]) is not null, "local jti");
Console.WriteLine("PASS grant and removal on both consumers, local token revocation isolated");

// The unrevoked token must also stop working at its signed expiry.
var remaining = new JsonWebToken(tokens[1]).ValidTo - DateTime.UtcNow;
Check(remaining > TimeSpan.Zero && remaining <= TimeSpan.FromSeconds(16), "realm lifetime");
await Task.Delay(remaining + TimeSpan.FromMilliseconds(300));
Check(await Read(1, tokens[1]) is null, "expired token");
Console.WriteLine("PASS unrevoked access token refused at expiry");

async Task<Principal?> Read(int i, string token)
{
    var principal = await consumers[i].ResolveAsync(token, default);
    if (principal is null) return null;
    var jwt = new JsonWebToken(token);
    return jwt.TryGetPayloadValue<string>("typ", out var type) && type == "Bearer" &&
        jwt.TryGetPayloadValue<string>("azp", out var party) && party == clients[i] ? principal : null;
}

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}
