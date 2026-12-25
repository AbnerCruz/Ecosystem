using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

namespace Ecosystem.Sync.Server;

/// <summary>The eco-sync v1 HTTP surface. Nothing here knows what a record means (a note, a task): it stores and orders opaque bodies.</summary>
public static class EcoSyncServer
{
    private const string Base = "/eco-sync/v1";

    public static WebApplication Create(EcoSyncOptions options, IPrincipalResolver resolver)
        => CreateApp(options, resolver, laboratory: false);

    public static WebApplication CreateLaboratory(EcoSyncOptions options, IPrincipalResolver resolver)
    {
        if (StartupGuard.DevModeProblem(options.Url, Environment.GetEnvironmentVariable) is { } problem)
            throw new ArgumentException(problem, nameof(options));
        return CreateApp(options, resolver, laboratory: true);
    }

    internal static WebApplication CreateNumaLaboratory(EcoSyncOptions options, IPrincipalResolver resolver,
        NumaSyncAccess access, X509Certificate2? loopbackCertificate)
        => CreateApp(options, resolver, laboratory: true, access, loopbackCertificate);

    internal static WebApplication CreateNumaService(EcoSyncOptions options, IPrincipalResolver resolver,
        NumaSyncAccess access, Uri origin)
        => CreateApp(options, resolver, laboratory: false, access, serviceOrigin: origin);

    private static WebApplication CreateApp(EcoSyncOptions options, IPrincipalResolver resolver, bool laboratory,
        NumaSyncAccess? numa = null, X509Certificate2? loopbackCertificate = null, Uri? serviceOrigin = null)
    {
        var builder = serviceOrigin is null ? WebApplication.CreateBuilder() :
            WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Logging.ClearProviders();
        if (serviceOrigin is null) builder.WebHost.UseUrls(options.Url);
        else builder.Configuration.Sources.Clear();
        builder.WebHost.ConfigureKestrel(k =>
        {
            // The default Kestrel endpoint configuration wins over UseUrls. The laboratory
            // uses only the guarded addresses, including after configuration reloads.
            if (laboratory || serviceOrigin is not null)
                k.Configure(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), reloadOnChange: false);
            if (serviceOrigin is not null)
            {
                k.ListenHandle(NumaServiceSocket.Descriptor, endpoint => endpoint.Protocols = Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols.Http1);
                k.Limits.MaxConcurrentConnections = 32;
                k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
                k.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(30);
            }
            if (loopbackCertificate is not null)
                k.ConfigureHttpsDefaults(https => https.ServerCertificate = loopbackCertificate);
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = options.MaxRequestBytes;
        });
        var store = new SyncStore(options.DatabasePath, options.MaxBodyBytes, options.RequireExistingHistory);
        builder.Services.AddSingleton(store);
        var app = builder.Build();
        app.Lifetime.ApplicationStopped.Register(store.Dispose);

        if (serviceOrigin is not null)
            app.Use(async (context, next) =>
            {
                // Only the approved edge can connect. Do not derive identity, URLs
                // or authority from forwarded headers. Require an exact route match.
                context.Response.Headers.CacheControl = "no-store";
                if (!string.Equals(context.Request.Host.Value, serviceOrigin.Authority, StringComparison.OrdinalIgnoreCase) ||
                    context.Request.Headers["X-Forwarded-Proto"].ToString() != "https")
                {
                    context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
                    return;
                }
                await next();
            });

        // Operations-only routes. Keep them outside the edge's exact /eco-sync/v1 allow-list.
        // No changes to public client metadata, authority checks or the approved proxy routes.
        if (laboratory || serviceOrigin is not null)
        {
            app.MapGet("/health/live", (HttpResponse response) =>
            {
                response.Headers.CacheControl = "no-store";
                return Results.Json(new { status = "live" }, Wire.Json);
            });
            app.MapGet("/health/ready", (HttpResponse response) =>
            {
                response.Headers.CacheControl = "no-store";
                var ready = false;
                try
                {
                    ready = store.IsReady() && (resolver is not IReadinessProbe probe || probe.IsReady()) &&
                            (numa is null || numa.IsReady());
                }
                catch { /* Fixed fail-closed operational response, never disclose paths or diagnostics. */ }
                return Results.Json(new { status = ready ? "ready" : "unavailable" }, Wire.Json,
                    statusCode: ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
            });
        }

        app.MapGet(Base + "/info", () => Results.Json(new InfoResponse(Wire.ContractName, Wire.ContractVersion, options.MaxBodyBytes, options.MaxPullLimit), Wire.Json));

        if (numa is not null)
        {
            app.MapGet(Base + "/me/vault", (HttpRequest http, CancellationToken ct) => numa.Discover(http, ct));
            app.MapPost(Base + "/me/vault/activate", (HttpRequest http, CancellationToken ct) => numa.Activate(http, ct));
        }

        app.MapPost(Base + "/spaces/{space}/push", async (string space, HttpRequest http, CancellationToken ct) =>
        {
            var auth = await Authorize(http, resolver, space, write: true, ct, numa);
            if (auth.Failure is { } denied) return denied;
            if (http.ContentLength > options.MaxRequestBytes)
            {
                // The body is not read. Closing the connection abruptly while the client is still sending makes some clients
                // see "response ended prematurely" instead of the 413; announce the close so the answer is delivered whole.
                http.HttpContext.Response.Headers.Connection = "close";
                return Error(413, "payload_too_large", "requisição acima do limite");
            }
            PushRequest? request;
            try
            {
                http.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = options.MaxRequestBytes;
                request = await JsonSerializer.DeserializeAsync<PushRequest>(http.Body, Wire.Json, ct);
            }
            catch (BadHttpRequestException e) when (e.StatusCode == 413) { return Error(413, "payload_too_large", "requisição acima do limite"); }
            catch (JsonException) { return Error(400, "invalid_input", "JSON inválido ou com campos desconhecidos"); }
            if (request is null) return Error(400, "invalid_input", "corpo ausente");
            if (Validation.Check(request, options.MaxBodyBytes) is { } problem)
                return Error(problem.Contains("limite") ? 413 : 400, problem.Contains("limite") ? "payload_too_large" : "invalid_input", problem);
            var author = auth.Principal!.Id;
            IResult? refusal = null;
            async Task<bool> StillAuthorized()
            {
                refusal = await Recheck(http, resolver, space, author, write: true, ct, numa);
                return refusal is null;
            }
            try
            {
                // Keep the authority reservation across the history commit in this profile.
                // A concurrent operator withdrawal is serialized before or after this mutation.
                using var reservation = numa?.HoldAuthorizationForWrite();
                var response = await store.PushAuthorizedAsync(space, request, author, StillAuthorized, ct);
                return response is null ? refusal ?? Unauthenticated() : Results.Json(response, Wire.Json);
            }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 5 or 6) // SQLITE_BUSY / SQLITE_LOCKED: another process holds the database; nothing was written
            {
                http.HttpContext.Response.Headers.RetryAfter = "1";
                return Results.StatusCode(503); // transport-level retry signal, outside the v1 error envelope; the same op is idempotent
            }
        });

