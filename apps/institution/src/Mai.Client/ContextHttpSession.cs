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
// login or obtain a Messages session. Each instance represents one admitted port only.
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

    public Task<ConversationWork> ReadAsync(string room, CancellationToken ct)=>Read(room,null,ct);
    public Task<ConversationWork> GuidanceAsync(string room,string mission,CancellationToken ct)=>Read(room,mission,ct);
    public Task<ConversationWork> ResultAsync(string room,string mission,CancellationToken ct)=>Read(room,null,ct,mission);
    public Task<ConversationWork> ProfileAsync(string room,string agent,CancellationToken ct)=>Read(room,null,ct,profileId:agent);
    private async Task<ConversationWork> Read(string room,string? mission,CancellationToken ct,string? resultId=null,string? profileId=null)
    {
        if (!Current() || string.IsNullOrWhiteSpace(room) || room.Length > 256)
            throw new UnauthorizedAccessException();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended);
        var token = cancel.Token;
        token.ThrowIfCancellationRequested();
        string? cursor=profile.DirectoryV2 ? "":null;
        var members=new List<VisibleMember>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var missions=new List<VisibleMission>();
        var missionIds=new HashSet<string>(StringComparer.Ordinal);
        (string Org,string Name,string Stamp)? expected=null;
        bool tasks=false;
        while(true)
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new ContextRequest(room){
                GuidanceMission=mission,ResultMission=resultId,DirectoryCursorV2=cursor},ContextJson.Strict.ContextRequest);
            var reply=JsonSerializer.Deserialize(await Post(bytes,null,token,candidates:true,profileId:profileId).ConfigureAwait(false),
                ContextJson.Strict.ContextResult) ?? throw new InvalidDataException();
            var data=reply.Data;
            if(data.Viewer!=Viewer || data.Room!=room || data.Members.Any(m=>m.Agent?.Queries!=null && m.Id!=profileId))
                throw new UnauthorizedAccessException();
            if(profile.DirectoryV2!=(reply.DirectoryV2!=null)) throw new InvalidDataException();
            if(reply.DirectoryV2 is not {} page) return data;
            expected??=(data.OrganizationId,data.Name,page.Stamp);
            if(page.Stamp is not {Length:64} || expected!=(data.OrganizationId,data.Name,page.Stamp) ||
                data.Complete!=(page.Next==null) || page.Next is "" || page.Next==cursor ||
                data.Members.Length+data.Missions.Length>DirectoryPageV2.Size) throw new InvalidDataException();
            if(page.Missions)
            {
                if(members.Count==0 || data.Members.Length!=0 || page.Start!=missions.Count ||
                    data.Missions.Length==0 && !data.Complete || data.Missions.Any(m=>!missionIds.Add(m.Id)))
                    throw new InvalidDataException();
                tasks=true;
                missions.AddRange(data.Missions);
            }
            else
            {
                if(tasks || data.Complete || data.Missions.Length!=0 || data.Members.Length==0 ||
                    page.Start!=members.Count || data.Members.Any(m=>!seen.Add(m.Id))) throw new InvalidDataException();
                members.AddRange(data.Members);
            }
            if(data.Complete)
            {
                // Only a fully assembled, scope-checked graph may reach searches, assignment or navigation.
                var all=data with {Members=members.OrderBy(m=>m.Name,StringComparer.Ordinal)
                    .ThenBy(m=>m.Id,StringComparer.Ordinal).ToArray(),Missions=missions.ToArray(),AssembledRoster=true};
                all.Validate();
                return all;
            }
            cursor=page.Next;
        }
    }

    private async Task<byte[]> Post(byte[] bytes, Guid? key, CancellationToken token, bool candidates=false,string? profileId=null)
    {
        if (!Current()) throw new UnauthorizedAccessException();
        if (bytes.Length > ContextJson.MaxRequest) throw new InvalidDataException();
        using var request = new HttpRequestMessage(HttpMethod.Post, profile.Target) { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        if (candidates)
        {
            request.Headers.Add(ContextJson.ResultHeader, "1");
            request.Headers.Add(ContextJson.GuidanceHeader, "1");
            request.Headers.Add(ContextJson.CandidateHeader, "1");
            request.Headers.Add(ContextJson.CompareHeader, "1");
            if(profileId is {Length:>0 and <=256} && profileId.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                request.Headers.Add(ContextJson.ProfileHeader,profileId);
            request.Headers.Add(ContextJson.AgentHeader, "1");
            request.Headers.Add(ContextJson.VersionHeader, "1");
        }
        if (key.HasValue) request.Headers.Add("Idempotency-Key", key.Value.ToString("N"));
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
        var response = await reply.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!Current()) throw new UnauthorizedAccessException();
        return response;
    }

    // Optional composition for one host-selected room. A missing or withdrawn
    // command channel never upgrades the reader or disables consultation.
    internal static ContextAuthority? PrepareCreation(CreationPort port, ManagementChannel read,
        ManagementChannel write, string room, string org, bool allowAssignment=false, bool allowRename=false)
    {
        var reader = Prepare(port.Reader, read);
        if (reader == null || !port.Valid(MaiProfile.Client, MaiProfile.Audience) ||
            write.Profile != port.Writer || write.Viewer != read.Viewer || !write.Ended.CanBeCanceled ||
            write.Ended.IsCancellationRequested) return reader;
        var writer = new ContextHttpSession(port.Writer, write, write.Viewer, write.Ended);
        return new(reader.Expected, (person, end) => reader.Open(person, end) is ContextHttpSession active
            ? new Creation(active, writer, room, org, allowAssignment, allowRename) : null);
    }

    private sealed class Creation(ContextHttpSession reader, ContextHttpSession writer, string room, string org, bool allowAssignment, bool allowRename)
        : IOpenMissionSession, IHumanAssignmentSession, IRenameSession
    {
        public ContextPolicy Policy => reader.Policy;
        public ContextPerson Viewer => reader.Viewer;
        public CancellationToken Ended => reader.Ended;
        public Task<ConversationWork> ReadAsync(string id, CancellationToken ct) => reader.ReadAsync(id, ct);

        public Task<ConversationWork> ProfileAsync(string room,string agent,CancellationToken ct)=>reader.ProfileAsync(room,agent,ct);
        public Task<ConversationWork> ResultAsync(string room,string mission,CancellationToken ct)=>reader.ResultAsync(room,mission,ct);
        public Task<ConversationWork> GuidanceAsync(string room,string mission,CancellationToken ct)=>reader.GuidanceAsync(room,mission,ct);
        public Task<bool> CanCreateAsync(ConversationWork work, CancellationToken ct) => Probe(work, false, ct);
        public Task<bool> CanAssignAsync(ConversationWork work, CancellationToken ct) => Probe(work, true, ct);
        public Task<bool> CanRenameAsync(ConversationWork work, CancellationToken ct) =>
            allowRename && work.Missions.Any(m=>m.State=="open" && m.Version>0 && m.Responsible==null && !m.HiddenResponsible)
                ? Probe(work,false,ct,rename:true) : Task.FromResult(false);
        private async Task<bool> Probe(ConversationWork work, bool assign, CancellationToken ct, bool rename=false)
        {
            if (assign && (!allowAssignment || !work.Members.Any(m=>m.HumanCandidate))) return false;
            if (work.Room != room || work.OrganizationId != org || work.Viewer != Viewer) return false;
            // Keep the optional probe inside the board's 12 s deadline even
            // after a slow read (10 s). Never retry a write automatically.
            using var probe = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probe.CancelAfter(TimeSpan.FromSeconds(1));
            try { return await Send(null, null, probe.Token, assign, checkRename:rename) == null; }
            catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested) { return false; }
        }

        public async Task<string> CreateAsync(string id, Guid intent, string title, CancellationToken ct)
        {
            if (id != room || intent == Guid.Empty || title == null || !Mai.Client.Creation.Printable(title, 100))
                throw new InvalidOperationException();
            return await Send(intent, title, ct) ?? throw new InvalidDataException();
        }

        public async Task<string> AssignAsync(string id, Guid key, HumanAssignment choice, CancellationToken ct)
        {
            if (!allowAssignment || id != room || key == Guid.Empty) throw new UnauthorizedAccessException();
            var result = await Send(key, null, ct, false, choice);
            return result == choice.Mission ? result : throw new InvalidDataException();
        }

        public async Task<string> RenameAsync(string id, Guid key, MissionRename change, CancellationToken ct)
        {
            if (!allowRename || id!=room || key==Guid.Empty) throw new UnauthorizedAccessException();
            var result=await Send(key,null,ct,rename:change);
            return result==change.Mission ? result : throw new InvalidDataException();
        }

        private async Task<string?> Send(Guid? key, string? title, CancellationToken ct,
            bool checkAssignment=false, HumanAssignment? assignment=null, bool checkRename=false, MissionRename? rename=null)
        {
            using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended, writer.Ended);
            pending.Token.ThrowIfCancellationRequested();
            if (!reader.Current() || writer.Viewer != Viewer) throw new UnauthorizedAccessException();
            var binding = MissionPost.Fingerprint(Viewer);
            var body = JsonSerializer.SerializeToUtf8Bytes(new MissionPost(room, org, binding, title)
                { CheckAssignment=checkAssignment, Assignment=assignment, CheckRename=checkRename, Rename=rename },
                ContextJson.Strict.MissionPost);
            var reply = JsonSerializer.Deserialize(await writer.Post(body, key, pending.Token), ContextJson.Strict.MissionReply);
            pending.Token.ThrowIfCancellationRequested();
            if (!reader.Current() || reply == null || reply.Binding != binding || reply.ConversationId != room ||
                reply.OrganizationId != org || reply.Key != key ||
                (key.HasValue ? string.IsNullOrWhiteSpace(reply.MissionId) : reply.MissionId != null))
                throw new InvalidDataException();
            return reply.MissionId;
        }
    }
}

