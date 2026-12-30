using System.Text.Json;
using Ecosystem.Identity.Client;

namespace Mai.Client;

// Host storage is local, encrypted and excluded from backups. Erasing the session
// also invalidates drafts. This slot never holds history or an access token.
public interface IPrivateDraftStore
{
    string? ReadDrafts();
    void WriteDrafts(string? json);
}

internal sealed record Citation(string Author, string Body);
internal sealed record Draft(string Text, Citation? Citation, string? Attempt,int Start=0,int End=0,PdfPart? Pdf=null,string? Audience=null,TextInsertion? Insertion=null, ReplyTarget? Request=null);
internal sealed record Reading(string Message,long Sequence,long Seen,bool Tail,double Top=0);

internal sealed partial class DraftBook(IPrivateDraftStore store, MessagesBinding account, Guid session)
{
    private sealed record Snapshot(MessagesBinding Account, Guid Session, Dictionary<string,Draft> Items,
        Bookmark[]? Bookmarks=null, Dictionary<string,Reading>? Positions=null,string[]? Pins=null,Creation? PendingRoom=null,
        string[]? Viewed=null,Dictionary<string,WorkPlan>? Plans=null,
        Dictionary<string,Dictionary<string,ReviewDraft>>? Reviews=null,Dictionary<string,MissionLocation>? Locations=null,
        Dictionary<string,Dictionary<string,TextAttachment>>? MissionFiles=null,
        MissionIntent[]? PendingMissions=null,string? OrganizationName=null,WorkPlan? SoloPlan=null,Star[]? Stars=null);

    private Dictionary<string,Dictionary<string,ReviewDraft>> _reviews=new();
    internal Dictionary<string,ReviewDraft> Reviews(string room)=>new(_reviews.GetValueOrDefault(room)??[]);
    internal bool SaveReviews(string room,Dictionary<string,ReviewDraft> drafts)
    {
        if(_items==null || !_listed.Contains(room)) return false;
        var prior=_reviews;
        _reviews=new(prior);
        try
        {
            if(drafts.Count==0) _reviews.Remove(room);
            else _reviews[room]=drafts.ToDictionary(p=>p.Key,p=>p.Value.Pack());
            // Leave space for message drafts, plans and reading positions.
            if(_reviews.Values.SelectMany(roomDrafts=>roomDrafts.Values)
                .Sum(d=>(d.Images?.Sum(bytes=>(long)(bytes?.Length??0))??0)+(d.Photos?.Values.Sum(b=>(long)b.Length)??0))>576*1024 ||
                JsonSerializer.SerializeToUtf8Bytes(_reviews).Length>768*1024) throw new IOException();
            Write(_items,Bookmarks,_positions,_pins);
            return true;
        }
        catch(Exception e) when(e is not OutOfMemoryException) { _reviews=prior; return false; }
    }

    // Local read markers only. They cannot identify a user-visible task,
    // recover a grant, or supply status when the live query is unavailable.
    private HashSet<string> _viewed=new(StringComparer.Ordinal);
    internal bool Unseen(Request request)=>request.Update is {} key && !_viewed.Contains(key);

    internal void MarkViewed(string room,string message,MessagesInbox.Work work)
    {
        if (!Bookmarks.Any(b=>b.Room==room && b.Message==message) ||
            Request.Fingerprint(room,message,work) is not {} key || _viewed.Contains(key)) return;
        SaveMarkers(_viewed.TakeLast(99).Append(key).ToHashSet(StringComparer.Ordinal));
    }

    internal void RetainVisible(IEnumerable<string?> updates)
    {
        if (_viewed.Count==0) return;
        var live=updates.OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (_viewed.IsSubsetOf(live)) return;
        live.IntersectWith(_viewed);
        SaveMarkers(live);
    }

    private void SaveMarkers(HashSet<string> markers)
    {
        if (_items==null) return;
        var previous=_viewed;
        _viewed=markers;
        try { Write(_items,Bookmarks,_positions,_pins); }
        catch (Exception e) when(e is not OutOfMemoryException)
        {
            // A failed optional write must not hide an update or lose a draft.
            _viewed=previous;
        }
    }

