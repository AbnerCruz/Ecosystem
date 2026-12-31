using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Server;

var cli = Cli.Parse(args);
switch (cli.Command)
{
    case "restore":
        Console.WriteLine(Platform.Restore(cli.Positional ?? throw new ArgumentException("restore <archive> --data <empty dir>"), cli.DataDir, cli.ReadPassphrase()).ToJsonString(new() { WriteIndented = true }));
        return 0;
    case "backup":
        {
            var p = new Platform(new PlatformOptions { DataDir = cli.DataDir });
            Console.WriteLine(p.ExportBackup(cli.ReadPassphrase()));
            return 0;
        }
    case "owner-token":
        {
            // Local recovery: whoever has shell access to the data directory already controls the instance.
            var p = new Platform(new PlatformOptions { DataDir = cli.DataDir });
            Console.WriteLine(Recovery.NewOwnerToken(p, cli.Get("--label") ?? "recovery"));
            return 0;
        }
    case "bench":
        return await Bench.Run(cli);
    case "version":
        Console.WriteLine(Platform.ProductVersion);
        return 0;
    case "serve":
        break;
    default:
        Console.Error.WriteLine("usage: institution serve|backup|restore|owner-token|bench|version --data <dir>");
        return 2;
}

var isolated = cli.Has("--messages-socket") || cli.Has("--messages-sessions");
var explicitReplies = cli.Has("--mai-replies");
if(explicitReplies && (cli.Has("--messages-worker") || args.Count(x=>x=="--mai-replies")!=1))
    throw new InvalidOperationException("Expected one isolated worker policy");
var messageWorker = cli.Has("--messages-worker") || explicitReplies;
MessageWorkerProfile? maiWorker = null;
var deliveries = cli.Has("--messages-deliveries");
var cancelOwn = cli.Has("--messages-cancel-own");
if (cancelOwn && !messageWorker) throw new InvalidOperationException("Cancellation requires isolated Message worker");
if (messageWorker && !deliveries) throw new InvalidOperationException("Worker requires Messages deliveries");
if (deliveries && !isolated) throw new InvalidOperationException("Deliveries require isolated Messages");
var socket = cli.Get("--messages-socket");
var sessions = cli.Get("--messages-sessions");
if (isolated && (!OperatingSystem.IsLinux() || !cli.Has("--messages-profile") || cli.Has("--urls") ||
    socket == null || !Path.IsPathFullyQualified(socket) || Path.GetFullPath(socket) != socket ||
    !socket.EndsWith(".sock", StringComparison.Ordinal) || File.Exists(socket) ||
    sessions == null || !File.Exists(sessions) || !File.Exists(Path.Combine(cli.DataDir, "institution.db"))))
    throw new InvalidOperationException("Expected an isolated, initialized Messages deployment");
var platform = new Platform(new PlatformOptions { DataDir = cli.DataDir, AllowOwnMessageCancellation = cancelOwn });
var codeFile = isolated ? null : platform.PrepareInstall();
var urls = cli.Get("--urls") ?? Environment.GetEnvironmentVariable("INSTITUTION_URLS") ?? "http://127.0.0.1:8740";
var allowRemote = cli.Has("--allow-remote") || Environment.GetEnvironmentVariable("INSTITUTION_ALLOW_REMOTE") == "true";
foreach (var u in urls.Split(';'))
{
    var host = new Uri(u.Replace("*", "0.0.0.0").Replace("+", "0.0.0.0")).Host;
    if (!allowRemote && !(IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip)) && host != "localhost")
    {
        Console.Error.WriteLine($"Refusing to listen on {u}: not loopback. Bind to your private network address (e.g. Tailscale 100.x) and pass --allow-remote explicitly. Never expose the API publicly.");
        return 3;
    }
}

