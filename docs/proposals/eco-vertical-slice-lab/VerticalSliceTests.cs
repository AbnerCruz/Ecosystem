using System.Net;
using System.Text.Json.Nodes;
using EcoIdentityLab;
using Ecosystem.Sync.Tests;
using Institution.Core;
using Institution.Tests;
using static Institution.Tests.ScriptedModel;

namespace EcoVerticalSliceLab;

/// <summary>
/// identity -> authentication -> authorization -> durable job -> editable document -> receipt -> revocation, scripted, on loopback.
/// The model is SCRIPTED: it proves the plumbing and the contracts, never real model behaviour, quality, latency or cost.
/// </summary>
public sealed class VerticalSliceTests : IAsyncDisposable
{
    private static CancellationToken Ct => Slice.Ct;
    private readonly List<Slice> _worlds = [];
    private async Task<Slice> NewAsync() { var s = await Slice.StartAsync(); _worlds.Add(s); return s; }
    public async ValueTask DisposeAsync() { foreach (var w in _worlds) await w.DisposeAsync(); }

    private static string[] Paths(IEnumerable<JsonObject> deltas) => deltas.Select(d => d["key"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray();

    // ===== 1. the whole slice, happy path, with a receipt that agrees across Mai and the sync authority =====

    [Fact]
    public async Task FullSlice_Login_Authorize_Job_Document_Receipt()
    {
        var s = await NewAsync();

        // identity + authentication: PKCE loopback login produced real ES256 tokens the server accepts
        var (st, _) = await s.Pull(s.AnaPhone.AccessToken);
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.NotEqual(NativeLogin.SessionId(s.AnaPhone.AccessToken), NativeLogin.SessionId(s.AnaLaptop.AccessToken));   // one session per device

        // authorization: the job is a durable Mai execution; the scripted model asks for two writes
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/resumo.md", "# Resumo\n\nv1"))));
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/plano.md", "# Plano\n\n- um"))));
        s.T.Model.Then(Text("Escrevi as duas notas."));
        var submitted = s.Submit("fatia-1", "Mai/plano.md", "Mai/resumo.md");
        Assert.Equal("queued", submitted["state"]!.ToString());          // durable before any work happens
        var id = submitted["id"]!.ToString();
        await s.T.Drain();

        // receipt, Mai side: state projected from the execution, artifacts from the ledger, cost from usage entries
        var job = s.Job(id);
        Assert.Equal("done", job["state"]!.ToString());
        Assert.Empty(job["missing_artifacts"]!.AsArray());
        var artifacts = job["artifacts"]!.AsArray().Select(a => (JsonObject)a!).ToList();
        Assert.Equal(["Mai/plano.md", "Mai/resumo.md"], artifacts.Select(a => a["path"]!.ToString()));
        Assert.All(artifacts, a => { Assert.Equal("written", a["outcome"]!.ToString()); Assert.True(a["seq"]!.GetValue<long>() > 0); });
        Assert.NotEmpty(job["cost_ledger"]!.AsArray());                  // scripted usage numbers; see LIMITES-E-CUSTO.md
        Assert.NotNull(s.T.Exec(job["execution_id"]!.ToString()));

        // receipt, authority side: same revision and seq, authorship stamped by the server from the token (not claimed by the writer)
        var notes = await s.Notes(s.AnaPhone.AccessToken);
        Assert.Equal(["Mai/plano.md", "Mai/resumo.md"], Paths(notes));
        foreach (var a in artifacts)
        {
            var d = notes.Single(n => n["key"]!.GetValue<string>() == a["path"]!.ToString());
            Assert.Equal(a["revision"]!.ToString(), d["revision"]!.GetValue<string>());
            Assert.Equal(a["seq"]!.GetValue<long>(), d["seq"]!.GetValue<long>());
            Assert.Equal("mai-casa", d["author"]!.GetValue<string>());
            Assert.Equal(s.Profile.Revision(a["path"]!.ToString(), a["content_sha256"]!.ToString()), d["revision"]!.GetValue<string>());   // the Numa reader's rule
        }
    }

    // ===== 2. editable document: the person edits; Mai never overwrites the edit =====

    [Fact]
    public async Task PersonEditsTheDocument_AndAMaiRewriteDoesNotOverwriteIt()
    {
        var s = await NewAsync();
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/resumo.md", "versao da Mai"))));
        s.T.Model.Then(Text("ok"));
        Assert.Equal("done", await RunAsync(s, "edita-1", "Mai/resumo.md"));

        var seen = (await s.Notes(s.AnaPhone.AccessToken)).Single();
        var (st, edit) = await s.PersonEdits(s.AnaPhone.AccessToken, seen, "versao da Ana, editada no aparelho", "op-edit-1");
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Equal("accepted", edit!["outcome"]!.ToString());
        Assert.Equal("ana", edit["receipt"]!["author"]!.ToString());

        // a later job tries to write the same path with other content: it must be refused (keyCollision), not clobber
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/resumo.md", "outra versao da Mai"))));
        s.T.Model.Then(Text("tentei"));
        var id = s.Submit("edita-2", "Mai/resumo.md")["id"]!.ToString();
        await s.T.Drain();
        var job = s.Job(id);
        Assert.Equal("failed", job["state"]!.ToString());                 // honest: the declared deliverable was not delivered
        var art = job["artifacts"]!.AsArray().Single()!;          // another job has another record id: the server refuses the key collision
        Assert.Equal("rejected", art["outcome"]!.ToString());
        Assert.Contains("keyCollision", art["detail"]!.ToString());

        var now = (await s.Notes(s.AnaPhone.AccessToken)).OrderBy(n => n["seq"]!.GetValue<long>()).Last();   // pull is the ordered log: the head is the last delta
        Assert.Equal("ana", now["author"]!.GetValue<string>());
        Assert.Equal("versao da Ana, editada no aparelho", now["body"]!.GetValue<string>());
    }

    private static async Task<string> RunAsync(Slice s, string key, params string[] expected)
    {
        var id = s.Submit(key, expected)["id"]!.ToString();
        await s.T.Drain();
        return s.Job(id)["state"]!.ToString()!;
    }

    // ===== 3. authorization is enforced at three layers =====

    [Fact]
    public async Task Authorization_SpaceGrants_PathFolder_AndAgentDelegation()
    {
        var s = await NewAsync();
        // server: read-only grant cannot write (403); another tenant's space and a space nobody granted look the same (404)
        var seed = W.Put("seed", "rec-seed", "x", null, key: "Mai/seed.md", type: "numa.note");
        var (ro, _) = await W.Push(s.Host.Http, s.AnaPhone.AccessToken, Slice.ReadOnlySpace, seed);
        Assert.Equal(HttpStatusCode.Forbidden, ro);
        var (other, _) = await W.Push(s.Host.Http, s.Mallory.AccessToken, Slice.Space, seed);
        var (ghost, _) = await W.Push(s.Host.Http, s.Mallory.AccessToken, "space-nobody", seed);
        Assert.Equal(HttpStatusCode.NotFound, other);
        Assert.Equal(HttpStatusCode.NotFound, ghost);
        // Mai's own token is scoped to one space: it cannot read the person's read-only space nor the other tenant's
        var (maiRo, _) = await s.Pull(s.MaiWorker.AccessToken, Slice.ReadOnlySpace);
        Assert.Equal(HttpStatusCode.NotFound, maiRo);
        // Mai: paths outside the link's designated folder or inside reserved areas are refused before anything is queued
        Ex.Throws(() => s.Submit("fora", "Outra/x.md"), "path_outside_designated_folder");
        Ex.Throws(() => s.Submit("reservado", ".urbe/x.md"), "invalid_argument");
        // Mai: an agent without a grant cannot be sent to the space
        var noGrant = s.T.Agent("Sem grant", s.Org, "numa.notes.write");
        Ex.Throws(() => s.T.Do("numa.jobs.submit", new() { ["job_key"] = "sg", ["link_id"] = s.Link, ["agent_id"] = noGrant, ["brief"] = "b" }, s.T.As(s.Client)), "agent_not_authorized");
        Assert.Empty(await s.Notes(s.AnaPhone.AccessToken));             // nothing leaked in, whatever the refusals
    }

    [Fact]
    public async Task TokenDefenses_ThroughTheRealServer()
    {
        var s = await NewAsync();
        var seed = () => W.Put("d" + Guid.NewGuid().ToString("N")[..6], "rec-d", "x", null, key: "Mai/d.md", type: "numa.note");
        Task<HttpStatusCode> Push(string? tok) => W.Push(s.Host.Http, tok, Slice.Space, seed()).ContinueWith(t => t.Result.Status, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, await Push(null));
        Assert.Equal(HttpStatusCode.Unauthorized, await Push("not-a-token"));
        var wrongAud = s.Idp.SignRaw(new JsonObject { ["iss"] = s.Idp.Issuer, ["sub"] = "ana", ["aud"] = "other-service", ["sid"] = "x", ["exp"] = s.Now.AddMinutes(1).ToUnixTimeSeconds(), ["spaces"] = new JsonObject { [Slice.Space] = "rw" } });
        Assert.Equal(HttpStatusCode.Unauthorized, await Push(wrongAud));
        var parts = s.AnaPhone.AccessToken.Split('.');
        var escalated = parts[0] + "." + B64.Enc(System.Text.Encoding.UTF8.GetBytes(
            ((JsonObject)JsonNode.Parse(B64.Dec(parts[1]))!).Also(o => o["sub"] = "mai-casa").ToJsonString())) + "." + parts[2];
        Assert.Equal(HttpStatusCode.Unauthorized, await Push(escalated));   // claims changed, signature kept
        // a token nobody renewed dies at exp (+30 s skew) even if its session was never revoked: the hard upper bound of every window
        s.T.Clock.Advance(s.Idp.AccessTtl + TimeSpan.FromSeconds(31));
        Assert.Equal(HttpStatusCode.Unauthorized, await Push(s.AnaPhone.AccessToken));
    }

    // ===== 4. revocation =====

    [Fact]
    public async Task Revocation_OfMaisCredential_StopsWritesWithinTheWindow_AndNothingIsWritten()
    {
        var s = await NewAsync();
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/antes.md", "gravada com credencial valida"))));
        s.T.Model.Then(Text("ok"));
        Assert.Equal("done", await RunAsync(s, "rev-1", "Mai/antes.md"));   // also primes the resolver's revocation-feed cache at t0
        Assert.Single(await s.Notes(s.AnaPhone.AccessToken));

        // the owner revokes Mai's worker session at t0+1s
        s.T.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(s.Idp.RevokeSession("mai-casa", NativeLogin.SessionId(s.MaiWorker.AccessToken)));

        // DOCUMENTED WEAKNESS: inside the window the resource server still holds a fresh feed, so the old token still works (not instant)
        s.T.Clock.Advance(TimeSpan.FromSeconds(1));
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/na-janela.md", "ainda aceita dentro da janela"))));
        s.T.Model.Then(Text("ok"));
        Assert.Equal("done", await RunAsync(s, "rev-2", "Mai/na-janela.md"));

        // STATED BOUND: any write at or after revocation + FeedMaxAge (+1 s margin) is rejected. The feed was last fetched at or before the
        // revocation, so the next validation after that point must refetch and see the revoked sid.
        s.T.Clock.Advance(s.Window + TimeSpan.FromSeconds(1));
        var before = (await s.Notes(s.AnaPhone.AccessToken)).Count;
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/depois.md", "nao pode chegar"))));
        s.T.Model.Then(Text("tentei"));
        var id = s.Submit("rev-3", "Mai/depois.md")["id"]!.ToString();
        await s.T.Drain();
        var job = s.Job(id);
        Assert.NotEqual("done", job["state"]!.ToString());
        Assert.Equal(["Mai/depois.md"], job["missing_artifacts"]!.AsArray().Select(m => m!.ToString()));
        Assert.Contains("numa_access_denied", job["artifacts"]!.AsArray().Single()!["outcome"]!.ToString());
        Assert.Equal(before, (await s.Notes(s.AnaPhone.AccessToken)).Count);
        Assert.DoesNotContain(await s.Notes(s.AnaPhone.AccessToken), n => n["key"]!.GetValue<string>() == "Mai/depois.md");

        // the revoked credential cannot be renewed either: the helper fails closed and the secret keeps the dead token
        Assert.Throws<OAuthError>(() => s.RenewMaiToken());
    }

    [Fact]
    public async Task Revocation_OfAPersonsDevice_StopsThatDeviceOnly()
    {
        var s = await NewAsync();
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/nota.md", "v1"))));
        s.T.Model.Then(Text("ok"));
        Assert.Equal("done", await RunAsync(s, "dev-1", "Mai/nota.md"));
        var seen = (await s.Notes(s.AnaPhone.AccessToken)).Single();     // primes the feed cache at t0

        s.T.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(s.Idp.RevokeSession("ana", NativeLogin.SessionId(s.AnaPhone.AccessToken)));    // "lost phone"
        Assert.False(s.Idp.RevokeSession("mallory", NativeLogin.SessionId(s.AnaLaptop.AccessToken)));   // nobody else can revoke her devices

        s.T.Clock.Advance(s.Window + TimeSpan.FromSeconds(1));
        var (phone, _) = await s.PersonEdits(s.AnaPhone.AccessToken, seen, "edicao do aparelho perdido", "op-lost");
        Assert.Equal(HttpStatusCode.Unauthorized, phone);
        Assert.Equal("v1", (await s.Notes(s.AnaLaptop.AccessToken)).Single()["body"]!.GetValue<string>());   // the write did not land
        var (laptop, ok) = await s.PersonEdits(s.AnaLaptop.AccessToken, seen, "edicao do notebook", "op-laptop");
        Assert.Equal(HttpStatusCode.OK, laptop);
        Assert.Equal("accepted", ok!["outcome"]!.ToString());
        Assert.Throws<OAuthError>(() => s.Idp.Refresh(Idp.Client, s.AnaPhone.RefreshToken));       // the lost phone cannot mint new tokens
        s.Idp.Refresh(Idp.Client, s.AnaLaptop.RefreshToken);                                         // the laptop can
    }

    [Fact]
    public async Task Revocation_OfTheLink_IsImmediateInMai_Unlike_TheTokenWindow()
    {
        var s = await NewAsync();
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/x.md", "nao deve sair"))));
        s.T.Model.Then(Text("ok"));
        var id = s.Submit("link-1", "Mai/x.md")["id"]!.ToString();           // queued, durable, not yet run
        s.T.Do("numa.links.revoke", new() { ["id"] = s.Link });
        await s.T.Drain();
        Assert.NotEqual("done", s.Job(id)["state"]!.ToString());
        Assert.Empty(await s.Notes(s.AnaPhone.AccessToken));
        Ex.Throws(() => s.Submit("link-2", "Mai/y.md"), "link_revoked");
    }

    // ===== 5. durability =====

    [Fact]
    public async Task Durable_ServerRestart_MaiRestart_AndIdempotentResubmission()
    {
        var s = await NewAsync();
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/a.md", "a"))));
        s.T.Model.Then(Text("ok"));
        var id = s.Submit("dur-1", "Mai/a.md")["id"]!.ToString();
        await s.T.Drain();
        Assert.Equal("done", s.Job(id)["state"]!.ToString());
        var seq = s.Job(id)["artifacts"]!.AsArray()[0]!["seq"]!.GetValue<long>();

        await s.Host.RestartAsync();                                          // sync authority restarts on the same SQLite file and port
        var notes = await s.Notes(s.AnaPhone.AccessToken);
        Assert.Equal(seq, notes.Single()["seq"]!.GetValue<long>());

        var p2 = new Institution.Core.Application.Platform(new Institution.Core.Application.PlatformOptions { DataDir = s.T.Dir }, s.T.Clock);   // Mai restarts on its data dir
        var again = (JsonObject)p2.Execute(p2.Authenticate(s.T.OwnerToken)!, "numa.jobs.get", new() { ["id"] = id })!;
        Assert.Equal("done", again["state"]!.ToString());

        var dup = s.Submit("dur-1", "Mai/a.md");                              // same key, same spec: the same job, no second run, no second write
        Assert.True(dup["duplicate"]?.GetValue<bool>());
        await s.T.Drain();
        Assert.Single(await s.Notes(s.AnaPhone.AccessToken));
    }

    // ===== 6. loopback only, scripted only =====

    [Fact]
    public async Task EverythingStayedOnLoopback_AndTheModelWasScripted()
    {
        var s = await NewAsync();
        s.T.Model.Then(Calls_(("numa.notes.write", s.Write("Mai/l.md", "l"))));
        s.T.Model.Then(Text("ok"));
        Assert.Equal("done", await RunAsync(s, "loop-1", "Mai/l.md"));
        Assert.NotEmpty(s.Guard.Seen);
        Assert.All(s.Guard.Seen, r => Assert.Contains(" 127.0.0.1/", r));
        Assert.Equal(0, s.Guard.Refused);
        Assert.NotEmpty(s.T.Model.Calls);                                     // the scripted adapter answered; no real provider exists in this process
        using var h = new HttpClient(s.Guard.Handler());
        await Assert.ThrowsAsync<HttpRequestException>(() => h.GetAsync("https://example.com/", Ct));   // the guard really refuses non-loopback
    }
}

internal static class Ext { public static T Also<T>(this T x, Action<T> a) { a(x); return x; } }
