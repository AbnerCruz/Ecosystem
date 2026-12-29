using System.Text.Json;
using Institution.Core;
using Institution.Core.Application;
using Mai.Context;
using Microsoft.AspNetCore.Http;

namespace Institution.Server;

// Only a future reviewed host can supply a participant proof and pinned policy.
// Never take an actor, worker profile or organization from the request body.
internal sealed record ReceiptAccess(ContextHttpProfile Profile,ContextPerson Viewer,Actor Actor,
    MessageWorkerProfile Worker,Action<Ctx> Validate,CancellationToken Ended);

internal static class FinalReceiptHandler
{
    internal static RequestDelegate? Prepare(Platform domain,ContextHttpProfile? profile,
        Func<HttpContext,CancellationToken,Task<ReceiptAccess?>>? authenticate)
    {
        if(profile==null || !profile.Valid() || authenticate==null ||
            domain.Setting("instance.id")!=profile.Instance) return null;
        return async ctx=>{
            var req=ctx.Request;
            var res=ctx.Response;
            res.Headers.CacheControl="no-store";
            res.StatusCode=404;
            if(!req.IsHttps || req.Host.Value!=profile.Target.Authority || req.PathBase.HasValue ||
                req.Path.Value!=profile.Target.AbsolutePath || req.QueryString.HasValue || req.Method!="POST") return;
            if(!req.HasJsonContentType() || req.Headers.ContentEncoding.Count!=0 ||
                req.ContentLength is not (>0 and <=ReceiptJson.Limit)) { res.StatusCode=400; return; }
            try
            {
                var proof=await authenticate(ctx,ctx.RequestAborted);
                if(proof==null || proof.Profile!=profile || !proof.Ended.CanBeCanceled ||
                    proof.Ended.IsCancellationRequested || proof.Viewer.Issuer!=profile.Issuer ||
                    proof.Viewer.Instance!=profile.Instance || string.IsNullOrWhiteSpace(proof.Viewer.Subject) ||
                    proof.Viewer.Participant!=proof.Actor.PrincipalId) { res.StatusCode=401; return; }
                using var life=CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted,proof.Ended);
                var input=new byte[(int)req.ContentLength.Value];
                await req.Body.ReadExactlyAsync(input,life.Token);
                var q=JsonSerializer.Deserialize(input,ReceiptJson.Strict.ReplyQuery);
                if(q==null || !q.Valid()) { res.StatusCode=400; return; }
                if(q.Binding!=q.Bind(profile,proof.Viewer)) return;
                var row=domain.ReadOwnFinal(proof.Actor,proof.Worker,q.Room,q.Message,q.Execution,q.Agent,
                    proof.Validate,life.Token);
                if(row==null) return;
                var data=new ReplyProof(1,row.Message,row.Sequence,row.PromptHash,row.ReplyHash,
                    q.Confirm(row.Message,row.Sequence,row.PromptHash,row.ReplyHash));
                var bytes=JsonSerializer.SerializeToUtf8Bytes(data,ReceiptJson.Strict.ReplyProof);
                life.Token.ThrowIfCancellationRequested();
                res.ContentType="application/json";
                res.StatusCode=200;
                await res.Body.WriteAsync(bytes,life.Token);
            }
            catch(JsonException) when(!res.HasStarted) { res.StatusCode=400; }
            catch(Exception e) when(!res.HasStarted && e is (UnauthorizedAccessException or DomainException or OperationCanceledException))
            { res.StatusCode=404; }
            catch(Exception e) when(!res.HasStarted && e is not OutOfMemoryException) { res.StatusCode=503; }
        };
    }
}
