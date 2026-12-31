using System.Text.Json;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Microsoft.AspNetCore.Http;

namespace Institution.Server;

// This adapter is installed only on the isolated Messages socket. Authenticated
// participant data and worker policy come from the host, never from JSON.
internal static class MaiReplyHttp
{
    internal const string Path="/api/v1/commands/mai.reply";
    internal const string Client="eco-mai-mensagens", Audience="abi-mensagens-mai-v1";
    private const string Host="conta.abicruz.com.br", Origin="https://"+Host+"/";
    private static bool Permitted(Platform domain,Actor actor,JsonObject identity,MessageWorkerProfile w) =>
        actor is {Kind:"human",IsOwner:false,ExecutionId:null} && actor.PrincipalId==w.Participant &&
        identity["client_id"]?.GetValue<string>()==Client && identity["aud"]?.GetValue<string>()==Audience &&
        identity["origin"]?.GetValue<string>()==Origin && identity["iss"]?.GetValue<string>()==Origin+"realms/eco" &&
        identity["you"]?.GetValue<string>()==actor.PrincipalId &&
        identity["instance_id"]?.GetValue<string>()==domain.Setting("instance.id");

    // An equality check for the intent, never an access credential. Changing
    // provider, model, expiry or budget limits invalidates an outstanding offer.
    private static string Policy(MessageWorkerProfile worker)=>Ids.Sha256("mai.reply.1:"+JsonSerializer.Serialize(worker));

    internal static JsonObject? Offer(Platform domain,Actor actor,JsonObject identity,
        MessageWorkerProfile worker,Action<Ctx> validate)
    {
        if(!Permitted(domain,actor,identity,worker)) return null;
        try
        {
            var name=domain.ReplyAgentNameV1(actor,worker,validate);
            return name==null ? null : new JsonObject
            {
                ["version"]=1,["conversation_id"]=worker.Conversation,["agent_id"]=worker.Agent,
                ["name"]=name,["revision"]=worker.Revision,["policy"]=Policy(worker)
            };
        }
        catch(Exception e) when(e is UnauthorizedAccessException or DomainException) { return null; }
    }

    internal static async Task<JsonNode> SubmitAsync(HttpRequest request,Platform domain,Actor actor,
        JsonObject identity,MessageWorkerProfile worker,Action<Ctx> validate,CancellationToken ct)
    {
        if(!Permitted(domain,actor,identity,worker)) throw new UnauthorizedAccessException();
        var keys=request.Headers["Idempotency-Key"];
        if(request.Host.Value!=Host || request.PathBase.HasValue || request.Path.Value!=Path ||
            request.QueryString.HasValue || request.Method!="POST" || keys.Count!=1 ||
            !Guid.TryParseExact(keys[0],"N",out var intent) || intent==Guid.Empty || keys[0]!=intent.ToString("N") ||
            !request.HasJsonContentType() || request.ContentLength is not (>0 and <=524288) ||
            request.Headers.ContentEncoding.Count!=0 || request.Headers.TransferEncoding.Count!=0)
            throw new InvalidDataException();

        var bytes=new byte[(int)request.ContentLength.Value];
        await request.Body.ReadExactlyAsync(bytes,ct);
        var json=JsonElement.Parse(bytes,new JsonDocumentOptions {AllowDuplicateProperties=false,MaxDepth=2});
        string? Text(string field)=>json.TryGetProperty(field,out var v) && v.ValueKind==JsonValueKind.String ? v.GetString():null;
        if(json.ValueKind!=JsonValueKind.Object || json.EnumerateObject().Count()!=5 ||
            !json.TryGetProperty("revision",out var revision) || revision.ValueKind!=JsonValueKind.Number ||
            !revision.TryGetInt64(out var r) || Text("body") is not {Length:>0 and <=100000} body ||
            string.IsNullOrWhiteSpace(body)) throw new InvalidDataException();
        if(r!=worker.Revision || Text("agent_id")!=worker.Agent || Text("conversation_id")!=worker.Conversation ||
            Text("policy")!=Policy(worker)) throw new UnauthorizedAccessException();

        ct.ThrowIfCancellationRequested();
        return domain.RequestReplyV1(actor,worker,body,keys[0]!,x=>{
            ct.ThrowIfCancellationRequested();
            validate(x);
        });
    }
}
