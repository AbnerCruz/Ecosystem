using Institution.Server;
using Mai.Client;
using Mai.Context;

internal sealed partial class Fixture
{
    // Only the independent identity authority is synthetic. The server implements
    // the client-facing contract directly in this in-process exercise.
    private sealed class TestAuthority(ConfirmedContext proof, CancellationToken ended) : IContextProof
    {
        public ConfirmedContext Bound { get; } = proof;
        public CancellationToken Ended => ended;
        internal bool Current = true;
        internal int Reads;
        public ConfirmedContext? Revalidate()
        {
            Reads++;
            return Current ? Bound : null;
        }
    }

    private (ContextProfile Config,TestAuthority Auth) TestReader(MessagesBinding binding,CancellationToken ended)
    {
        var viewer = new ContextPerson(binding.Issuer, binding.Subject, Instance, me.PrincipalId);
        var profile = new ContextPolicy(new Uri("https://management.invalid/"), "test-reader", "test-management");
        var proof = new ConfirmedContext(profile, viewer, "session", 1, db.Clock.Now.AddMinutes(5));
        var auth = new TestAuthority(proof, ended);
        var config = new ContextProfile(profile, binding.Issuer, Instance, binding.ClientId, binding.Audience);
        return (config,auth);
    }

    internal IOrganizationView? ReadOnlyBoard(MessagesBinding binding,CancellationToken ended)
    {
        var (config,auth)=TestReader(binding,ended);
        return new ContextAuthority(config.Policy,(_,_)=>ContextQuery.Open(db,config,auth)).Bind(binding,ended);
    }

    internal async Task CheckContext()
    {
        PrepareBoard();
        var binding = Bound(me, "fixture");
        using var management = new CancellationTokenSource();
        var (config,auth)=TestReader(binding,management.Token);
        var profile=config.Policy;
        Check(ContextQuery.Open(db, null, auth) == null, "inactive by default");
        var query = ContextQuery.Open(db, config, auth)!;
        using var end = new CancellationTokenSource();
        var factory = new ContextAuthority(profile, (_, _) => query);
        var view = factory.Bind(binding, end.Token)!;
        Check(auth.Reads == 0, "binding does not trigger a background lookup");
        async Task Unavailable()
        {
            try { await view.ReadAsync(binding, orgRoom, default); }
            catch (UnauthorizedAccessException) { return; }
            throw new InvalidOperationException("Management should be unavailable");
        }
        await Unavailable();
        AuthorizeBoard();
        var before = db.LastEventSeq();
        var work = await view.ReadAsync(binding, orgRoom, default);
        var next = work.Missions.Single(m => m.State == "waiting_dependency");
        Check(work.Name == "Oficina do bairro" && work.Controls == null && work.Missions.Length == 2 &&
            next.Dependencies.SequenceEqual([firstMission]) && work.Missions.Single(m => m.Id == firstMission).Person == peer.PrincipalId &&
            before == db.LastEventSeq(), "scoped read-only board");
        SubmitPhotos();
        var review = await view.ReadAsync(binding, orgRoom, default);
        Check(review.Missions.Single(m => m.Id == next.Id).State == "waiting_dependency", "review is not acceptance");
        AcceptPhotos();
        Check((await view.ReadAsync(binding, orgRoom, default)).Missions.Single(m => m.Id == next.Id).State == "ready",
            "dependency released");
        auth.Current = false;
        await Unavailable();
        auth.Current = true;
        RevokeBoard();
        await Unavailable();
        Check(db.Execute(me, "messages.list", new() { ["conversation_id"] = orgRoom }) != null,
            "chat remains independent");
        management.Cancel();
        Check(!view.Supports(binding, orgRoom) && factory.Bind(binding, end.Token) == null &&
            !end.IsCancellationRequested && ContextQuery.Open(db, config, auth) == null,
            "ending management closes the read session independently of chat");
        Console.WriteLine("PASS context-domain: disabled, grants, scoped board, review -> ready, withdrawal, chat intact");
    }
}