MessagesAuthority? messages = null;
if (cli.Has("--messages-profile"))
{
    if (allowRemote || cli.Get("--messages-profile") is not { } path)
        throw new InvalidOperationException("Messages requires a local upstream and explicit profile");
    messages = new MessagesAuthority(path, platform, sessions);
    if (explicitReplies) maiWorker=messages.BindWorker(platform,path,cli.Get("--mai-replies"),maiReplies:true);
    else if (messageWorker) messages.BindWorker(platform, path, cli.Get("--messages-worker"));
}

var builder = WebApplication.CreateSlimBuilder();
if (isolated) builder.WebHost.ConfigureKestrel(options => options.ListenUnixSocket(socket!));
else builder.WebHost.UseUrls(urls.Split(';'));
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddSingleton(platform);
builder.Services.AddSingleton(ContextEndpoints.Compose(platform, isolated || messages != null, ContextEndpoints.Reviewed));
if (!isolated || messageWorker) builder.Services.AddHostedService<WorkerHost>();
var app = builder.Build();
if (isolated)
{
    app.Use(async (ctx, next) =>
    {
        var req = ctx.Request;
        var allowed = req.Method == "GET" && req.Path.Value is "/api/v1/openapi.json" or "/api/v1/catalog" or "/api/v1/whoami" ||
            req.Method == "POST" && req.Path.Value is "/api/v1/commands/conversations.list" or
                "/api/v1/commands/messages.list" or "/api/v1/commands/messages.send" ||
            deliveries && req.Method == "POST" && req.Path.Value is
                "/api/v1/commands/executions.list" or "/api/v1/commands/artifacts.read" ||
            maiWorker!=null && req.Method=="POST" && req.Path.Value==MaiReplyHttp.Path ||
            cancelOwn && req.Method == "POST" && req.Path.Value == "/api/v1/commands/executions.cancel";
        if (!allowed || req.QueryString.HasValue)
        {
            ctx.Response.StatusCode = 404;
            return;
        }
        ctx.Response.Headers.CacheControl = "no-store";
        await next(ctx);
    });
}
// Never an empty 500: any unhandled exception becomes {error:{code,message}}; details stay in the server log only.
app.Use(async (ctx, next) =>
{
    try { await next(ctx); }
    catch (Exception ex) when (!ctx.Response.HasStarted && ex is not OperationCanceledException)
    {
        app.Logger.LogError(ex, "Unhandled error on {Path}", ctx.Request.Path);
        ctx.Response.Clear(); ctx.Response.StatusCode = 500;
        await ctx.Response.WriteAsJsonAsync(new JsonObject { ["error"] = new JsonObject { ["code"] = "internal_error", ["message"] = "Internal server error. The server log has the details." } });
    }
});

if (codeFile != null) Console.WriteLine($"Instance not installed yet. Single-use install code written to {codeFile} (readable only by this user). Open the app and use it with this server address.");
if (!isolated) Console.WriteLine($"Institution {Platform.ProductVersion} listening on {urls}; data in {cli.DataDir}; executor: {platform.Sandbox.Mode}{(platform.Sandbox.Reason is null ? "" : " (" + platform.Sandbox.Reason + ")")}");

