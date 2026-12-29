using System.Text.Json;
using Institution.Core.Application;
using Mai.Context;
using Microsoft.AspNetCore.Http;

namespace Institution.Server;

// No route registration. The future host must supply an independent, per-request
// management authority. This delegate is never passed the Messages authenticator.
internal static class ContextHttpHandler
{
    internal static RequestDelegate? Prepare(Platform domain, ContextHttpProfile? transport,
        ContextProfile? policy, Func<HttpContext, CancellationToken, Task<IContextProof?>>? authenticate)
    {
        if (transport == null || !transport.Valid() || authenticate == null || policy == null ||
            policy.Policy != transport.Policy || policy.Instance != transport.Instance ||
            policy.Issuer != transport.Issuer || domain.Setting("instance.id") != policy.Instance ||
            policy.MessagesClient == policy.Policy.Client || policy.MessagesAudience == policy.Policy.Audience)
            return null;

        return async context =>
        {
            var req = context.Request;
            var res = context.Response;
            var ct = context.RequestAborted;
            res.Headers.CacheControl = "no-store";
            if (!req.IsHttps || req.Method != "POST" || req.Host.Value != transport.Target.Authority ||
                req.PathBase.HasValue || req.Path.Value != transport.Target.AbsolutePath || req.QueryString.HasValue)
            {
                res.StatusCode = 404;
                return;
            }
            if (!req.HasJsonContentType() || req.Headers.ContentEncoding.Count != 0 ||
                req.ContentLength is not (> 0 and <= ContextJson.MaxRequest))
            {
                res.StatusCode = 400;
                return;
            }
            try
            {
                var proof = await authenticate(context, ct);
                var query = ContextQuery.Open(domain, policy, proof);
                if (query == null) { res.StatusCode = 401; return; }
                var bytes = new byte[checked((int)req.ContentLength.Value)];
                await req.Body.ReadExactlyAsync(bytes, ct);
                var request = JsonSerializer.Deserialize(bytes, ContextJson.Strict.ContextRequest);
                if (request == null) { res.StatusCode = 400; return; }
                var data = await query.ReadAsync(request.ConversationId, ct);
                var response = JsonSerializer.SerializeToUtf8Bytes(new ContextResult(data), ContextJson.Strict.ContextResult);
                if (response.Length > ContextJson.MaxResponse) { res.StatusCode = 503; return; }
                using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, query.Ended);
                pending.Token.ThrowIfCancellationRequested();
                res.StatusCode = 200;
                res.ContentType = "application/json";
                res.ContentLength = response.Length;
                await res.Body.WriteAsync(response, pending.Token);
            }
            catch (Exception e) when (!res.HasStarted && e is not OutOfMemoryException)
            {
                res.ContentLength = null;
                res.StatusCode = e switch
                {
                    UnauthorizedAccessException => 403,
                    JsonException or EndOfStreamException => 400,
                    _ => 503
                };
            }
        };
    }
}
