using Institution.Core;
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
        => Build(domain, transport, policy, authenticate, null, null);

    // Authenticated independently for every request by the future host. Both
    // live callbacks must be local and reflect revocation inside the transaction.
    internal sealed record CommandProof(ContextHttpProfile Profile, ContextPerson Viewer,
        IContextProof Reader, Func<Actor?> Manager, Func<ConfirmedContext?> LocalBinding, CancellationToken Ended, bool AllowHumanAssignment=false, bool AllowRename=false);

    internal static RequestDelegate? PrepareCreation(Platform domain, CreationPort port, ContextProfile policy,
        Func<HttpContext, CancellationToken, Task<CommandProof?>> authenticate)
        => authenticate != null && port.Valid(policy.MessagesClient, policy.MessagesAudience)
            ? Build(domain, port.Reader, policy, null, port.Writer, authenticate) : null;

    private static RequestDelegate? Build(Platform domain, ContextHttpProfile? transport, ContextProfile? policy,
        Func<HttpContext, CancellationToken, Task<IContextProof?>>? authenticate, ContextHttpProfile? writer,
        Func<HttpContext, CancellationToken, Task<CommandProof?>>? authorize)
    {
        if (transport == null || !transport.Valid() || (authenticate == null && authorize == null) || policy == null ||
            policy.Policy != transport.Policy || policy.Instance != transport.Instance ||
            policy.Issuer != transport.Issuer || domain.Setting("instance.id") != policy.Instance ||
            policy.MessagesClient == policy.Policy.Client || policy.MessagesAudience == policy.Policy.Audience)
            return null;

        var target = (writer ?? transport).Target;
        return async context =>
        {
            var req = context.Request;
            var res = context.Response;
            var ct = context.RequestAborted;
            res.Headers.CacheControl = "no-store";
            if (!req.IsHttps || req.Method != "POST" || req.Host.Value != target.Authority ||
                req.PathBase.HasValue || req.Path.Value != target.AbsolutePath || req.QueryString.HasValue)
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
                var command = authorize == null ? null : await authorize(context, ct);
                if (writer != null && (command == null || command.Profile != writer ||
                    !command.Ended.CanBeCanceled || command.Ended.IsCancellationRequested))
                { res.StatusCode = 401; return; }
                var proof = command != null ? command.Reader : await authenticate!(context, ct);
                var query = ContextQuery.Open(domain, policy, proof);
                if (query == null) { res.StatusCode = 401; return; }
                var bytes = new byte[checked((int)req.ContentLength.Value)];
                await req.Body.ReadExactlyAsync(bytes, ct);
                using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, query.Ended, command?.Ended ?? default);
                byte[] response;
                if (command != null)
                {
                    var input = JsonSerializer.Deserialize(bytes, ContextJson.Strict.MissionPost) ?? throw new JsonException();
                    response = await Create(query, command, input, req, pending.Token);
                }
                else
                {
                    var request = JsonSerializer.Deserialize(bytes, ContextJson.Strict.ContextRequest) ?? throw new JsonException();
                    if(transport.DirectoryV2!=(request.DirectoryCursorV2!=null)) throw new JsonException();
                    if(request.GuidanceMission!=null && request.ResultMission!=null) throw new JsonException();
                    if(request.DirectoryCursorV2 is {} cursor)
                    {
                        response=query.Page(request,cursor,req.Headers,pending.Token);
                    }
                    else
                    {
                    var data = await query.ReadAsync(request.ConversationId, ct,
                        req.Headers[ContextJson.CandidateHeader].ToString() == "1",
                        req.Headers[ContextJson.VersionHeader].ToString() == "1",
                        req.Headers[ContextJson.AgentHeader].ToString() == "1",
                        req.Headers[ContextJson.CompareHeader].ToString() == "1",
                        req.Headers[ContextJson.GuidanceHeader].ToString() == "1",request.GuidanceMission,
                        req.Headers[ContextJson.ResultHeader].ToString() == "1",request.ResultMission,
                        req.Headers[ContextJson.ProfileHeader].ToString());
                    response=JsonSerializer.SerializeToUtf8Bytes(new ContextResult(data),ContextJson.Strict.ContextResult);
                    }
                }
                if (response.Length > ContextJson.MaxResponse) { res.StatusCode = 503; return; }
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
                    DomainException { Code: "idempotency_conflict" or "version_conflict" } => 409,
                    DomainException { Code: "forbidden" } or UnauthorizedAccessException => 403,
                    JsonException or EndOfStreamException => 400,
                    _ => 503
                };
            }
        };
    }

    private static async Task<byte[]> Create(ContextQuery query, CommandProof proof, MissionPost input,
        HttpRequest request, CancellationToken ct)
    {
        if (proof.Viewer != query.Viewer || input.Binding != MissionPost.Fingerprint(query.Viewer))
            throw new UnauthorizedAccessException();
        var room = input.ConversationId;
        var org = input.OrganizationId;
        var session = query.ForCreation(room, org, proof.Manager, proof.LocalBinding, proof.Ended, proof.AllowHumanAssignment, proof.AllowRename);
        var keys = request.Headers["Idempotency-Key"];
        Guid? key = null;
        string? id = null;
        if (input.CheckRename || input.Rename != null)
        {
            if (!proof.AllowRename || session is not IRenameSession edits) throw new UnauthorizedAccessException();
            if (input.Title != null || input.Assignment != null || input.CheckAssignment) throw new JsonException();
            if (input.CheckRename)
            {
                if (keys.Count != 0 || input.Rename != null) throw new JsonException();
                if (!await session.Probe(false,ct,rename:true)) throw new UnauthorizedAccessException();
            }
            else
            {
                if (keys.Count!=1 || !Guid.TryParseExact(keys[0],"N",out var token) || token==Guid.Empty ||
                    input.Rename is not { Mission.Length: >0 and <=256, Version: >0, Title.Length: >0 and <=100 } change ||
                    string.IsNullOrWhiteSpace(change.Title) || change.Title.Any(char.IsControl)) throw new JsonException();
                key=token;
                id=await edits.RenameAsync(room,token,change,ct);
            }
        }
        else if (input.CheckAssignment || input.Assignment != null)
        {
            if (!proof.AllowHumanAssignment || session is not IHumanAssignmentSession assignments)
                throw new UnauthorizedAccessException();
            if (input.Title != null) throw new JsonException();
            if (input.CheckAssignment)
            {
                if (keys.Count != 0 || input.Assignment != null) throw new JsonException();
                if (!await session.Probe(true,ct))
                    throw new UnauthorizedAccessException();
            }
            else
            {
                if (keys.Count != 1 || !Guid.TryParseExact(keys[0], "N", out var token) || token == Guid.Empty ||
                    input.Assignment is not { Version: >0, Person.Length: >0 and <=256, Mission.Length: >0 and <=256 } choice)
                    throw new JsonException();
                key = token;
                id = await assignments.AssignAsync(room, token, choice, ct);
            }
        }
        else if (input.Title == null)
        {
            if (keys.Count != 0) throw new JsonException();
            if (!await session.Probe(false,ct)) throw new UnauthorizedAccessException();
        }
        else
        {
            if (keys.Count != 1 || !Guid.TryParseExact(keys[0], "N", out var intent) || intent == Guid.Empty ||
                string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 100 || input.Title.Any(char.IsControl))
                throw new JsonException();
            key = intent;
            id = await session.CreateAsync(room, intent, input.Title, ct);
        }
        return JsonSerializer.SerializeToUtf8Bytes(new MissionReply(room, org, input.Binding, key, id),
            ContextJson.Strict.MissionReply);
    }
}

// Composition only. No route mapping, listeners or credential discovery.
internal sealed record ContextEndpoints(RequestDelegate? Read, RequestDelegate? Create)
{
    internal sealed record Profile(ContextHttpProfile Reader, ContextProfile Policy,
        Func<HttpContext, CancellationToken, Task<IContextProof?>> Authenticate, MissionPort? Missions = null);
    internal sealed record MissionPort(ContextHttpProfile Writer,
        Func<HttpContext, CancellationToken, Task<ContextHttpHandler.CommandProof?>> Authorize);

    internal static Profile? Reviewed => null;

    internal static ContextEndpoints Compose(Platform domain, bool messagesHost, Profile? profile)
    {
        if (messagesHost || profile == null) return new(null, null);
        var read = ContextHttpHandler.Prepare(domain, profile.Reader, profile.Policy, profile.Authenticate);
        if (read == null || profile.Missions is not {} port) return new(read, null);
        return new(read, ContextHttpHandler.PrepareCreation(domain, new(profile.Reader, port.Writer),
            profile.Policy, port.Authorize));
    }
}