var failures = new ConcurrentDictionary<string, (int n, DateTimeOffset until)>();
bool Blocked(string ip) => failures.TryGetValue(ip, out var f) && f.n >= 10 && f.until > DateTimeOffset.UtcNow;
void RecordFailure(string ip) => failures.AddOrUpdate(ip, (1, DateTimeOffset.UtcNow.AddMinutes(10)), (_, o) => (o.n + 1, DateTimeOffset.UtcNow.AddMinutes(10)));
Actor? Auth(HttpContext ctx)
{
    var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
    if (Blocked(ip)) return null;
    var h = ctx.Request.Headers.Authorization.ToString();
    var tok = h.StartsWith("Bearer ") ? h[7..] : ctx.Request.Query["access_token"].ToString();
    var actor = platform.Authenticate(tok);
    if (actor == null && !string.IsNullOrEmpty(tok)) RecordFailure(ip);
    return actor;
}
// Only these three handlers accept a resource-specific bearer. Other API
// surfaces retain the original local token requirement, including event streams.
async Task<(Actor? Actor, MessagesAuthority.Access? Grant)> Participant(HttpContext ctx)
{
    var auth = ctx.Request.Headers.Authorization.ToString();
    if (messages == null || !auth.StartsWith("Bearer ", StringComparison.Ordinal) ||
        auth.StartsWith("Bearer inst_", StringComparison.Ordinal)) return (isolated ? null : Auth(ctx), null);
    var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
    if (isolated)
    {
        // Only the local Caddy peer can reach this socket. It replaces this
        // header with the direct TLS peer, never a client-supplied chain.
        if (ctx.Connection.RemoteIpAddress != null || ctx.Request.Headers["X-Abi-Peer"].Count != 1 ||
            !IPAddress.TryParse(ctx.Request.Headers["X-Abi-Peer"].ToString(), out var peer)) return (null, null);
        ip = peer.ToString();
    }
    if (Blocked(ip)) return (null, null);
    var access = await messages.Resolve(platform, ctx, auth[7..]);
    if (access == null) RecordFailure(ip);
    return (access?.Actor, access);
}
IResult Err(string code, string msg, int status, JsonObject? extra = null)
{
    var e = new JsonObject { ["code"] = code, ["message"] = msg };
    if (extra != null) foreach (var (k, v) in extra) e[k] = v?.DeepClone();
    return Results.Text(new JsonObject { ["error"] = e }.ToJsonString(), "application/json", Encoding.UTF8, status);
}
IResult Ok(JsonNode? n) => Results.Text(new JsonObject { ["data"] = n?.DeepClone() }.ToJsonString(), "application/json", Encoding.UTF8, 200);

app.MapGet("/health", () => Results.Json(new { status = "ok" }));
app.MapGet("/ready", () =>
{
    try { platform.LastEventSeq(); return Results.Json(new { status = "ready", installed = platform.HasOwner, version = Platform.ProductVersion }); }
    catch { return Results.Json(new { status = "not_ready" }, statusCode: 503); }
});

