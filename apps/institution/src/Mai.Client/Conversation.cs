using System.Text.Json.Nodes;

namespace Mai.Client;

// Scoped capability over the MAI profile, independent of a plain send.
// A restored target identifies an attempt. It never supplies authority.
internal sealed record ReplyTarget(string Agent,string Name,long Revision,string? Policy=null);
internal sealed record ReplyPort(MessagesBinding Account,string Room,ReplyTarget Target,CancellationToken Revoked,
    Func<string,string,CancellationToken,Task<JsonNode>> Request);
public sealed partial class MainView
{
    internal Func<MessagesBinding,string,CancellationToken,ReplyPort?>? ReplyRequests { get; init; }
}
internal sealed record Outgoing(string Body,string RequestId,ReplyTarget? Request=null);

internal sealed record Line(string Id, long Sequence, string Sender, string Author, bool Agent, bool Mine, string Body, string At, Reference? Document,bool Plain=false);
internal enum Direction { Latest, Older, Newer }
internal sealed record Page(List<Line> Lines, bool More);

internal sealed class SharedConversation(string id, SharedConversation.Command execute, CancellationToken ended, MessagesInbox inbox)
{
    internal delegate Task<JsonNode?> Command(string name, JsonObject args, string? key, CancellationToken ct, Action? dispatching = null);
    internal string Draft = "";
    internal PdfPart? Pdf;
    internal TextInsertion? Insertion;
    internal string? Audience;
    internal bool HasDraft=>Pdf!=null || !string.IsNullOrWhiteSpace(Draft) || Quote!=null;
    internal Outgoing? Pending;
    private Bookmark? _receipt;
    internal long Seen;
    internal int Start,End;
    internal Line? Last;
    internal Citation? Quote;
    // Only the original attempt may carry its legacy body. New filenames
    // live exclusively behind the protected metadata read.
    private string Text=>Pdf==null ? Draft.Trim() :
        ((Pdf.Revision==null ? "PDF · "+Pdf.Name : PdfPart.Kind(Pdf.Name)=="PNG" ? "Imagem" : "PDF")
         +"\n\n"+Draft.Trim()).Trim();
    private string Body => Quote == null ? Text : $"> {Quote.Author}: {Quote.Body}\n\n{Text}";
    internal bool FitsWith(string text) => text.Length<=100000 &&
        text.Trim().Length+(Pdf==null ? 0 : Pdf.Revision==null ? 8+Pdf.Name.Length : 8)+(Quote==null ? 0 : 6+Quote.Author.Length+Quote.Body.Length)<=100000;
    internal bool Fits => FitsWith(Draft);

    internal void Restore(Draft saved)
    {
        if (saved.Text is not { Length: <= 100000 } ||
            saved.Attempt != null && !Guid.TryParseExact(saved.Attempt, "N", out _)) throw new InvalidDataException();
        Draft=saved.Text;
        Start=Math.Clamp(saved.Start,0,Draft.Length);
        End=Math.Clamp(saved.End,0,Draft.Length);
        Quote=saved.Citation;
        Pdf=saved.Pdf;
        Audience=saved.Audience;
        Insertion=saved.Insertion?.Matches(Draft)==true ? saved.Insertion : null;
        if (Pdf!=null && !Pdf.Valid()) throw new InvalidDataException();
        // A quotation can make an editable draft too long to send. Only a
        // previously dispatched body must already fit the wire contract.
        if (Quote is { Author.Length: > 111 } or { Body.Length: > 111 } || saved.Attempt!=null && !Fits)
            throw new InvalidDataException();
        if (saved.Request is {} request && (saved.Attempt==null || Pdf!=null || Quote!=null ||
            request.Revision<1 || !MessagesInbox.KeyPart(request.Agent) || !Creation.Printable(request.Name,200)))
            throw new InvalidDataException();
        if (saved.Attempt != null) Pending = new(Body,saved.Attempt,saved.Request);
    }

