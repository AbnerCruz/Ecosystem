using System.Net;
using System.Text.Json.Nodes;
using EcoIdentityLab;
using Ecosystem.Sync.Tests;
using Institution.Core.Integration;
using Institution.Tests;

namespace EcoVerticalSliceLab;

/// <summary>
/// One complete world on loopback: identity provider (lab), eco-sync server (real), Mai (real SQLite runtime + scripted model) and the
/// people/devices. A single manual clock drives the identity provider, the token validation and Mai, so windows are exact, not sleeps.
/// </summary>
public sealed class Slice : IAsyncDisposable
{
    public const string Space = "space-a", ReadOnlySpace = "space-ro", OtherSpace = "space-b", MaiSecret = "numa-sync-token";
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public required Inst T;
    public required Idp Idp;
    public required JwtPrincipalResolver Resolver;
    public required JwtSyncResolver SyncResolver;
    public required LabHost Host;
    public required LoopbackGuard Guard;
    public required WriteProfile Profile;
    public required string Org, Agent, Client, Link;
    public required TokenPair AnaPhone, AnaLaptop, MaiWorker, Mallory;

    public DateTimeOffset Now => T.Clock.Now;
    public TimeSpan Window => Resolver.FeedMaxAge;   // stated revocation window of the resource server

    public static async Task<Slice> StartAsync()
    {
        var t = new Inst();
        Func<DateTimeOffset> clock = () => t.Clock.Now;
        var idp = new Idp(clock);
        idp.SetGrants("ana", (Space, "rw"), (ReadOnlySpace, "r"));       // the person: writes her space, only reads the shared one
        idp.SetGrants("mai-casa", (Space, "rw"));                        // Mai's scoped service principal: one space, nothing else
        idp.SetGrants("mallory", (OtherSpace, "rw"));                    // another tenant
        var resolver = new JwtPrincipalResolver(idp.Issuer, idp.Audience, clock, idp.Jwks, idp.RevocationFeed);
        var sync = new JwtSyncResolver(resolver);
        var host = await LabHost.StartAsync(sync);

        var guard = new LoopbackGuard();
        t.P.HttpHandlerFactory = guard.Handler;
        var profile = t.P.EcoSyncProfile ?? throw new InvalidOperationException("numa write profile not found next to the test binaries");

        var phone = await NativeLogin.LoginAsync(idp, "ana", "phone");
        var laptop = await NativeLogin.LoginAsync(idp, "ana", "laptop");
        var mai = await NativeLogin.LoginAsync(idp, "mai-casa", "mai-worker");
        var mallory = await NativeLogin.LoginAsync(idp, "mallory", "mallory-pc");
        t.P.Secrets.Set(MaiSecret, mai.AccessToken);

        var org = t.Org("Casa");
        var agent = t.Agent("Escriba", org, "numa.notes.write");
        t.Grant(agent, "numa.notes.write", "org:" + org);
        var client = t.Agent("Cliente", null);
        t.Grant(client, "numa.jobs.submit", "org:" + org);
        t.Grant(client, "numa.jobs.read", "org:" + org);
        var link = t.Id("numa.links.create", new() { ["organization_id"] = org, ["base_url"] = host.BaseAddress.ToString(), ["space"] = Space, ["secret_ref"] = MaiSecret });
        return new Slice { T = t, Idp = idp, Resolver = resolver, SyncResolver = sync, Host = host, Guard = guard, Profile = profile, Org = org, Agent = agent, Client = client, Link = link,
            AnaPhone = phone, AnaLaptop = laptop, MaiWorker = mai, Mallory = mallory };
    }

    // ---- Mai side
    public JsonObject Write(string path, string body) => new() { ["link_id"] = Link, ["path"] = path, ["body"] = body };

    public JsonObject Submit(string key, params string[] expected) => (JsonObject)T.Do("numa.jobs.submit", new JsonObject
    {
        ["job_key"] = key, ["link_id"] = Link, ["agent_id"] = Agent, ["brief"] = "Escreva as notas combinadas",
        ["expected_paths"] = new JsonArray(expected.Select(e => (JsonNode)e).ToArray()),
        ["budget"] = new JsonArray(new JsonObject { ["unit"] = "usd", ["amount"] = "1" }),
    }, T.As(Client))!;

    public JsonObject Job(string id) => (JsonObject)T.Do("numa.jobs.get", new() { ["id"] = id }, T.As(Client))!;

    /// <summary>Credential helper of Mai's worker (lab glue, not product code): renews the access token with the refresh token and stores it in Mai's secret.</summary>
    public void RenewMaiToken()
    {
        MaiWorker = Idp.Refresh(Idp.Client, MaiWorker.RefreshToken);
        T.P.Secrets.Set(MaiSecret, MaiWorker.AccessToken);
    }

    // ---- sync side (as a person, raw wire)
    public Task<(HttpStatusCode Status, JsonObject? Json)> Pull(string token, string space = Space) => W.Pull(Host.Http, token, space, "?limit=500&type=numa.note");

    public async Task<List<JsonObject>> Notes(string token, string space = Space)
    {
        var (st, page) = await Pull(token, space);
        Assert.Equal(HttpStatusCode.OK, st);
        return page!["deltas"]!.AsArray().Select(d => (JsonObject)d!).ToList();
    }

    /// <summary>The person edits a note in her Numa and syncs it: a normal put with the profile's revision and the revision she saw.</summary>
    public Task<(HttpStatusCode Status, JsonObject? Json)> PersonEdits(string token, JsonObject seen, string newBody, string op, string space = Space)
    {
        var path = seen["key"]!.GetValue<string>();
        return W.Push(Host.Http, token, space, W.Put(op, seen["recordId"]!.GetValue<string>(), newBody, seen["revision"]!.GetValue<string>(),
            revision: Profile.Revision(path, Profile.ContentHash(newBody)), key: path, type: "numa.note", replica: "ana-device"));
    }

    public async ValueTask DisposeAsync() { T.Dispose(); await Host.DisposeAsync(); }
}