    internal string? OrganizationName { get; private set; }
    internal bool SaveOrganizationName(string? value)
    {
        if (_items==null || value!=null && !Creation.Printable(value,80)) return false;
        var prior=OrganizationName;
        if (prior==value) return true;
        OrganizationName=value;
        try { Write(_items,Bookmarks,_positions,_pins); return true; }
        catch(Exception e) when(e is not OutOfMemoryException) { OrganizationName=prior; return false; }
    }

    internal bool UnsavedRoom {get;private set;}
    internal Creation? PendingRoom {get; private set;}
    internal void StoreCreation(Creation? plan)
    {
        var receipt=plan is {Room:not null} && PendingRoom is {Room:null} && (plan with {Room=null})==PendingRoom;
        if (_items==null || plan is { Valid:false } || plan?.Room!=null && PendingRoom==null ||
            PendingRoom!=null && plan!=null && PendingRoom!=plan && !receipt)
            throw new InvalidOperationException();
        var last=PendingRoom;
        PendingRoom=plan;
        try { Write(_items,Bookmarks,_positions,_pins); UnsavedRoom=false; }
        // Never retry creation in this process once the service has returned an ID.
        catch { if(receipt) UnsavedRoom=true; else PendingRoom=last; throw; }
    }
    private HashSet<string> _pins=new(StringComparer.Ordinal);
    internal bool Pinned(string room)=>_pins.Contains(room);
    internal void TogglePin(string room)
    {
        if (_items==null) throw new InvalidOperationException();
        var next=new HashSet<string>(_pins,StringComparer.Ordinal);
        if (!next.Add(room)) next.Remove(room);
        Write(_items,Bookmarks,_positions,next);
        _pins=next;
    }
    private Dictionary<string,Reading> _positions=new(StringComparer.Ordinal);
    internal Reading? Position(string room)=>_positions.GetValueOrDefault(room);
    internal Bookmark[] Bookmarks { get; private set; }=[];
    private readonly Dictionary<string,string> _snippets=new(StringComparer.Ordinal);
    internal string? Snippet(string message)=>_snippets.GetValueOrDefault(message);
    internal void Remember(Bookmark anchor,string excerpt)
    {
        if (Bookmarks.Contains(anchor)) _snippets[anchor.Message]=excerpt;
    }
    private Dictionary<string,Draft>? _items;

    private HashSet<string> _listed=new(StringComparer.Ordinal);
    // Reading positions, pinned conversations and bookmarks alone need no confirmation.
    internal bool HasMissionFiles=>_missionFiles.Values.Any(files=>files.Count!=0);
    internal string? ExitWarning(bool openDraft)
    {
        Snapshot? saved=null;
        if (_items==null && store.ReadDrafts() is {} json)
        {
            saved=JsonSerializer.Deserialize<Snapshot>(json,new JsonSerializerOptions { AllowDuplicateProperties=false });
            if(saved?.Account!=account || saved.Session!=session) throw new UnauthorizedAccessException();
        }
        var loss=new List<string>();
        if(HasPlans || saved?.SoloPlan!=null || saved?.Plans?.Count>0) loss.Add("os planos pessoais");
        if(openDraft || (_items??saved?.Items)?.Count>0 || OrganizationName!=null || saved?.OrganizationName!=null ||
            PendingRoom!=null || saved?.PendingRoom!=null) loss.Add("os rascunhos");
        if((saved?.Reviews??_reviews).Values.Any(r=>r.Count!=0)) loss.Add("as revisões locais");
        if((saved?.MissionFiles??_missionFiles).Values.Any(f=>f.Count!=0)) loss.Add("os anexos de missão");
        if((saved?.PendingMissions??_pendingMissions).Length!=0) loss.Add("a opção de retomar a criação de missões");
        if(loss.Count==0) return null;
        var items=loss.Count==1?loss[0]:string.Join(", ",loss.SkipLast(1))+" e "+loss[^1];
        return "Sair apaga "+items+" desta conta neste aparelho.";
    }

