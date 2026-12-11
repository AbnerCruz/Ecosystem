using System.Net;
using Urbe.Core.Assistant;
using Urbe.Core.Mai;
using Urbe.Core.Sync;
using Urbe.Core.Tests.Sync;

namespace Urbe.Core.Tests.Review;

/// <summary>REVISAO-ADVERSARIAL-1 (same-family review, not the independent review of protocol 10.5): bounded buffering of server answers, and an open finding.</summary>
public sealed class AdversarialReview1HttpTests
{
    /// <summary>An answer that never ends (zeros) and counts what was pulled from it.</summary>
    private sealed class EndlessContent(long total) : HttpContent
    {
        public long Served;
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Stream CreateContentReadStream(CancellationToken ct) => new Endless(this, total);
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new Endless(this, total));
        protected override void SerializeToStream(Stream stream, TransportContext? context, CancellationToken ct)
        {
            var chunk = new byte[81920];
            while (Served < total) { var n = (int)Math.Min(chunk.Length, total - Served); stream.Write(chunk, 0, n); Served += n; }
        }
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var chunk = new byte[81920];
            while (Served < total) { var n = (int)Math.Min(chunk.Length, total - Served); await stream.WriteAsync(chunk.AsMemory(0, n)); Served += n; }
        }
        private sealed class Endless(EndlessContent owner, long total) : Stream
        {
            public override int Read(byte[] buffer, int offset, int count)
            {
                var n = (int)Math.Min(count, total - owner.Served);
                if (n <= 0) return 0;
                Array.Clear(buffer, offset, n);
                owner.Served += n;
                return n;
            }
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                var n = (int)Math.Min(buffer.Length, total - owner.Served);
                if (n <= 0) return ValueTask.FromResult(0);
                buffer.Span[..n].Clear();
                owner.Served += n;
                return ValueTask.FromResult(n);
            }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
    }

    private sealed class Handler(EndlessContent content) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct) => new(HttpStatusCode.OK) { Content = content };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }

    [Fact]
    public void ASyncAnswerIsNeverBufferedWithoutALimit()
    {
        var content = new EndlessContent(400L << 20);
        var http = new HttpClient(new Handler(content)) { BaseAddress = new Uri("https://sync.exemplo.com/") };
        var authority = new HttpSyncAuthority(http, "s", () => "t");
        string err = ""; try { authority.Pull(null, 10); } catch (Exception e) { err = e.GetType().Name + e.Message; }
        Assert.True(content.Served < (200L << 20), "bytes pulled from one answer: " + content.Served + " " + err);
    }

    [Fact]
    public async Task AMaiAnswerIsNeverBufferedWithoutALimit()
    {
        var content = new EndlessContent(100L << 20);
        var http = new HttpClient(new Handler(content)) { BaseAddress = new Uri("https://mai.exemplo.com/") };
        var client = new HttpMaiClient(http, () => new MaiConnection("https://mai.exemplo.com", "t", "l", "a"));
        try { await client.ListAsync(TestContext.Current.CancellationToken); } catch (Exception) { }
        Assert.True(content.Served < (50L << 20), "bytes pulled from one answer: " + content.Served);
    }

    private sealed class PageAuthority(SyncPullPage page) : ISyncAuthority
    {
        public SyncPushResult Push(SyncPushRequest request) => throw new IOException("offline");
        public SyncPullPage Pull(string? cursor, int limit) => page;
    }

    /// <summary>OPEN finding (not fixed: it changes the "nothing of a bad page is applied" contract). One delta the server accepted but this
    /// replica's reader refuses stops the whole pull forever: the good notes after it never arrive.</summary>
    [Fact(Skip = "OPEN: poison delta blocks the pull (REVISAO-ADVERSARIAL-1 finding 7); the assertion below fails today")]
    public void OneMalformedDeltaDoesNotBlockTheNotesAfterIt()
    {
        var good = "olá";
        var page = new SyncPullPage([
            new SyncDelta(1, "doc_bad", SyncRevision.Of(".urbe/x.md", "x"), ".urbe/x.md", false, "x"),
            new SyncDelta(2, "doc_good", SyncRevision.Of("Notas/b.md", good), "Notas/b.md", false, good)], "c1.2", false);
        var vault = new InMemorySyncVault();
        var engine = new SyncEngine(new MemoryAssistantStorage(), vault, new PageAuthority(page));
        try { engine.Pull(); } catch (SyncProtocolException) { }
        Assert.NotNull(vault.Find("doc_good"));
    }
}
