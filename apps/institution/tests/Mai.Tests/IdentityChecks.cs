using System.Net;
using Ecosystem.Identity.Client;
using Mai.Client;

internal sealed partial class Fixture
{
    // Only inject failures into the read-only proof. All command requests
    // still go through the ordinary product fixture, without any replay.
    private sealed class ProbeFaults(Fixture issuer) : DelegatingHandler(issuer)
    {
        internal readonly Queue<HttpStatusCode> Faults = new();
        internal int Probes;
        internal readonly TaskCompletionSource Consumed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool PauseRotation;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath == "/api/v1/whoami")
            {
                Check(request.Method == HttpMethod.Get, "identity check is read-only");
                Probes++;
                if (Faults.TryDequeue(out var status)) return new HttpResponseMessage(status);
            }
            var response = await base.SendAsync(request, ct);
            if (PauseRotation && request.RequestUri.AbsolutePath.EndsWith("/token", StringComparison.Ordinal))
            {
                PauseRotation = false;
                Consumed.SetResult();
                await Release.Task.WaitAsync(ct);
            }
            return response;
        }
    }

    private static async Task CheckMessagesIdentity(IRefreshTokenStore store)
    {
        var issuer = new Fixture(solo: true);
        using var transport = new ProbeFaults(issuer);
        Identity Open() => new(issuer.Instance, store, issuer.Browser, transport);
        using var first = Open();
        transport.Faults.Enqueue(HttpStatusCode.Unauthorized);
        var inbox = await first.ConnectAsync(true, default);
        Check(transport.Probes == 2 && issuer.Visits == 1 && issuer.Renewals == 1 &&
            issuer.Revocations == 0 && store.Load() != null, "one renewal and complete identity recheck");

        var privateStore = (IPrivateDraftStore)store;
        privateStore.WriteDrafts("pending");
        transport.Faults.Enqueue(HttpStatusCode.Unauthorized);
        transport.Faults.Enqueue(HttpStatusCode.ServiceUnavailable);
        try { await inbox.ListAsync(default); throw new Exception("missing identity accepted"); }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.ServiceUnavailable) { }
        Check(issuer.Renewals == 2 && issuer.Revocations == 0 && issuer.Commands == 0 &&
            privateStore.ReadDrafts() == "pending", "failed proof cannot read, send or destroy the session");
        await inbox.ListAsync(default);

        // Both views opened the same encrypted record before either restored it.
        using var second = Open();
        using var third = Open();
        transport.PauseRotation = true;
        var restoring = second.ConnectAsync(false, default);
        await transport.Consumed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        second.Dispose();
        var replacement = third.ConnectAsync(false, default);
        transport.Release.SetResult();
        try { await restoring; throw new Exception("closed view regained access"); }
        catch (OperationCanceledException) { }
        await replacement;
        Check(issuer.Visits == 1 && issuer.Renewals == 4 && privateStore.ReadDrafts() == "pending",
            "restored views consume successive refresh credentials");

        int probes = transport.Probes;
        transport.Faults.Enqueue(HttpStatusCode.Forbidden);
        try { await third.ConnectAsync(false, default); throw new Exception("denied binding accepted"); }
        catch (UnauthorizedAccessException) { }
        Check(transport.Probes == probes + 1 && issuer.Renewals == 4 && issuer.Revocations == 1 &&
            store.Load() == null && privateStore.ReadDrafts() == null, "403 ends session without retry");

        using var refused = Open();
        var reopened = await refused.ConnectAsync(true, default);
        probes = transport.Probes;
        var commands = issuer.Commands;
        transport.Faults.Enqueue(HttpStatusCode.Unauthorized);
        transport.Faults.Enqueue(HttpStatusCode.Unauthorized);
        try { await reopened.ListAsync(default); throw new Exception("second rejection accepted"); }
        catch (UnauthorizedAccessException) { }
        Check(transport.Probes == probes + 2 && issuer.Renewals == 5 && issuer.Revocations == 2 &&
            issuer.Commands == commands && store.Load() == null, "persistent 401 ends session after one renewal");
        Console.WriteLine("PASS Mai identity recheck, transient failure, restored views, denied binding");
    }
}
