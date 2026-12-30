namespace Mai.Client;

// No general command, scope, principal creation, activation, model endpoint or
// credential is accepted. Every choice must resolve again at commit time.
internal enum OrgOp { Rename, CreateUnit, Team, Link, CreateAgent, EditAgent,
    CreateMission, EditMission, Assign, Depend, Submit, Accept, Return, Revoke, RemoveTools, Join, Leave, Transfer, CancelMission, Replan, CreateChild, PlanResource, RemoveResource, Recover }
internal sealed class MissingDelivery() : OrgConflict("Inclua o resultado e uma evidência em texto.")
{
    internal static bool Valid(string result,string evidence)=>Creation.Printable(result,500) &&
        Creation.Printable(evidence,300) && !evidence.StartsWith("art_",StringComparison.Ordinal);
}
internal sealed record OrgVariant(string Item,long Round,string Result,string Evidence,string? Capture=null)
{
    // Original content travels only on upload, never in the mission JSON.
    [System.Text.Json.Serialization.JsonIgnore] public byte[]? Upload {get;init;}
}
internal sealed record OrgPick(string Item,long Round,string Comment);
internal sealed record OrgAdjustment(long Round,string Note,OrgPick[]? Picks=null);
internal sealed record OrgDelivery(string Mission,string Result,string Evidence,string Feedback,bool SafeToAccept,
    long Round,OrgAdjustment[] Previous,OrgVariant[]? Options=null,OrgPick[]? Decision=null)
{
    internal OrgVariant[] Latest => (Options??[]).GroupBy(v=>v.Item).Select(g=>g.Last()).ToArray();
}
internal sealed record OrgLink(string Person,string Role);
internal sealed record OrgRestriction(OrgOp Op,string Id,string Person,string Label,long Version);
internal sealed record OrgProfile(string Id,long Version,string Instructions,long Revision,string Model)
{
    internal string Preference=>Model.Length==0?"Sem modelo preferido":"Modelo preferido · "+Model;
    internal string Summary=>$"Instruções v{Revision}\n{Preference}";
}
internal sealed record OrgSeat(string Id,string Person,string Role,string? Until)
{
    internal string Label=>Role=="member"?"Integrante":Role;
}
internal sealed record OrgUnit(string Id,string Name,string[] Missions,OrgSeat[] Seats)
{
    internal bool Includes(string person)=>Seats.Any(s=>s.Person==person);
    internal bool ContainsRole(string person,string role)=>Seats.Any(s=>s.Person==person &&
        string.Equals(s.Role.Trim().Normalize(),role.Trim().Normalize(),StringComparison.OrdinalIgnoreCase));
}
internal sealed record OrgControls(string Revision,OrgOp[] Allowed,OrgUnit[] Units,bool LinkFull,OrgLink[] Links,
    OrgProfile[] Profiles,string[] Humans,string[] Editable,string[]? Resources,OrgDelivery[] Deliveries,OrgRestriction[] Restrictions,string[] Reviewers)
{
    internal Dictionary<string,string> PartialFiles {get;init;}=new();
    internal string[] Unconfirmed {get;init;}=[];
    internal string[] Recoverable {get;init;}=[];
}
internal sealed record OrgChange(Guid Key,string Revision,OrgOp Op,string Target="",
    string Name="",string Detail="",string Model="",string Choice="",OrgVariant[]? Items=null,OrgPick[]? Picks=null,int? Priority=null,string? Instructions=null,string? Due=null,ResourcePlan? Plan=null);
internal sealed record OrgReceipt(string Id,string Digest);
internal class OrgConflict(string message) : Exception(message);
internal interface IOrganizationActions : IOrganizationView
{
    Task<byte[]> CaptureAsync(MessagesBinding account,string room,string mission,string hash,CancellationToken ct);
    Task<OrgReceipt> ApplyAsync(MessagesBinding account,string room,OrgChange change,CancellationToken ct);
}

internal static class MissionPlan
{
    internal static DateOnly? Deadline(this OrgMission m)
    {
        if(DateOnly.TryParseExact(m.Due,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out var day)) return day;
        return DateTimeOffset.TryParse(m.Due,System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out var at)?DateOnly.FromDateTime(at.LocalDateTime):null;
    }

    internal static string ShortDate(this DateOnly day)=>day.ToString("dd/MM/yyyy",System.Globalization.CultureInfo.InvariantCulture);
    internal static string DayKey(this DateOnly day)=>day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);

    internal static bool Closed(this OrgMission m)=>m.State is "done" or "failed" or "cancelled";
    internal static bool Lost(this OrgMission m)=>m.State is "cancelled" or "failed";

    // A cancelled dependency never becomes done. Keep that distinction from ordinary waiting.
    internal static HashSet<string> Impact(this OrgView data,IEnumerable<string> roots)
    {
        var affected=roots.ToHashSet();
        for(bool changed=true;changed;)
        {
            changed=false;
            foreach(var m in data.Missions)
                if(!m.Closed() && m.Dependencies.Any(affected.Contains)) changed|=affected.Add(m.Id);
        }
        return affected;
    }

    internal static HashSet<string> Blocked(this OrgView data)=>data.Impact(data.Missions
        .Where(m=>m.Lost() || m.State=="blocked").Select(m=>m.Id));

    internal static bool CanReplace(this OrgView data,OrgMission m)=>m.State=="waiting_dependency" &&
        m.Dependencies.Any(id=>data.Missions.Any(d=>d.Id==id && d.Lost())) &&
        data.Controls is {} c && c.Editable.Contains(m.Id) && c.Allowed.Contains(OrgOp.Replan) &&
        (m.Person==null || c.Allowed.Contains(OrgOp.Assign)) &&
        (!c.Units.Any(u=>u.Missions.Contains(m.Id)) || c.Allowed.Contains(OrgOp.Team));

    internal static IEnumerable<OrgMission> Alternatives(this OrgView data,OrgMission m)
    {
        var exclude=data.Impact([m.Id]);
        exclude.UnionWith(data.Blocked());
        exclude.UnionWith(m.Dependencies);
        return data.Missions.Where(d=>!exclude.Contains(d.Id) && !d.Dependencies.Contains(""));
    }
}