var api = app.MapGroup("/api/v1");
api.MapPost("/bootstrap", async (HttpContext ctx) =>
{
    JsonObject body;
    try { body = await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject ?? new(); }
    catch (System.Text.Json.JsonException) { return Err("invalid_json", "Body must be a JSON object", 400); }
    try { return Ok(platform.Bootstrap(J.Req(body, "install_code"), J.Req(body, "owner_name"), J.Opt(body, "device_label") ?? "android")); }
    catch (DomainException ex) { return Err(ex.Code, ex.Message, ex.Status); }
});
api.MapGet("/whoami", async (HttpContext ctx) =>
{
    var (actor, grant) = await Participant(ctx);
    if (actor == null) return Err("unauthenticated", "Missing or invalid token", 401);
    return Ok(grant?.Identity ?? platform.Execute(actor, "instance.status", new()));
});
api.MapPost("/commands/{name}", async (HttpContext ctx, string name) =>
{
    var (actor, grant) = await Participant(ctx);
    if (actor == null) return Err("unauthenticated", "Missing or invalid token", 401);
    if(name=="mai.reply")
    {
        if(maiWorker==null || grant==null) return Results.NotFound();
        try { return Ok(await MaiReplyHttp.SubmitAsync(ctx.Request,platform,actor,grant.Identity,maiWorker,
            grant.Validate,ctx.RequestAborted)); }
        catch(Exception e) when(e is InvalidDataException or EndOfStreamException or System.Text.Json.JsonException)
        { return Err("invalid_request","Invalid reply request",400); }
        catch(DomainException e) { return Err(e.Code,"Reply unavailable",e.Status); }
        catch(Exception e) when(e is UnauthorizedAccessException or ApprovalRequiredException)
        { return Err("forbidden","Reply unavailable",403); }
    }
    JsonObject args;
    try { args = (ctx.Request.ContentLength is > 0 || ctx.Request.Headers.TransferEncoding.Count > 0 ? await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject : null) ?? new(); }
    catch { return Err("invalid_json", "Body must be a JSON object", 400); }
    var idem = ctx.Request.Headers["Idempotency-Key"].ToString();
    var key = string.IsNullOrEmpty(idem) ? null : idem;
    try
    {
        return Ok(await Task.Run(() => grant == null ? platform.Execute(actor, name, args, key)
            : platform.ExecuteMessages(actor, name, args, key, grant.Validate, deliveries)));
    }
    catch (ApprovalRequiredException ar)
    {
        var id = platform.RequestApproval(actor, ar.Action, ar.Scope, ar.Args, "Requested via API");
        return Err("approval_required", $"'{ar.Action}' requires approval; retry with approval_id once approved", 409, new JsonObject { ["approval_id"] = id });
    }
    catch (DomainException ex) { return Err(ex.Code, ex.Message, ex.Status); }
});
api.MapGet("/catalog", async (HttpContext ctx) =>
{
    var (actor, grant) = await Participant(ctx);
    if (actor == null) return Err("unauthenticated", "Missing or invalid token", 401);
    var commands = new JsonArray(platform.Commands.Values.Where(c => grant == null || Platform.IsMessagesCommand(c.Name, deliveries, cancelOwn)).OrderBy(c => c.Name).Select(c => (JsonNode)new JsonObject
    {
        ["name"] = c.Name, ["description"] = c.Description, ["mode"] = c.Mode.ToString().ToLowerInvariant(), ["auth"] = c.Auth.ToString().ToLowerInvariant(), ["agent_tool"] = c.AgentTool, ["schema"] = c.Schema.DeepClone(),
    }).ToArray());
    if(maiWorker!=null && grant!=null &&
        MaiReplyHttp.Offer(platform,actor,grant.Identity,maiWorker,grant.Validate) is {} offer)
        return Results.Text(new JsonObject {["data"]=commands,["mai_reply"]=offer}.ToJsonString(),
            "application/json",Encoding.UTF8,200);
    return Ok(commands);
});
api.MapGet("/openapi.json", () => Results.Text(OpenApi.Build(platform, isolated, deliveries).ToJsonString(), "application/json"));
api.MapGet("/events", async (HttpContext ctx) =>
{
    if (Auth(ctx) is not { } actor) { ctx.Response.StatusCode = 401; return; }
    var after = long.TryParse(ctx.Request.Query["after"], out var a) ? a : long.TryParse(ctx.Request.Headers["Last-Event-ID"], out var b) ? b : -1;
    if (after < 0) after = platform.LastEventSeq();
    var json = ctx.Request.Query["format"] == "json";
    var wait = int.TryParse(ctx.Request.Query["wait"], out var w) ? Math.Clamp(w, 0, 30) : 25;
    if (!json) { ctx.Response.Headers.ContentType = "text/event-stream"; ctx.Response.Headers.CacheControl = "no-cache"; }
    var signal = new SemaphoreSlim(0);
    void OnEvt(long _) { if (signal.CurrentCount == 0) signal.Release(); }
    platform.EventAppended += OnEvt;
    try
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(wait);
        while (!ctx.RequestAborted.IsCancellationRequested)
        {
            var batch = EventFeed.Read(platform, actor, after, 200);
            if (batch.Count > 0)
            {
                after = batch[^1]["seq"]!.GetValue<long>();
                if (json) { await ctx.Response.WriteAsync(new JsonObject { ["data"] = new JsonObject { ["events"] = new JsonArray(batch.Select(e => (JsonNode)e).ToArray()), ["cursor"] = after } }.ToJsonString()); return; }
                foreach (var e in batch) await ctx.Response.WriteAsync($"id: {e["seq"]}\nevent: {e["type"]}\ndata: {e.ToJsonString()}\n\n");
                await ctx.Response.Body.FlushAsync();
                continue;
            }
            if (json && DateTimeOffset.UtcNow >= deadline) { await ctx.Response.WriteAsync(new JsonObject { ["data"] = new JsonObject { ["events"] = new JsonArray(), ["cursor"] = after } }.ToJsonString()); return; }
            if (!json) { await ctx.Response.WriteAsync(": keepalive\n\n"); await ctx.Response.Body.FlushAsync(); }
            try { await signal.WaitAsync(TimeSpan.FromSeconds(json ? Math.Max(1, (deadline - DateTimeOffset.UtcNow).TotalSeconds) : 15), ctx.RequestAborted); } catch (OperationCanceledException) { break; }
        }
    }
    finally { platform.EventAppended -= OnEvt; }
});
api.MapGet("/artifacts/{id}/content", (HttpContext ctx, string id) =>
{
    if (Auth(ctx) is not { } actor) return Err("unauthenticated", "Missing or invalid token", 401);
    try
    {
        var a = platform.Execute(actor, "artifacts.read", new JsonObject { ["id"] = id, ["max_chars"] = 100 })!;
        var blob = Path.Combine(platform.ArtifactDir, platform.Db.Read(c => (string)Institution.Core.Storage.Db.Scalar(c, null, "SELECT blob FROM artifacts WHERE id=$i", ("$i", id))!));
        return Results.File(blob, a["media_type"]!.ToString(), a["name"]!.ToString().Split('/').Last());
    }
    catch (DomainException ex) { return Err(ex.Code, ex.Message, ex.Status); }
});
api.MapGet("/files/{kind}/{file}", (HttpContext ctx, string kind, string file) =>
{
    if (Auth(ctx) is not { } actor) return Err("unauthenticated", "Missing or invalid token", 401);
    if (kind is not ("backups" or "handoff") || file.Contains('/') || file.Contains("..")) return Err("not_found", "Not found", 404);
    if (kind == "backups" && !actor.IsOwner) return Err("forbidden", "Owner only", 403);
    var path = Path.Combine(kind == "backups" ? platform.BackupDir : platform.HandoffDir, file);
    return File.Exists(path) ? Results.File(path, "application/octet-stream", file) : Err("not_found", "Not found", 404);
});
api.MapPost("/missions/import_result", async (HttpContext ctx) =>
{
    if (Auth(ctx) is not { } actor) return Err("unauthenticated", "Missing or invalid token", 401);
    var ms = new MemoryStream();
    await ctx.Request.Body.CopyToAsync(ms);
    if (ms.Length > 150_000_000) return Err("too_large", "Package too large", 413);
    ms.Position = 0;
    try { return Ok(platform.ImportHandoffResult(actor, ms, ctx.Request.Query["label"].ToString() is { Length: > 0 } l ? l : "external")); }
    catch (DomainException ex) { return Err(ex.Code, ex.Message, ex.Status); }
    catch (InvalidDataException) { return Err("invalid_package", "Not a zip file", 400); }
});

