using Ecosystem.Identity.Client;
using Ecosystem.Sync.Server;

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
var cancellation = CancellationToken.None;
var issuer = new Uri("http://127.0.0.1:17610/realms/eco-lab");
var discovery = await OidcDiscovery.FetchAsync(http, issuer, cancellation);
var keys = OidcResolverOptions.KeysFromJwks(await http.GetStringAsync(discovery.JwksUri));
var grants = new InMemorySpaceGrants();
var revoked = new InMemorySessionRevocations();
var clients = new[] { "hub-lab", "numa-lab" };
var sessions = new AccountSession[2];
var tokens = new string[2];
var validators = new OidcAccessTokenResolver[2];
string? subject = null;
for (int i = 0; i < clients.Length; i++)
{
    var store = new MemoryRefreshTokenStore();
    var session = new AccountSession(http, discovery.ToEndpoints(clients[i], new Uri($"http://127.0.0.1:{17611+i}/callback"), "openid"), store)
        { RenewBefore = TimeSpan.Zero };
    sessions[i] = session;
    var request = session.BeginLogin();
    Console.WriteLine(request.Url);
    var callback = new Uri(Console.ReadLine() ?? throw new InvalidOperationException("missing lab callback"));
    await session.CompleteLoginAsync(request, callback, cancellation);
    Check(session.State == SessionState.SignedIn && store.Load() is not null, "login did not store refresh");
    tokens[i] = await session.GetAccessTokenAsync(cancellation) ?? throw new InvalidOperationException("no access token");
    validators[i] = new OidcAccessTokenResolver(new()
        { Issuer = issuer.ToString(), Audience = "api-" + clients[i], SigningKeys = keys, ClockSkew = TimeSpan.Zero }, grants, revoked);
    var principal = await validators[i].ResolveAsync(tokens[i], cancellation);
    Check(principal is { Spaces.Count: 0 }, "strict resolver did not establish identity");
    subject ??= principal!.Id;
    Check(subject == principal!.Id, "different subject");
}
for (int i = 0; i < clients.Length; i++)
    Check(await validators[i].ResolveAsync(tokens[1-i], cancellation) is null, "cross audience accepted");
grants.Grant(subject!, "shared", SpaceAccess.Read);
foreach (int i in new[] { 0, 1 })
    Check((await validators[i].ResolveAsync(tokens[i], cancellation))?.Spaces["shared"] == SpaceAccess.Read, "grant not observed");
grants.Revoke(subject!, "shared");
foreach (int i in new[] { 0, 1 })
    Check(await validators[i].ResolveAsync(tokens[i], cancellation) is { Spaces.Count: 0 }, "grant removal not observed");
sessions[0].Invalidate();
var refreshed = await sessions[0].GetAccessTokenAsync(cancellation);
Check(refreshed is not null && refreshed != tokens[0] && await validators[0].ResolveAsync(refreshed, cancellation) is not null, "adapter refresh invalid");
await sessions[0].SignOutAsync(cancellation);
Check(sessions[0].State == SessionState.SignedOut && await sessions[0].GetAccessTokenAsync(cancellation) is null, "adapter retained local session");
Console.WriteLine("PASS C# discovery, PKCE, same subject, strict audience, grants, refresh and local logout (synthetic clients).");
static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
