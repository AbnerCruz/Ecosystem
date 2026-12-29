using System.Net;
using System.Text.Json;
using Institution.Server;
using Mai.Client;
using Mai.Context;
using Microsoft.AspNetCore.Http;

internal sealed partial class Fixture
{
    // Only the HTTP boundary is bridged in memory. No listener, DNS, IAM or token.
    private sealed class MemoryChannel(ContextHttpProfile profile, ContextPerson person, CancellationToken ended,
        RequestDelegate handle) : ManagementChannel
    {
        internal override ContextHttpProfile Profile => profile;
        internal override ContextPerson Viewer => person;
        internal override CancellationToken Ended => ended;
        internal int Requests;
        internal string? LastRoom;
        internal int LastStatus;
        internal long BodyLength;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            var target = request.RequestUri!;
            Check(target == Profile.Target && request.Headers.Authorization == null &&
                request.Headers.CacheControl?.NoStore == true, "only the dedicated channel is used");
            var input = await request.Content!.ReadAsByteArrayAsync(ct);
            using var body = JsonDocument.Parse(input);
            LastRoom = body.RootElement.EnumerateObject().Single().Name == "conversation_id"
                ? body.RootElement.GetProperty("conversation_id").GetString() : null;
            var ctx = new DefaultHttpContext { RequestAborted = ct };
            ctx.Request.Scheme = target.Scheme;
            ctx.Request.Host = new HostString(target.Authority);
            ctx.Request.Path = target.AbsolutePath;
            ctx.Request.QueryString = new QueryString(target.Query);
            ctx.Request.Method = request.Method.Method;
            ctx.Request.ContentType = request.Content.Headers.ContentType!.ToString();
            ctx.Request.ContentLength = input.Length;
            using var source = new MemoryStream(input);
            using var result = new MemoryStream();
            ctx.Request.Body = source;
            ctx.Response.Body = result;
            await handle(ctx);
            LastStatus = ctx.Response.StatusCode;
            BodyLength = result.Length;
            var reply = new HttpResponseMessage((HttpStatusCode)LastStatus)
                { RequestMessage = request, Content = new ByteArrayContent(result.ToArray()) };
            reply.Headers.Add("Cache-Control", ctx.Response.Headers.CacheControl.ToString());
            if (ctx.Response.ContentType != null) reply.Content.Headers.Add("Content-Type", ctx.Response.ContentType);
            return reply;
        }
    }

    private sealed record InactiveAccess(ContextHttpProfile Profile, ContextPerson Viewer,
        CancellationToken Ended) : IManagementAccess
    {
        public ValueTask<System.Net.Http.Headers.AuthenticationHeaderValue?> CurrentHeaderAsync(CancellationToken ct)
            => ValueTask.FromResult<System.Net.Http.Headers.AuthenticationHeaderValue?>(null);
    }

    internal async Task CheckContextHttp()
    {
        PrepareBoard();
        AuthorizeBoard();
        var binding = Bound(me, "fixture");
        var viewer = new ContextPerson(binding.Issuer, binding.Subject, Instance, me.PrincipalId);
        var policy = new ContextPolicy(new Uri("https://fixture.invalid/"), "lab-reader", "lab-consultation");
        var target = new ContextHttpProfile(policy, new Uri(policy.Origin, "fixture"), binding.Issuer, Instance);
        var config = new ContextProfile(policy, binding.Issuer, Instance, binding.ClientId, binding.Audience);
        using var management = new CancellationTokenSource();
        using var chatSession = new CancellationTokenSource();
        var auth = new TestAuthority(new ConfirmedContext(policy, viewer, "fixture", 1,
            db.Clock.Now.AddMinutes(5)), management.Token);
        var available = true;
        Task<IContextProof?> Resolve(HttpContext _, CancellationToken ct) =>
            Task.FromResult<IContextProof?>(available ? auth : null);
        Check(ContextHttpHandler.Prepare(db, null, config, Resolve) == null &&
            ContextHttpHandler.Prepare(db, target, config, null) == null, "no implicit listener or authority");
        var handler = ContextHttpHandler.Prepare(db, target, config, Resolve)!;
        using var channel = new MemoryChannel(target, viewer, management.Token, handler);
        Check(ContextHttpSession.Prepare(null, channel) == null &&
            ContextHttpSession.Prepare(target, null) == null, "no implicit client");
        using (var inactive = new DirectManagementChannel(new InactiveAccess(target, viewer, management.Token)))
        {
            var closed = ContextHttpSession.Prepare(target, inactive)!.Bind(binding, chatSession.Token)!;
            try { await closed.ReadAsync(binding, orgRoom, default); throw new InvalidOperationException("no credential"); }
            catch (UnauthorizedAccessException) { }
        }
        var factory = ContextHttpSession.Prepare(target, channel)!;
        var view = factory.Bind(binding, chatSession.Token)!;
        Check(channel.Requests == 0, "binding is offline");
        var result = await view.ReadAsync(binding, orgRoom, default);
        Check(channel.Requests == 1 && channel.LastRoom == orgRoom && channel.LastStatus == 200 &&
            result.Missions.Length == 2 && result.Controls == null &&
            result.Missions.Single(m => m.State == "waiting_dependency").Dependencies.SequenceEqual([firstMission]),
            "HTTP JSON round trip over the real domain");
        available = false;
        try { await view.ReadAsync(binding, orgRoom, default); throw new InvalidOperationException("expected withdrawal"); }
        catch (UnauthorizedAccessException) { }
        Check(channel.Requests == 2 && channel.LastStatus == 401 && channel.BodyLength == 0 &&
            !chatSession.IsCancellationRequested, "withdrawal: no data, fallback or chat logout");
        management.Cancel();
        Check(!view.Supports(binding, orgRoom), "management ended");
        Console.WriteLine("PASS context-http: inactive, no credential -> no send, room-only POST, scoped JSON, 401 empty, independent chat");
    }
}