    internal void Restore(MessagesInbox inbox, IReadOnlyList<MessagesInbox.Entry> rooms)
    {
        var items = _items;
        if (items == null)
        {
            items = new(StringComparer.Ordinal);
            if (store.ReadDrafts() is { } json)
            {
                var saved = JsonSerializer.Deserialize<Snapshot>(json,
                    new JsonSerializerOptions { AllowDuplicateProperties = false });
                if (saved?.Account != account || saved.Session != session || saved.Items == null)
                    throw new UnauthorizedAccessException();
                if (saved.PendingRoom is { Valid:false }) throw new InvalidDataException();
                PendingRoom=saved.PendingRoom;
                OrganizationName=saved.OrganizationName is {} name && Creation.Printable(name,80) ? name : null;
                if (saved.Viewed is {Length:<=100} seen)
                    _viewed=seen.Where(x=>x is {Length:64} && x.All(char.IsAsciiHexDigit)).ToHashSet(StringComparer.Ordinal);
                _soloPlan=saved.SoloPlan?.Checked();
                if (saved.Plans!=null)
                {
                    foreach(var plan in saved.Plans.Values) plan.Checked();
                    _plans=saved.Plans;
                }
                _reviews=saved.Reviews??new();
                _locations=saved.Locations??new();
                _missionFiles=saved.MissionFiles??new();
                _pendingMissions=saved.PendingMissions??[];
                if(_pendingMissions.Any(m=>m is not { Valid:true }) ||
                    _pendingMissions.DistinctBy(m=>(m.Room,m.Scope)).Count()!=_pendingMissions.Length)
                    throw new InvalidDataException();
                items = saved.Items;
                Bookmarks = saved.Bookmarks ?? [];
                _stars=(saved.Stars??[]).Where(s=>s is { Sequence:>0,Room:{Length:>0},Message:{Length:>0} }).ToHashSet();
                _pins=new(saved.Pins ?? [],StringComparer.Ordinal);
                _positions = saved.Positions ?? new(StringComparer.Ordinal);
            }
        }
        var membership = rooms.Select(r=>r.Id).ToHashSet(StringComparer.Ordinal);
        // conversations.list returns at most 300. Retain encrypted personal
        // work at the cap, but only hydrate it in a currently listed room.
        // Receipts and task anchors always require a live visible room.
        bool partial=rooms.Count>=300;
        var allowed = partial ? items : items.Where(pair=>membership.Contains(pair.Key)).ToDictionary();
        var retained=Bookmarks.Where(b=>membership.Contains(b.Room)).ToArray();
        var positions=partial ? _positions : _positions.Where(p=>membership.Contains(p.Key)).ToDictionary();
        var pins=partial ? _pins : _pins.Where(membership.Contains).ToHashSet(StringComparer.Ordinal);
        var plans=partial ? _plans : _plans.Where(pair=>membership.Contains(pair.Key)).ToDictionary();
        var lostReviews=!partial && _reviews.Keys.Any(id=>!membership.Contains(id));
        if(lostReviews) _reviews=_reviews.Where(pair=>membership.Contains(pair.Key)).ToDictionary();
        var lostLocations=!partial && _locations.Keys.Any(id=>!membership.Contains(id));
        if(lostLocations) _locations=_locations.Where(pair=>membership.Contains(pair.Key)).ToDictionary();
        var lostFiles=!partial && _missionFiles.Keys.Any(id=>!membership.Contains(id));
        if(lostFiles) _missionFiles=_missionFiles.Where(pair=>membership.Contains(pair.Key)).ToDictionary();
        var lostIntents=!partial && _pendingMissions.Any(m=>!membership.Contains(m.Room));
        if(lostIntents) _pendingMissions=_pendingMissions.Where(m=>membership.Contains(m.Room)).ToArray();
        var lostStars=!partial && _stars.RemoveWhere(s=>!membership.Contains(s.Room))>0;
        if (lostStars || lostIntents || lostFiles || lostLocations || lostReviews || plans.Count!=_plans.Count || pins.Count!=_pins.Count || allowed.Count!=items.Count || retained.Length!=Bookmarks.Length || positions.Count!=_positions.Count)
            Write(allowed,retained,positions,pins,plans);
        _plans=plans;
        _pins=pins;
        _positions=positions;
        Bookmarks=retained;
        ForgetMissing(retained);
        foreach (var room in rooms)
        {
            if (_listed.Contains(room.Id)) continue;
            var chat=inbox.Open(room);
            if (allowed.TryGetValue(room.Id, out var draft)) chat.Restore(draft);
            if (positions.TryGetValue(room.Id,out var position)) chat.Seen=position.Seen;
        }
        _listed=membership;
        _items = allowed;
    }

