using System.Text.Json.Nodes;

namespace Mai.Client;

public sealed partial class MainView
{
    internal bool MaiReplies { get; init; }
}

internal sealed partial class MessagesInbox
{
    internal bool MaiReplies { get; set; }
    private sealed record ReplyOffer(string Room,ReplyTarget Target);

    private static ReplyOffer? ReadReplyOffer(JsonObject catalog)
    {
        if(catalog["mai_reply"] is not JsonObject {Count:6} row ||
            row["version"] is not JsonValue version || !version.TryGetValue<int>(out var v) || v!=1 ||
            row["revision"] is not JsonValue revision || !revision.TryGetValue<long>(out var r) || r<1 ||
            StringField(row,"conversation_id") is not {} room || !KeyPart(room) ||
            StringField(row,"agent_id") is not {} agent || !KeyPart(agent) ||
            StringField(row,"name") is not {} name || !Creation.Printable(name,200) ||
            StringField(row,"policy") is not {Length:64} pin || !pin.All(char.IsAsciiHexDigitLower)) return null;
        return new(room,new(agent,name,r,pin));
    }

    internal ReplyPort? ReplyFor(string room)
    {
        if(_caps.Reply is not {} offer || room!=offer.Room || !Active()) return null;
        return new(BoundAccount,room,offer.Target,Ended,SendAsync);

        bool Active()=>MaiReplies && !Ended.IsCancellationRequested && _caps.Work &&
            _caps.Reply==offer && _summaries.ContainsKey(room);

        async Task<JsonNode> SendAsync(string body,string key,CancellationToken ct)
        {
            if(!Active() || string.IsNullOrWhiteSpace(body) || body.Length>100000 ||
                !Guid.TryParseExact(key,"N",out var intent) || intent==Guid.Empty || key!=intent.ToString("N"))
                throw new UnauthorizedAccessException();
            var access=await AuthorizeAsync(ct);
            if(!Active()) throw new UnauthorizedAccessException();
            var result=await RequestAsync("commands/mai.reply",access,new()
            {
                ["conversation_id"]=room,["agent_id"]=offer.Target.Agent,["revision"]=offer.Target.Revision,
                ["policy"]=offer.Target.Policy,["body"]=body
            },key,ct);
            if(!Active()) throw new UnauthorizedAccessException();
            return result["data"] as JsonObject ?? throw new InvalidDataException();
        }
    }
}