// Supplied only by a verified installation. The host owns the lifetime of its
// dedicated channels. No channel is obtained from a Messages session or a URI in chat.
internal sealed record ManagementHost(ContextHttpProfile Reader, ManagementChannel Read,
    ManagementHost.MissionPort? Missions = null)
{
    internal sealed record MissionPort(ContextHttpProfile Writer, ManagementChannel Write,
        string Room, string Organization, bool AllowHumanAssignment=false, bool AllowRename=false);

    internal static ManagementFactory? Select(string instance, ManagementHost? host)
    {
        if (host == null || host.Reader.Instance != instance || host.Reader.Issuer != MaiProfile.Issuer ||
            !host.Reader.Valid()) return null;
        return (account, ended) =>
        {
            if (ended.IsCancellationRequested || account.InstanceId != instance || account.Issuer != MaiProfile.Issuer ||
                account.ClientId != MaiProfile.Client || account.Audience != MaiProfile.Audience ||
                account.Origin != new Uri("https://" + MaiProfile.Host + "/")) return null;
            var reader = ContextHttpSession.Prepare(host.Reader, host.Read);
            if (reader == null) return null;
            if (host.Missions is {} port && !string.IsNullOrWhiteSpace(port.Room) &&
                !string.IsNullOrWhiteSpace(port.Organization))
            {
                try
                {
                    return ContextHttpSession.PrepareCreation(new(host.Reader, port.Writer), host.Read,
                        port.Write, port.Room, port.Organization, port.AllowHumanAssignment, port.AllowRename)?.Bind(account, ended);
                }
                catch (Exception e) when (e is not OutOfMemoryException) { /* Reader remains independent. */ }
            }
            return reader.Bind(account, ended);
        };
    }
}