    internal void Save(string id, Draft? draft, Reading? reading=null,Bookmark? receipt=null)
    {
        if (_items == null) throw new InvalidOperationException();
        if (receipt!=null && (receipt.Room!=id || !_listed.Contains(id))) throw new InvalidOperationException();
        if (receipt==null && _items.GetValueOrDefault(id)==draft && (reading==null || reading==Position(id))) return;
        var positions=_positions;
        if (reading!=null) positions=new Dictionary<string,Reading>(_positions) { [id]=reading };
        var next = new Dictionary<string,Draft>(_items);
        if (draft == null) next.Remove(id);
        else next[id]=draft;
        // Commit the pointer and clear the outbox in the same journal write.
        // Failure leaves both the previous journal and the in-memory retry intact.
        var anchors=receipt==null ? Bookmarks : Bookmarks.Prepend(receipt).DistinctBy(b=>b.Message).ToArray();
        Write(next,anchors,positions,_pins);
        Bookmarks=anchors;
        _positions=positions;
        _items = next;
    }

    // Only pointers to the participant's own messages. No execution state,
    // agent identity, message body or authorization is restored from disk.
    private void ForgetMissing(Bookmark[] retained)
    {
        var ids=retained.Select(b=>b.Message).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _snippets.Keys.Where(id=>!ids.Contains(id)).ToArray()) _snippets.Remove(id);
    }

    internal bool Track(string room, IEnumerable<Line> lines, Dictionary<string,List<MessagesInbox.Work>> live)
    {
        if (_items==null) return false;
        bool resolved=false;
        var anchors=Bookmarks.ToDictionary(b=>b.Message);
        foreach (var line in lines.Where(l=>l.Mine))
        {
            // A confirmed send can leave the recent window before the first successful poll.
            // Bind only to the exact own row. Its timestamp proves no execution.
            if (anchors.TryGetValue(line.Id,out var prior) && (prior.Room!=room || prior.Sequence!=line.Sequence))
                throw new InvalidDataException();
            if (prior==null && !live.ContainsKey(line.Id)) continue;
            resolved |= prior is {At.Length:0} && line.At.Length>0;
            anchors[line.Id]=new(room,line.Id,line.Sequence,line.At);
            if (!live.ContainsKey(line.Id)) continue;
            _snippets[line.Id]=SharedConversation.Excerpt(line.Body);
        }
        // v1 is only a window. Absence cannot invalidate an older verified
        // pointer. Keep no old snippet, state, grant or executable action.
        var visible=live.Keys.Where(anchors.ContainsKey).Select(id=>anchors[id]).ToArray();
        var next=visible.Concat(anchors.Values.Where(b=>!live.ContainsKey(b.Message))).ToArray();
        // A resume, even inside the same room, invalidates the previous
        // pause marker. Only reconcile after a successful live read.
        RetainVisible(visible.SelectMany(b=>live[b.Message].Select(w=>Request.Fingerprint(b.Room,b.Message,w))));
        ForgetMissing(visible);
        if (Bookmarks.SequenceEqual(next)) return false;
        Write(_items,next,_positions,_pins);
        Bookmarks=next;
        return resolved;
    }

    private void Write(Dictionary<string,Draft> entries,Bookmark[] bookmarks,Dictionary<string,Reading> positions,HashSet<string> pins,
        Dictionary<string,WorkPlan>? plans=null)
        => store.WriteDrafts(_stars.Count==0 && _pendingMissions.Length==0 && _missionFiles.Count==0 && _locations.Count==0 && _reviews.Count==0 && entries.Count==0 && bookmarks.Length==0 && positions.Count==0 && pins.Count==0 && PendingRoom==null && OrganizationName==null && _soloPlan==null && (plans??_plans).Count==0 ? null :
            JsonSerializer.Serialize(new Snapshot(account,session,entries,bookmarks,positions,pins.ToArray(),PendingRoom,bookmarks.Length>0 && _viewed.Count>0 ? _viewed.ToArray() : null,plans??_plans,_reviews.Count==0?null:_reviews,_locations.Count==0?null:_locations,
                _missionFiles.Count==0?null:_missionFiles,_pendingMissions.Length==0?null:_pendingMissions,OrganizationName,_soloPlan,_stars.Count==0?null:_stars.ToArray())));
}
