using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Mai.Client;

// A reference isn't a URL or a grant. Only a fresh, scoped service response may
// supply content. No disk cache, external opener, markup execution or vault write.
internal sealed record Delivery(Reference Reference,string Organization,string Source,long Version,string Text);
internal sealed record Document(Delivery Delivery,string RequestText);
internal sealed record Reference(string Conversation, string Message, long Sequence, string Sender, string File)
{
    internal static Reference? From(JsonObject row)
    {
        static bool Valid(string? value) => value is { Length: > 0 and <= 128 } &&
            value.All(c=>char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
        if (row["refs"] is not JsonArray {Count:1} refs ||
            refs[0] is not JsonValue item || !item.TryGetValue<string>(out var id) ||
            !Valid(id) || !id.StartsWith("art_",StringComparison.Ordinal) ||
            row["sender_id"]?.GetValue<string>() is not {} sender || !Valid(sender) ||
            row["conversation_id"]?.GetValue<string>() is not {} conversation || !Valid(conversation) ||
            row["id"]?.GetValue<string>() is not {} message || !Valid(message) ||
            row["sender_kind"]?.GetValue<string>() != "agent" ||
            row["seq"]?.GetValue<long>() is not > 0) return null;
        return new(conversation,message,row["seq"]!.GetValue<long>(),sender,id);
    }
}

internal sealed partial class MessagesInbox
{
    // The v1 server has no metadata-only read. Repeat just the exact protected
    // read while visible, never the paginated search or any mutation.
    internal async Task<Delivery> FetchDeliveryAsync(Reference reference,CancellationToken stop)
    {
        if (!MentionsArtifacts || !CanReadWork) throw new InvalidDataException();
        using var life=CancellationTokenSource.CreateLinkedTokenSource(Ended,stop);
        var ct=life.Token;
        var data=await ExecuteAsync("messages.list",new()
            { ["conversation_id"]=reference.Conversation, ["after_seq"]=reference.Sequence-1, ["limit"]=1 },null,ct);
        if (data?["items"] is not JsonArray {Count:1} items || items[0] is not JsonObject row ||
            Reference.From(row)!=reference) throw new InvalidDataException();

        var access=await AuthorizeAsync(ct);
        var response=await RequestAsync("commands/artifacts.read",access,
            new() {["id"]=reference.File, ["max_chars"]=50000},null,ct);
        if (response["data"] is not JsonObject file || StringField(file,"id")!=reference.File ||
            StringField(file,"owner_id")!=reference.Sender || StringField(file,"media_type")!="text/plain" ||
            StringField(file,"classification")!="org" || StringField(file,"organization_id") is not {} organization ||
            StringField(file,"source") is not {} source ||
            file["version"]?.GetValue<long>() is not >0 || file["truncated"]?.GetValue<bool>()!=false ||
            file["hash_verified"]?.GetValue<bool>()!=true || StringField(file,"content") is not {} text ||
            text.Length>50000 || text.Contains('\0') || file["size"]?.GetValue<long>()!=Encoding.UTF8.GetByteCount(text) ||
            StringField(file,"sha256")!=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))))
            throw new InvalidDataException();

        return new(reference,organization,source,file["version"]!.GetValue<long>(),text);
    }

    internal async Task<Document?> ReadDocumentAsync(Reference reference, IReadOnlyDictionary<string,string> own,
        CancellationToken stop,(string Message,string Execution,string Agent)? expected=null)
    {
        using var life=CancellationTokenSource.CreateLinkedTokenSource(Ended,stop);
        var ct=life.Token;
        var delivery=await FetchDeliveryAsync(reference,ct);
        var source=delivery.Source;
        var author="principal:"+reference.Sender;
        var runs=await RecentWorkAsync(ct);
        var match=runs?.Where(pair=>pair.Value.Any(run=>run.AgentId==reference.Sender && run.State=="completed" &&
            source==author+"/exec:"+run.ExecutionId)).Select(pair=>pair.Key).SingleOrDefault();
        if (expected is {} selected)
        {
            if (selected.Agent!=reference.Sender || runs==null || !runs.TryGetValue(selected.Message,out var current) ||
                !current.Any(j=>j.AgentId==selected.Agent && j.ExecutionId==selected.Execution && j.State=="completed"))
                throw new HttpRequestException("work unavailable",null,System.Net.HttpStatusCode.Forbidden);
            if (source!=author+"/exec:"+selected.Execution) return null;
            if (match!=selected.Message) throw new InvalidDataException();
        }
        if (match==null) throw new HttpRequestException("work unavailable",null,System.Net.HttpStatusCode.Forbidden);
        if (!own.TryGetValue(match,out var prompt))
        {
            // A delayed delivery can arrive pages after the request. Use only
            // the local pointer, then re-read that exact request from the service.
            var anchor=Drafts.Bookmarks.SingleOrDefault(mark=>mark.Room==reference.Conversation &&
                mark.Message==match && mark.Sequence>0 && mark.Sequence<reference.Sequence);
            if (anchor==null) throw new InvalidDataException();
            var prior=await ExecuteAsync("messages.list",new()
                { ["conversation_id"]=reference.Conversation, ["after_seq"]=anchor.Sequence-1, ["limit"]=1 },null,ct);
            if (prior?["items"] is not JsonArray {Count:1} previous || previous[0] is not JsonObject request ||
                StringField(request,"conversation_id")!=reference.Conversation ||
                StringField(request,"id")!=match || request["seq"]?.GetValue<long>()!=anchor.Sequence ||
                StringField(request,"sender_id")!=Participant || StringField(request,"sender_kind")!="human" ||
                StringField(request,"body") is not {} original) throw new InvalidDataException();
            prompt=original;
        }
        ct.ThrowIfCancellationRequested();
        return new(delivery,SharedConversation.Excerpt(prompt));
    }
}