        app.MapGet(Base + "/spaces/{space}/pull", async (string space, HttpRequest http, CancellationToken ct) =>
        {
            var auth = await Authorize(http, resolver, space, write: false, ct, numa);
            if (auth.Failure is { } denied) return denied;
            // each parameter at most once: "limit=5&limit=6x" must not be read as one thing by a proxy and another by us
            if (http.Query["cursor"].Count > 1 || http.Query["limit"].Count > 1 || http.Query["type"].Count > 1) return Error(400, "invalid_input", "parâmetro repetido");
            if (!Cursor.TryDecode(http.Query["cursor"].FirstOrDefault(), out var after)) return Error(400, "invalid_input", "cursor inválido");
            var limit = options.DefaultPullLimit;
            if (http.Query["limit"].FirstOrDefault() is { } l && (l.Length is 0 or > 9 || !l.All(char.IsAsciiDigit) || (limit = int.Parse(l, System.Globalization.CultureInfo.InvariantCulture)) < 1 || limit > options.MaxPullLimit))
                return Error(400, "invalid_input", "limit fora de 1.." + options.MaxPullLimit);
            var type = http.Query["type"].FirstOrDefault();
            if (type is not null && !Validation.Token(type, 64)) return Error(400, "invalid_input", "type inválido");
            PullResponse? page;
            try { page = store.Pull(space, after, limit, type); }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 5 or 6)
            {
                http.HttpContext.Response.Headers.RetryAfter = "1";
                return Results.StatusCode(503);
            }
            if (await Recheck(http, resolver, space, auth.Principal!.Id, write: false, ct, numa) is { } refusal)
                return refusal;
            return page is not null
                ? Results.Json(page, Wire.Json)
                : Error(400, "invalid_input", "cursor além da cabeça do espaço (emitido por outra história ou por um backup mais novo); recomece sem cursor");
        });

        return app;
    }

    private readonly record struct Auth(Principal? Principal, IResult? Failure);

    private static async Task<IResult?> Recheck(HttpRequest http, IPrincipalResolver resolver, string space,
        string subject, bool write, CancellationToken ct, NumaSyncAccess? numa)
    {
        var current = await Authorize(http, resolver, space, write, ct, numa);
        if (current.Failure is not null) return current.Failure;
        return current.Principal?.Id == subject ? null : Unauthenticated();
    }

    private static async Task<Auth> Authorize(HttpRequest http, IPrincipalResolver resolver, string space, bool write, CancellationToken ct, NumaSyncAccess? numa)
    {
        var header = http.Headers.Authorization.ToString();
        var token = numa is null
            ? header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && header.Length > 7 ? header[7..].Trim() : null
            : NumaSyncAccess.Bearer(http);
        if (token is null) return new(null, Unauthenticated());
        Principal? principal;
        try { principal = await resolver.ResolveAsync(token, ct); }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Authorization is unavailable. Never fall back to cached grants or touch history.
            http.HttpContext.Response.Headers.RetryAfter = "1";
            return new(null, Results.StatusCode(503));
        }

        if (principal is null) return new(null, Unauthenticated());
        if (!Validation.Token(space, 64) || !principal.Spaces.TryGetValue(space, out var access))
            return new(principal, Error(404, "not_found", "espaço não encontrado")); // the same answer for "not yours" and "does not exist"
        if (write && access != SpaceAccess.ReadWrite) return new(principal, Error(403, "forbidden", "espaço somente leitura para este principal"));
        var refusal = numa is null ? null : await numa.RestrictAsync(http, principal.Id, token, space, ct);
        return new(principal, refusal);
    }

    private static IResult Unauthenticated() => Error(401, "unauthenticated", "token ausente, inválido ou revogado", bearer: true);

    private static IResult Error(int status, string code, string message, bool bearer = false) =>
        new ErrorResult(status, new ErrorResponse(new ErrorBody(code, message)), bearer);

    private sealed class ErrorResult(int status, ErrorResponse body, bool bearer) : IResult
    {
        public async Task ExecuteAsync(HttpContext context)
        {
            context.Response.StatusCode = status;
            if (bearer) context.Response.Headers.WWWAuthenticate = "Bearer";
            await context.Response.WriteAsJsonAsync(body, Wire.Json);
        }
    }
}
