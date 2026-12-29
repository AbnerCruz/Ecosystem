using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Mai.Context;

namespace Mai.Client;

// The reviewed host owns this separately authenticated handler and its lifetime.
// No Messages handler, credential store or administrative command interface here.
internal abstract class ManagementChannel : HttpMessageHandler
{
    internal abstract ContextHttpProfile Profile { get; }
    internal abstract ContextPerson Viewer { get; }
    internal abstract CancellationToken Ended { get; }
}

// The credential mechanism remains a host decision. This interface cannot initiate
// login or obtain a Messages session. It represents one already admitted reader.
internal interface IManagementAccess
{
    ContextHttpProfile Profile { get; }
    ContextPerson Viewer { get; }
    CancellationToken Ended { get; }
    ValueTask<AuthenticationHeaderValue?> CurrentHeaderAsync(CancellationToken ct);
}

internal sealed class DirectManagementChannel(IManagementAccess access) : ManagementChannel
{
    private readonly HttpMessageInvoker https = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, UseDefaultCredentials = false
    });
    internal override ContextHttpProfile Profile { get; } = access.Profile;
    internal override ContextPerson Viewer { get; } = access.Viewer;
    internal override CancellationToken Ended { get; } = access.Ended;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        bool Current() => Ended.CanBeCanceled && !Ended.IsCancellationRequested &&
            access.Ended == Ended && access.Profile == Profile && access.Viewer == Viewer;
        if (!Current() || !Profile.Valid() || request.Method != HttpMethod.Post ||
            request.RequestUri?.OriginalString != Profile.Target.OriginalString ||
            request.Headers.Host != null || request.Headers.Authorization != null)
            throw new UnauthorizedAccessException();
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended);
        var header = await access.CurrentHeaderAsync(pending.Token).ConfigureAwait(false);
        if (header == null || !Current()) throw new UnauthorizedAccessException();
        request.Headers.Authorization = header;
        try { return await https.SendAsync(request, pending.Token).ConfigureAwait(false); }
        finally { request.Headers.Authorization = null; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) https.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class ContextHttpSession : IContextSession
{
    private readonly ContextHttpProfile profile;
    private readonly ManagementChannel channel;
    public ContextPolicy Policy => profile.Policy;
    public ContextPerson Viewer { get; }
    public CancellationToken Ended { get; }

    private ContextHttpSession(ContextHttpProfile profile, ManagementChannel channel, ContextPerson viewer,
        CancellationToken ended) => (this.profile, this.channel, Viewer, Ended) = (profile, channel, viewer, ended);

    internal static ContextAuthority? Prepare(ContextHttpProfile? profile, ManagementChannel? channel)
    {
        if (profile == null || !profile.Valid() || channel == null || channel.Profile != profile ||
            profile.Policy.Client == MaiProfile.Client || profile.Policy.Audience == MaiProfile.Audience ||
            channel.Viewer.Issuer != profile.Issuer || channel.Viewer.Instance != profile.Instance ||
            !channel.Ended.CanBeCanceled || channel.Ended.IsCancellationRequested) return null;
        var session = new ContextHttpSession(profile, channel, channel.Viewer, channel.Ended);
        return new(profile.Policy, (person, end) =>
            !end.IsCancellationRequested && person == session.Viewer && session.Current() ? session : null);
    }

    private bool Current() => channel.Profile == profile && channel.Viewer == Viewer &&
        Ended.CanBeCanceled && channel.Ended == Ended && !Ended.IsCancellationRequested;

    public async Task<ConversationWork> ReadAsync(string room, CancellationToken ct)
    {
        if (!Current() || string.IsNullOrWhiteSpace(room) || room.Length > 256)
            throw new UnauthorizedAccessException();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended);
        var token = cancel.Token;
        token.ThrowIfCancellationRequested();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new ContextRequest(room), ContextJson.Strict.ContextRequest);
        if (bytes.Length > ContextJson.MaxRequest) throw new InvalidDataException();
        using var request = new HttpRequestMessage(HttpMethod.Post, profile.Target) { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
        using var http = new HttpClient(channel, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = ContextJson.MaxResponse
        };
        using var reply = await http.SendAsync(request, token).ConfigureAwait(false);
        if (reply.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UnauthorizedAccessException();
        if (reply.StatusCode != HttpStatusCode.OK || reply.RequestMessage?.RequestUri != profile.Target ||
            reply.Headers.CacheControl?.NoStore != true || reply.Content.Headers.ContentType?.MediaType != "application/json")
            throw new InvalidDataException();
        var result = JsonSerializer.Deserialize(await reply.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false),
            ContextJson.Strict.ContextResult)?.Data ?? throw new InvalidDataException();
        token.ThrowIfCancellationRequested();
        if (!Current() || result.Viewer != Viewer || result.Room != room) throw new UnauthorizedAccessException();
        return result; // ContextConsultation validates the complete graph before projecting.
    }
}
