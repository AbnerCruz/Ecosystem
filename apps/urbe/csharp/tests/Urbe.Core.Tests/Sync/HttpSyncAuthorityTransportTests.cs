using System.Net;
using System.Text;
using System.Text.Json;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests.Sync;

public sealed class HttpSyncAuthorityTransportTests
{
    // Same transport contract as the mobile handler: synchronous Send is not supported.
    private sealed class AsyncOnlyHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync)
        : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new PlatformNotSupportedException("This handler accepts SendAsync only.");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            sendAsync(request, cancellationToken);
    }

    [Fact]
    public async Task PushAndPullUseAnAsyncOnlyTransport()
    {
        const string path = "Curso.md";
        const string body = "# Aula\n";
        var revision = SyncRevision.Of(path, body);
        var opId = Guid.NewGuid();
        var calls = new List<HttpMethod>();
        using var http = new HttpClient(new AsyncOnlyHandler(async (request, ct) =>
        {
            await Task.Delay(1, ct).ConfigureAwait(false);
            calls.Add(request.Method);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("test-token", request.Headers.Authorization?.Parameter);
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("/eco-sync/v1/spaces/lab/push", request.RequestUri?.AbsolutePath);
                using var sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct).ConfigureAwait(false));
                Assert.Equal(opId, sent.RootElement.GetProperty("opId").GetGuid());
                Assert.Equal(body, sent.RootElement.GetProperty("body").GetString());
                return Json(new { outcome = "accepted", receipt = new { seq = 1, revision } });
            }
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/eco-sync/v1/spaces/lab/pull?limit=10&type=numa.note", request.RequestUri?.PathAndQuery);
            return Json(new
            {
                deltas = new[] { new { seq = 1, recordId = "note-A", revision, key = path, deleted = false, body } },
                nextCursor = "c1.1",
                hasMore = false,
            });
        })) { BaseAddress = new Uri("http://sync.invalid/"), Timeout = TimeSpan.FromSeconds(5) };
        var authority = new HttpSyncAuthority(http, "lab", () => "test-token");
        var testCancellation = TestContext.Current.CancellationToken;

        var success = await Task.Run(() => authority.Push(new SyncPushRequest(
            "replica-A", opId, "note-A", SyncOperationKind.Edit, null, path, SyncRevision.HashContent(body), body)), testCancellation);
        Assert.Equal(new SyncReceipt(opId, "note-A", SyncReceiptOutcome.Accepted, revision, 1),
            Assert.IsType<SyncPushResult.Accepted>(success).Receipt);
        var page = await Task.Run(() => authority.Pull(null, 10), testCancellation);
        Assert.Equal(new SyncDelta(1, "note-A", revision, path, false, body), Assert.Single(page.Deltas));
        Assert.Equal("c1.1", page.NextCursor);
        Assert.Equal(new[] { HttpMethod.Post, HttpMethod.Get }, calls);
    }

    [Fact]
    public async Task HttpClientTimeoutRemainsTransportTimeoutOnAsyncOnlyTransport()
    {
        using var http = new HttpClient(new AsyncOnlyHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            throw new InvalidOperationException("An infinite delay should only end through cancellation.");
        })) { BaseAddress = new Uri("http://sync.invalid/"), Timeout = TimeSpan.FromMilliseconds(100) };
        var authority = new HttpSyncAuthority(http, "lab", () => null);

        var failure = await Assert.ThrowsAsync<TimeoutException>(() => Task.Run(
            () => authority.Pull(null, 10), TestContext.Current.CancellationToken));
        Assert.IsAssignableFrom<TaskCanceledException>(failure.InnerException);
    }

    private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
    };
}