    internal void Flush(Reading? reading=null)
    {
        ended.ThrowIfCancellationRequested();
        if (Draft.Length==0 && Pdf==null && Quote==null) Audience=null;
        inbox.Drafts.Save(id, Draft.Length==0 && Quote==null && Pdf==null ? null : new Draft(Draft,Quote,Pending?.RequestId,Start,End,Pdf,Audience,Insertion,Pending?.Request),reading,_receipt);
        _receipt=null;
    }

    internal void Clear()
    {
        Start=End=0;
        Draft = "";
        Pending = null;
        Last = null;
        _receipt=null;
        Quote = null;
        Pdf = null;
        Insertion=null;
        Audience=null;
        Seen = 0;
    }

    internal async Task<long> SendAsync(CancellationToken ct,IConversationFiles? files,ReplyPort? port=null,ReplyTarget? request=null)
    {
        ended.ThrowIfCancellationRequested();
        // Participant v1 cannot condition delivery on a membership revision.
        // Never dispatch a quote, including a restored pre-upgrade attempt.
        if (Quote!=null) throw new InvalidOperationException();
        var text = Draft.Trim();
        if (text.Length == 0 && Pdf==null) throw new InvalidDataException();
        var body = Body;
        if (!Fits || Pending != null && (Pending.Body != body || Pending.Request!=request)) throw new InvalidDataException();
        var delivery = Pending ?? new Outgoing(body,Guid.NewGuid().ToString("N"),request);
        void PrepareSend()
        {
            // Commit the exact body and key before any bytes can leave the app.
            // A restart may retry that same request, never issue a fresh one silently.
            if (Body!=delivery.Body || Pending!=null && !ReferenceEquals(Pending,delivery))
                throw new InvalidOperationException();
            var previous = Pending;
            Pending = delivery;
            try { Flush(); }
            catch { Pending = previous; throw; }
        }
        JsonNode? result;
        if (request!=null)
        {
            if(Pdf!=null || port==null || port.Account!=inbox.BoundAccount || port.Room!=id || port.Target!=request ||
                !port.Revoked.CanBeCanceled || port.Revoked.IsCancellationRequested) throw new InvalidOperationException();
            using var life=CancellationTokenSource.CreateLinkedTokenSource(ct,ended,port.Revoked);
            PrepareSend();
            try { result=await port.Request(body,delivery.RequestId,life.Token); }
            catch(UnauthorizedAccessException e) { throw new InvalidOperationException("Pedido indisponível.",e); }
            life.Token.ThrowIfCancellationRequested();
            if(result["reply_execution"]?.GetValue<string>() is not {} run || !MessagesInbox.KeyPart(run) ||
                result["reply_agent"]?.GetValue<string>()!=request.Agent ||
                result["reply_revision"]?.GetValue<long>()!=request.Revision) throw new InvalidDataException();
        }
        else if (Pdf is {} document)
        {
            if (files==null || !files.Supports(inbox.BoundAccount,id) || !document.Valid())
                throw new InvalidOperationException();
            PrepareSend();
            try { result=await files.SendAsync(inbox.BoundAccount,id,body,document,delivery.RequestId,ct); }
            catch (AudienceChanged) { Pending=null; Flush(); throw; }
            catch (UnauthorizedAccessException e) { throw new InvalidOperationException("Arquivo indisponível.",e); }
            if (!files.Supports(inbox.BoundAccount,id)) throw new InvalidOperationException();
            if(result["file_sha256"]?.GetValue<string>()!=document.Hash) throw new InvalidDataException();
        }
        else result=await execute("messages.send",new() { ["body"]=body, ["conversation_id"]=id },delivery.RequestId,ct,PrepareSend);
        ct.ThrowIfCancellationRequested();
        ended.ThrowIfCancellationRequested();
        if (!ReferenceEquals(delivery,Pending) || Body!=delivery.Body ||
            result is not JsonObject receipt || receipt["conversation_id"]?.GetValue<string>()!=id ||
            string.IsNullOrWhiteSpace(receipt["id"]?.GetValue<string>()) ||
            receipt["seq"] is not JsonValue number || !number.TryGetValue<long>(out var sequence) || sequence<1)
            throw new InvalidDataException();
        // The receipt predates the first execution read. It has no timestamp or
        // execution authority. Track will fill in the date from the real message.
        if (inbox.CanReadWork && Pdf==null && (port==null || request!=null))
            _receipt=new(id,receipt["id"]!.GetValue<string>(),sequence,"");
        // Never convert a valid service receipt into an unconfirmed send
        // because the device cannot clear its local journal. The view now
        // checkpoints the empty composer and offers a local-only retry.
        Pending = null;
        Quote = null;
        Pdf = null;
        Insertion=null;
        Audience=null;
        Start=End=0;
        Draft = "";
        return sequence;
    }

