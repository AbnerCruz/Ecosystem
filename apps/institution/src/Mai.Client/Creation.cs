using System.Text.Json.Nodes;

namespace Mai.Client;

internal sealed record Contact(string Id,string Name,string Kind);
internal sealed record Creation(string Title,Contact[] People,string Key,string? Room=null)
{
    internal string Kind=>People.Length==1 ? "direct" : "group";
    internal static bool Printable(string s,int max)=>s.Length<=max && !string.IsNullOrWhiteSpace(s) &&
        s==s.Trim() && !s.Any(c=>char.IsControl(c) || c is '\u2028' or '\u2029' ||
            char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format);
    internal bool Valid=>(Room==null || MessagesInbox.KeyPart(Room)) && Title!=null && Printable(Title,200) && Guid.TryParseExact(Key,"N",out var key) && key!=Guid.Empty &&
        People is {Length:>0 and <=16} && People.All(p=>p!=null && p.Id!=null && p.Name!=null) &&
        People.DistinctBy(p=>p.Id).Count()==People.Length;
}

// Optional narrow contract. No global principals list, typed IDs, administrative
// endpoint, or authority inferred from another chat. The v1 host advertises neither.
internal sealed partial class MessagesInbox
{
    internal async Task<bool> CreationAvailableAsync(CancellationToken ct)
    {
        var capabilities=await DiscoverAsync(ct);
        return capabilities.Creation;
    }

    internal async Task<Contact[]> ContactsAsync(CancellationToken ct)
    {
        if (!await CreationAvailableAsync(ct)) throw new InvalidOperationException();
        var access=await AuthorizeAsync(ct);
        var result=await RequestAsync("commands/conversations.contacts",access,new(),null,ct);
        if (result["data"] is not JsonArray rows || rows.Count>300) throw new InvalidDataException();
        var contacts=new List<Contact>();
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in rows)
        {
            if (node is not JsonObject row || StringField(row,"id") is not {} id || !KeyPart(id) ||
                id==Participant || !ids.Add(id) || StringField(row,"name") is not {} name ||
                !Creation.Printable(name,100) || StringField(row,"kind") is not ("human" or "agent"))
                throw new InvalidDataException();
            contacts.Add(new(id,name,StringField(row,"kind")!));
        }
        return contacts.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal async Task<Entry> CreateAsync(Creation plan,CancellationToken ct)
    {
        if (!plan.Valid) throw new InvalidDataException();
        if(plan.Room!=null)
        {
            if(Drafts.PendingRoom!=plan) throw new InvalidOperationException();
            if(Drafts.UnsavedRoom) throw new InvalidOperationException();
            return await OpenReceiptAsync(plan,ct);
        }
        var current=await ContactsAsync(ct);
        if (!plan.People.All(current.Contains)) throw new InvalidOperationException();
        var access=await AuthorizeAsync(ct);
        var args=new JsonObject { ["title"]=plan.Title,["kind"]=plan.Kind,
            ["participants"]=new JsonArray(plan.People.Select(p=>(JsonNode?)p.Id).ToArray()) };
        var result=await RequestAsync("commands/conversations.create",access,args,"mai-room:"+plan.Key,ct,
            ()=>Drafts.StoreCreation(plan));
        if (result["data"] is not JsonObject row || StringField(row,"id") is not {} id || !KeyPart(id))
            throw new InvalidDataException();
        ct.ThrowIfCancellationRequested();
        Ended.ThrowIfCancellationRequested();
        var issued=plan with {Room=id};
        Drafts.StoreCreation(issued);
        return await OpenReceiptAsync(issued,ct);
    }

    private async Task<Entry> OpenReceiptAsync(Creation plan,CancellationToken ct)
    {
        // A receipt alone is insufficient. Require current membership in the
        // returned room and verify its title before discarding the pending key.
        var rooms=await ListAsync(ct);
        ct.ThrowIfCancellationRequested();
        Ended.ThrowIfCancellationRequested();
        if(Drafts.PendingRoom!=plan) throw new InvalidOperationException();
        Drafts.Restore(this,rooms);
        var match=rooms.SingleOrDefault(e=>e.Id==plan.Room && e.Title==plan.Title) ?? throw new InvalidDataException();
        Drafts.StoreCreation(null);
        return match;
    }
}
