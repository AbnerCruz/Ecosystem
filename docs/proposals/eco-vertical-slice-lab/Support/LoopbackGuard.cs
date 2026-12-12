namespace EcoVerticalSliceLab;

/// <summary>
/// The only HTTP handler source Mai may use in this lab: every handler it hands out refuses (throws) any request whose host is not a
/// loopback literal and records every request it lets through. This makes "no network beyond loopback" an assertion, not a promise.
/// No proxy, no redirects. Handlers are disposed by the HttpClient that owns them, so each call to <see cref="Handler"/> returns a new one.
/// </summary>
public sealed class LoopbackGuard
{
    private readonly List<string> _seen = [];
    private int _refused;
    public IReadOnlyList<string> Seen { get { lock (_seen) return _seen.ToList(); } }
    public int Refused => Volatile.Read(ref _refused);

    public HttpMessageHandler Handler() => new Guarded(this);

    private sealed class Guarded : DelegatingHandler
    {
        private readonly LoopbackGuard _g;
        public Guarded(LoopbackGuard g) { _g = g; InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false }; }

        private void Check(HttpRequestMessage r)
        {
            var host = r.RequestUri?.Host;
            if (host is not ("127.0.0.1" or "[::1]" or "::1")) { Interlocked.Increment(ref _g._refused); throw new HttpRequestException($"loopback guard: refused host '{host}'"); }
            lock (_g._seen) _g._seen.Add($"{r.Method} {r.RequestUri!.Host}{r.RequestUri.AbsolutePath}");
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct) { Check(request); return base.Send(request, ct); }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { Check(request); return base.SendAsync(request, ct); }
    }
}
