using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Mai.Context;

namespace Mai.Client;

// The authenticated, non-redirecting channel belongs to the reviewed host.
// A chat, catalog or management profile cannot supply or select it.
internal abstract class ReceiptChannel : HttpMessageHandler
{
    internal abstract ContextHttpProfile Profile {get;}
    internal abstract MessagesBinding Account {get;}
    internal abstract CancellationToken Ended {get;}
}

internal sealed class HttpFinalReplies : IFinalReplies
{
    private readonly ReceiptChannel channel;
    private readonly ContextHttpProfile profile;
    private readonly MessagesBinding account;
    private readonly CancellationToken ended;
    private CancellationToken chat;

    private HttpFinalReplies(ReceiptChannel source)
    {
        channel=source;
        profile=source.Profile;
        account=source.Account;
        ended=source.Ended;
    }

    internal static FinalReplyFactory? Prepare(ReceiptChannel? source)
    {
        if(source==null) return null;
        var reader=new HttpFinalReplies(source);
        var a=reader.account;
        var p=reader.profile;
        if(!p.Valid() || p.Policy.Origin!=a.Origin || p.Issuer!=a.Issuer || p.Instance!=a.InstanceId ||
            p.Policy.Client!=a.ClientId || p.Policy.Audience!=a.Audience || string.IsNullOrWhiteSpace(a.Subject) ||
            !ReplyQuery.Id(a.PrincipalId) || !reader.Current) return null;
        var session=new FinalReplySession(a,reader,reader.ended);
        return (binding,life)=>{
            lock(reader)
            {
                if(binding!=a || !life.CanBeCanceled || life.IsCancellationRequested || !reader.Current) return null;
                // A provisioned channel cannot cross logout, even for the same account.
                if(!reader.chat.CanBeCanceled) reader.chat=life;
                return reader.chat==life ? session : null;
            }
        };
    }

    private bool Current=>!chat.IsCancellationRequested && ended.CanBeCanceled && !ended.IsCancellationRequested && channel.Ended==ended &&
        channel.Profile==profile && channel.Account==account;

    public bool Supports(QueueTarget target)=>Current && target.Binding==account &&
        ReplyQuery.Id(target.Room) && ReplyQuery.Id(target.Message) &&
        ReplyQuery.Id(target.Execution) && ReplyQuery.Id(target.Agent);

    public async Task<FinalReceipt?> LocateAsync(QueueTarget target,CancellationToken token)
    {
        if(!Supports(target)) throw new UnauthorizedAccessException();
        var actor=new ContextPerson(account.Issuer,account.Subject,account.InstanceId,account.PrincipalId);
        var query=new ReplyQuery(1,target.Room,target.Message,target.Execution,target.Agent,
            Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)),"");
        query=query with { Binding=query.Bind(profile,actor) };
        using var life=CancellationTokenSource.CreateLinkedTokenSource(token,ended,chat);
        using var client=new HttpClient(channel,false) { MaxResponseContentBufferSize=ReceiptJson.Limit };
        using var req=new HttpRequestMessage(HttpMethod.Post,profile.Target);
        req.Headers.CacheControl=new(){NoStore=true};
        req.Content=new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(query,ReceiptJson.Strict.ReplyQuery));
        req.Content.Headers.ContentType=new("application/json");
        using var res=await client.SendAsync(req,life.Token);
        if(!Current || res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Unauthorized)
            throw new UnauthorizedAccessException();
        res.EnsureSuccessStatusCode();
        if(res.StatusCode!=HttpStatusCode.OK || res.Headers.CacheControl?.NoStore!=true ||
            res.Content.Headers.ContentType?.MediaType!="application/json" || res.Content.Headers.ContentEncoding.Count!=0)
            throw new InvalidDataException();
        var row=JsonSerializer.Deserialize(await res.Content.ReadAsByteArrayAsync(life.Token),ReceiptJson.Strict.ReplyProof);
        if(row is not {Version:1,Sequence:>0 and <int.MaxValue} || !ReplyQuery.Id(row.Message) ||
            row.Message==target.Message || !ReplyQuery.Hex(row.PromptHash,64) || !ReplyQuery.Hex(row.ReplyHash,64) ||
            row.Binding!=query.Confirm(row.Message,row.Sequence,row.PromptHash,row.ReplyHash)) throw new InvalidDataException();
        life.Token.ThrowIfCancellationRequested();
        if(!Current) throw new UnauthorizedAccessException();
        return new(target,row.Message,row.Sequence,row.PromptHash,row.ReplyHash);
    }
}