await app.RunAsync();
return 0;

namespace Institution.Server
{
    public sealed class WorkerHost(Platform p) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var w = new Worker(p);
            await w.RunAsync(stoppingToken);
        }
    }

    public static class EventFeed
    {
        public static List<JsonObject> Read(Platform p, Actor actor, long after, int limit)
        {
            var rows = p.Db.Read(c => Institution.Core.Storage.Db.Rows(c, null, "SELECT * FROM events WHERE seq>$a ORDER BY seq LIMIT $l", ("$a", after), ("$l", limit)));
            var outList = new List<JsonObject>();
            p.Db.Read(c =>
            {
                foreach (var r in rows)
                {
                    var visible = actor.IsOwner || r["actor_id"] as string == actor.PrincipalId || r["subject_id"] as string == actor.PrincipalId
                        || (r["organization_id"] is string o && Authz.Allowed(c, null, p.Clock, actor, "events.read", o));
                    if (!visible) continue;
                    outList.Add(new JsonObject { ["seq"] = (long)r["seq"]!, ["id"] = (string)r["id"]!, ["type"] = (string)r["type"]!, ["at"] = (string)r["at"]!, ["subject_id"] = r["subject_id"] as string,
                        ["organization_id"] = r["organization_id"] as string, ["actor_id"] = r["actor_id"] as string, ["correlation_id"] = r["correlation_id"] as string, ["v"] = 1, ["payload"] = J.P(r["payload"] as string) });
                }
                return 0;
            });
            // Return the cursor even for filtered-out events, so a client never re-reads them.
            if (outList.Count == 0 && rows.Count > 0) outList.Add(new JsonObject { ["seq"] = (long)rows[^1]["seq"]!, ["type"] = "cursor.advance", ["v"] = 1 });
            return outList;
        }
    }

    public static class OpenApi
    {
        public static JsonObject Build(Platform p, bool messagesOnly = false, bool deliveries = false)
        {
            var paths = new JsonObject();
            foreach (var c in p.Commands.Values.Where(c => !messagesOnly || Platform.IsMessagesCommand(c.Name, deliveries, p.Options.AllowOwnMessageCancellation)).OrderBy(c => c.Name))
                paths["/api/v1/commands/" + c.Name] = new JsonObject
                {
                    ["post"] = new JsonObject
                    {
                        ["summary"] = c.Description, ["operationId"] = c.Name.Replace('.', '_'),
                        ["parameters"] = new JsonArray(new JsonObject { ["name"] = "Idempotency-Key", ["in"] = "header", ["schema"] = new JsonObject { ["type"] = "string" } }),
                        ["requestBody"] = new JsonObject { ["content"] = new JsonObject { ["application/json"] = new JsonObject { ["schema"] = c.Schema.DeepClone() } } },
                        ["responses"] = new JsonObject { ["200"] = new JsonObject { ["description"] = "{data: result}" }, ["default"] = new JsonObject { ["description"] = "{error: {code, message}}" } },
                    },
                };
            return new JsonObject
            {
                ["openapi"] = "3.1.0", ["info"] = new JsonObject { ["title"] = "Institution API", ["version"] = "1" },
                ["components"] = new JsonObject { ["securitySchemes"] = new JsonObject { ["bearer"] = new JsonObject { ["type"] = "http", ["scheme"] = "bearer" } } },
                ["security"] = new JsonArray(new JsonObject { ["bearer"] = new JsonArray() }), ["paths"] = paths,
            };
        }
    }

    public static class Recovery
    {
        public static string NewOwnerToken(Platform p, string label)
        {
            var owner = p.Db.Read(c => Institution.Core.Storage.Db.Scalar(c, null, "SELECT id FROM principals WHERE is_owner=1") as string) ?? throw new InvalidOperationException("No owner yet; use the install code.");
            return p.Db.Write((c, tx) => Platform.IssueToken(c, tx, owner, label, Ids.Ts(p.Clock.Now)));
        }
    }

    public sealed record Cli(string Command, string DataDir, string? Positional, string[] Raw)
    {
        public static Cli Parse(string[] a)
        {
            var cmd = a.Length > 0 && !a[0].StartsWith("--") ? a[0] : "serve";
            var data = Get(a, "--data") ?? Environment.GetEnvironmentVariable("INSTITUTION_DATA") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/institution");
            var pos = a.Skip(1).FirstOrDefault(x => !x.StartsWith("--") && !IsValue(a, x));
            return new Cli(cmd, Path.GetFullPath(data), pos, a);
        }
        private static bool IsValue(string[] a, string x) { var i = Array.IndexOf(a, x); return i > 0 && a[i - 1].StartsWith("--") && a[i - 1] is not "--allow-remote"; }
        private static string? Get(string[] a, string k) { var i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        public string? Get(string k) => Get(Raw, k);
        public bool Has(string k) => Raw.Contains(k);
        public string? ReadPassphrase() => Get("--passphrase-file") is string f ? File.ReadAllText(f).Trim() : null;
    }
}
