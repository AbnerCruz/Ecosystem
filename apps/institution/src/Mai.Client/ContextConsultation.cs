using Mai.Context;

namespace Mai.Client;

internal sealed record ContextAuthority(ContextPolicy Expected,Func<ContextPerson,CancellationToken,IContextSession?> Open)
{
    internal IOrganizationView? Bind(MessagesBinding account,CancellationToken ended)
    {
        if(ended.IsCancellationRequested || !ended.CanBeCanceled ||
            !Expected.Origin.IsAbsoluteUri || Expected.Origin.Scheme!=Uri.UriSchemeHttps ||
            Expected.Origin.UserInfo!="" || Expected.Origin.PathAndQuery!="/" || Expected.Origin.Fragment!="" ||
            !Valid(Expected.Client) || Expected.Client==MaiProfile.Client || Expected.Client==account.ClientId ||
            !Valid(Expected.Audience) || Expected.Audience==Expected.Client || Expected.Audience==MaiProfile.Audience ||
            Expected.Audience==account.Audience) return null;
        var person=new ContextPerson(account.Issuer,account.Subject,account.InstanceId,account.PrincipalId);
        var session=Open(person,ended);
        if(session==null || session.Viewer!=person || session.Policy!=Expected ||
            !session.Ended.CanBeCanceled || session.Ended.IsCancellationRequested || ended.IsCancellationRequested) return null;
        return new ContextConsultation(account,person,Expected,session,ended);
    }

    private static bool Valid(string value)=>!string.IsNullOrWhiteSpace(value) && !value.Any(char.IsWhiteSpace);
}

internal sealed class ContextConsultation(MessagesBinding account,ContextPerson viewer,ContextPolicy expected,
    IContextSession session,CancellationToken ended) : IOrganizationView
{
    // A pending receipt is scoped to this admitted session, room and organization.
    private OpenMission? proposal;
    internal CancellationToken Revoked {get;}=session.Ended;
    public bool Supports(MessagesBinding binding,string room)=>binding==account && !ended.IsCancellationRequested &&
        !Revoked.IsCancellationRequested && session.Viewer==viewer && session.Policy==expected &&
        session.Ended==Revoked && !string.IsNullOrWhiteSpace(room);

    public Task<OrgView> ReadAsync(MessagesBinding binding,string room,CancellationToken ct)=>Read(binding,room,null,ct);
    public Task<OrgView> ReadGuidanceAsync(MessagesBinding binding,string room,string mission,CancellationToken ct)=>
        Read(binding,room,mission,ct);
    public Task<OrgView> ReadResultAsync(MessagesBinding binding,string room,string mission,CancellationToken ct)=>
        Read(binding,room,null,ct,mission);
    internal Task<OrgView> ReadProfileAsync(MessagesBinding binding,string room,string agent,CancellationToken ct)=>
        Read(binding,room,null,ct,profileId:agent);
    private async Task<OrgView> Read(MessagesBinding binding,string room,string? mission,CancellationToken ct,string? resultId=null,string? profileId=null)
    {
        if(!Supports(binding,room)) throw new UnauthorizedAccessException();
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(ct,ended,Revoked);
        pending.Token.ThrowIfCancellationRequested();
        var work=profileId!=null ? await session.ProfileAsync(room,profileId,pending.Token)
            : resultId!=null ? await session.ResultAsync(room,resultId,pending.Token)
            : mission==null ? await session.ReadAsync(room,pending.Token)
            : await session.GuidanceAsync(room,mission,pending.Token);
        pending.Token.ThrowIfCancellationRequested();
        if(!Supports(binding,room) || work.Room!=room || work.Viewer!=viewer) throw new UnauthorizedAccessException();
        var (people,missions)=Project(work);
        pending.Token.ThrowIfCancellationRequested();
        if(resultId!=null)
            return new(binding,room,work.Name,people,missions,null)
                {ResultParts=work.Missions.SingleOrDefault(m=>m.Id==resultId)?.Parts};
        if(mission!=null)
        {
            var target=work.Missions.SingleOrDefault(m=>m.Id==mission);
            if(target?.Guidance==null) throw new InvalidDataException();
            return new(binding,room,work.Name,people,missions,null){Guidance=target.Guidance};
        }
        var edits=session as IRenameSession;
        var canRename=edits?.CanRenameAsync(work,pending.Token);
        var assign=session as IHumanAssignmentSession;
        var canAssign=assign?.CanAssignAsync(work,pending.Token);
        OpenMission? offer=null;
        if(session is IOpenMissionSession commands && await commands.CanCreateAsync(work,pending.Token))
        {
            if(proposal==null || proposal.Room!=room || proposal.Organization!=work.OrganizationId)
                proposal=new(room,work.OrganizationId,commands,ended);
            offer=proposal;
        }
        if(canRename==null || !await canRename) edits=null;
        if(canAssign==null || !await canAssign) assign=null;
        pending.Token.ThrowIfCancellationRequested();
        if(!Supports(binding,room)) throw new UnauthorizedAccessException();
        return new(binding,room,work.Name,people,missions,Controls:null) { Proposal=offer, Assignments=assign, Renames=edits };
    }

    internal static (OrgMember[] People,OrgMission[] Missions) Project(ConversationWork work)
    {
        work.Validate();
        var names=work.Members.ToDictionary(m=>m.Id,m=>m.Name,StringComparer.Ordinal);
        var missions=new List<OrgMission>();
        foreach(var m in work.Missions)
        {
            var name=m.Responsible!=null?names[m.Responsible]:
                m.HiddenResponsible?"Responsável indisponível":"Sem responsável";
            missions.Add(new(m.Id,m.Title,"",m.State,name,[..m.Dependencies],m.Version,m.Responsible,m.HiddenResponsible,0,"",Observation:m.Run,HasGuidance:m.HasGuidance,HasResult:m.HasResult));
        }
        return (work.Members.Select(m=>new OrgMember(m.Id,m.Name,m.Role,HumanCandidate:m.HumanCandidate,Agent:m.Agent)).ToArray(),missions.ToArray());
    }
}