    internal static string Excerpt(string text)
    {
        var one = text.Replace('\r',' ').Replace('\n',' ').Trim();
        if (one.Length <= 110) return one;
        return one[..(char.IsHighSurrogate(one[109]) ? 109 : 110)] + "…";
    }

    // Reading an old page must not suspend membership checks. Revalidate
    // one known row, without pulling all newer pages on each foreground tick.
    internal async Task<Page> RevalidateAsync(Line anchor, CancellationToken ct)
    {
        var page=await ReadAsync(Direction.Newer,anchor.Sequence-1,ct,1);
        if (page.Lines is not [var live] || live.Id!=anchor.Id || live.Sender!=anchor.Sender ||
            live.Mine!=anchor.Mine || live.Agent!=anchor.Agent || live.Body!=anchor.Body ||
            live.Plain!=anchor.Plain || live.Document!=anchor.Document || !page.More) throw new UnauthorizedAccessException();
        return new([],true);
    }

    // Validate the whole page before moving the cursor. An invalid response never
    // replaces a draft, changes authorship or causes a later page to be skipped.
    internal async Task<Page> ReadAsync(Direction direction, long cursor, CancellationToken ct, int limit=40)
    {
        var forward = direction == Direction.Newer;
        var edge = direction == Direction.Latest ? int.MaxValue : cursor;
        var args = new JsonObject { ["conversation_id"] = id, ["limit"] = limit,
            [forward ? "after_seq" : "before_seq"] = edge };
        var result = await execute("messages.list", args, null, ct);
        ct.ThrowIfCancellationRequested();
        ended.ThrowIfCancellationRequested();
        if (result is not JsonObject page || page["items"] is not JsonArray items || items.Count>limit ||
            page["has_more"] is not JsonValue flag || !flag.TryGetValue<bool>(out var more) ||
            items.Count==0 && more) throw new InvalidDataException();
        var batch = new List<Line>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var previous = forward ? cursor : 0;
        foreach (var item in items)
        {
            string Field(string key) => item![key] is JsonValue v && v.TryGetValue<string>(out var s) &&
                !string.IsNullOrWhiteSpace(s) ? s : throw new InvalidDataException();
            if (item is not JsonObject || item["seq"] is not JsonValue n || !n.TryGetValue<long>(out var seq) ||
                !forward && seq>=edge) throw new InvalidDataException();
            var mid = Field("id");
            var kind = Field("sender_kind");
            var mine = Field("sender_id") == inbox.Participant;
            if (Field("conversation_id") != id || !ids.Add(mid) || seq <= previous ||
                (previous > 0 && seq != previous + 1) || kind is not ("agent" or "human") ||
                (mine && kind != "human")) throw new InvalidDataException();
            batch.Add(new(mid,seq,Field("sender_id"),Field("sender_name"),kind=="agent",mine,Field("body"),Field("created_at"), Reference.From((JsonObject)item),item["refs"] is JsonArray {Count:0}));
            previous = seq;
        }
        if (direction==Direction.Older && batch.Count>0 && previous!=cursor-1) throw new InvalidDataException();
        return new(batch,more);
    }
}
