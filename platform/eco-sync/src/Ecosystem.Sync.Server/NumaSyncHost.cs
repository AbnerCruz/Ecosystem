using System.Security.Cryptography.X509Certificates;
using Microsoft.Data.Sqlite;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Server;

/// <summary>Explicit Numa composition. The trusted caller supplies an already provisioned namespace.</summary>
public static class NumaSyncHost
{
    public sealed record Options(string Issuer, string Audience, string Client, Uri ServiceOrigin,
        string ServiceInstance, string HistoryGeneration, string Url);

    /// <summary>
    /// The history generation is held outside both databases and their backup. Restore requires stopping
    /// the service and configuring a different generation before reopening the restored history.
    /// </summary>
    public static WebApplication CreateLaboratory(string instanceRoot, Options options, IEnumerable<RsaSecurityKey> publicKeys,
        X509Certificate2? loopbackCertificate = null)
    {
        var profile = ValidateProfile(instanceRoot, options, publicKeys, loopbackCertificate, preflight: false);
        return EcoSyncServer.CreateNumaLaboratory(new EcoSyncOptions
        {
            Url = options.Url, DatabasePath = profile.HistoryPath, RequireExistingHistory = true
        }, profile.Resolver, profile.Access, loopbackCertificate);
    }

    internal static WebApplication CreateService(string instanceRoot, Options options, IEnumerable<RsaSecurityKey> publicKeys)
    {
        NumaServiceSocket.RequireListener(options.Url);
        var profile = ValidateProfile(instanceRoot, options, publicKeys, null, preflight: false, service: true);
        return EcoSyncServer.CreateNumaService(new EcoSyncOptions
        {
            Url = options.Url, DatabasePath = profile.HistoryPath, RequireExistingHistory = true
        }, profile.Resolver, profile.Access, options.ServiceOrigin);
    }

    internal static void Check(string instanceRoot, Options options, IEnumerable<RsaSecurityKey> publicKeys)
    {
        var profile = ValidateProfile(instanceRoot, options, publicKeys, null, preflight: true,
            service: options.Url.StartsWith("unix:", StringComparison.Ordinal));
        SyncDatabaseHistory.CheckOffline(profile.HistoryPath);
    }

    private static (EcoAccessTokenResolver Resolver, NumaSyncAccess Access, string HistoryPath) ValidateProfile(
        string instanceRoot, Options options, IEnumerable<RsaSecurityKey> publicKeys, X509Certificate2? loopbackCertificate,
        bool preflight, bool service = false)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(publicKeys);
        RefuseAmbientConfiguration(Environment.GetEnvironmentVariable);
        if (!Validation.Token(options.HistoryGeneration, 64))
            throw new ArgumentException("Expected an explicit external history generation.", nameof(options));
        if (service)
        {
            NumaServiceSocket.Validate(options.Url);
            if (options.Client.Equals("eco-hub", StringComparison.OrdinalIgnoreCase) ||
                options.Audience.Equals("eco-hub", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The Hub registration cannot serve Numa.");
        }
        else
        {
            if (!Uri.TryCreate(options.Url, UriKind.Absolute, out var address) || address.PathAndQuery != "/" ||
                address.UserInfo.Length != 0 || address.Fragment.Length != 0 || options.Url.Contains(';') ||
                StartupGuard.DevModeProblem(options.Url, Environment.GetEnvironmentVariable) is not null)
                throw new ArgumentException("Expected one loopback listen address.", nameof(options));
            if ((address.Scheme == Uri.UriSchemeHttps) != (loopbackCertificate is not null) || loopbackCertificate is { HasPrivateKey: false })
                throw new ArgumentException("HTTPS verification requires an explicit laboratory certificate.", nameof(loopbackCertificate));
        }

        instanceRoot = NumaSyncOffline.RequirePrivateDirectory(instanceRoot);
        var authorityPath = VerifiedSyncHost.AuthorizationPath(instanceRoot, options.Issuer, options.Audience);
        var historyPath = VerifiedSyncHost.HistoryPath(instanceRoot, options.Issuer, options.Audience);
        NumaSyncOffline.RequireDataDirectory(Path.GetDirectoryName(authorityPath)!);
        NumaSyncOffline.RequireRegularFile(authorityPath);
        NumaSyncOffline.RequireRegularFile(historyPath);
        var authority = preflight ? SqliteAuthorization.OpenForPreflight(authorityPath) : SqliteAuthorization.OpenExisting(authorityPath);
        var bindings = new SqliteNumaVaultBindings(authority);
        bindings.RequireMigrated();
        var keys = publicKeys.Take(17).ToArray();
        var resolver = new EcoAccessTokenResolver(options.Issuer, options.Audience, keys, [options.Client], authority, authority)
        { RequireNumaAccessToken = service };
        var confirmation = new NumaVaultConfirmationService(options.Issuer, options.Audience, options.Client,
            options.ServiceOrigin, options.ServiceInstance, keys, authority, bindings);
        var access = new NumaSyncAccess(authority, bindings, resolver, confirmation, options.HistoryGeneration, new SyncDatabaseHistory(historyPath));
        return (resolver, access, historyPath);
    }

    internal static void RefuseAmbientConfiguration(Func<string, string?> env)
    {
        if (new[] { "ECO_SYNC_DEV_TOKENS", "ECO_SYNC_DB", "ECO_SYNC_URL" }.Concat(StartupGuard.OperationalKeys)
            .Any(name => !string.IsNullOrWhiteSpace(env(name))))
            throw new InvalidOperationException("Explicit Numa configuration cannot accompany ambient Sync configuration.");
    }
}

internal sealed class NumaSyncAccess(SqliteAuthorization authority, SqliteNumaVaultBindings bindings,
    EcoAccessTokenResolver resolver, NumaVaultConfirmationService confirmation, string generation, ISpaceHistory history)
{
    private const string VaultHeader = "X-Numa-Vault", HistoryHeader = "X-Numa-History";

    internal bool IsReady() => bindings.IsReady();

    public IDisposable HoldAuthorizationForWrite()
    {
        var connection = authority.Open();
        try { return new WriterReservation(connection, connection.BeginTransaction(deferred: false)); }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private sealed class WriterReservation(SqliteConnection connection, SqliteTransaction transaction) : IDisposable
    {
        public void Dispose()
        {
            try { transaction.Dispose(); }
            finally { connection.Dispose(); }
        }
    }

    public async Task<IResult> Discover(HttpRequest request, CancellationToken ct)
    {
        request.HttpContext.Response.Headers.CacheControl = "no-store";
        if (request.QueryString.HasValue)
            return Failure(400, "invalid_input", "consulta do vínculo não aceita parâmetros");
        var token = Bearer(request);
        if (token is null) return TenantFailure(NumaVaultConfirmationStatus.Unauthenticated);
        try
        {
            var principal = await resolver.ResolveAsync(token, ct);
            if (principal is null) return TenantFailure(NumaVaultConfirmationStatus.Unauthenticated);
            var result = await Confirm(principal.Id, token, ct);
            if (result.Binding is not { } binding) return TenantFailure(result.Status);
            return BindingResult(binding);
        }
        catch (Exception e) when (e is SqliteException or NumaVaultSchemaException)
        {
            return TenantFailure(NumaVaultConfirmationStatus.Unavailable);
        }
    }

    public async Task<IResult> Activate(HttpRequest request, CancellationToken ct)
    {
        request.HttpContext.Response.Headers.CacheControl = "no-store";
        // No body, query, path ID or cookies influence which subject/space is allocated.
        if (request.QueryString.HasValue || request.ContentLength is > 0 ||
            request.Headers.ContainsKey("Transfer-Encoding") ||
            request.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
            return Failure(400, "invalid_input", "ativação não aceita parâmetros nem corpo");
        var token = Bearer(request);
        if (token is null) return TenantFailure(NumaVaultConfirmationStatus.Unauthenticated);
        try
        {
            var principal = await resolver.ResolveAsync(token, ct);
            if (principal is null) return TenantFailure(NumaVaultConfirmationStatus.Unauthenticated);
            var existing = await Confirm(principal.Id, token, ct);
            if (existing.Binding is { } previous) return BindingResult(previous);
            if (existing.Status != NumaVaultConfirmationStatus.NotFound) return TenantFailure(existing.Status);
            var created = await bindings.ActivateFirstAsync(principal.Id, history,
                pending => resolver.ResolveAsync(token, pending), ct);
            if (created is null) return TenantFailure(NumaVaultConfirmationStatus.Unavailable);
            // Concurrent activation, existing manual authorization or revocation: the
            // same live confirmation path decides what may be revealed. No rebind.
            if (await resolver.ResolveAsync(token, ct) is not { } current || current.Id != principal.Id)
                return TenantFailure(NumaVaultConfirmationStatus.Unauthenticated);
            var result = await Confirm(principal.Id, token, ct);
            return result.Binding is { } binding ? BindingResult(binding) : TenantFailure(result.Status);
        }
        catch (Exception e) when (e is SqliteException or NumaVaultSchemaException)
        { return TenantFailure(NumaVaultConfirmationStatus.Unavailable); }
    }

    private IResult BindingResult(NumaVaultBinding binding) => Results.Json(new
    {
        binding.Issuer, binding.Audience, binding.Client, binding.ServiceOrigin, binding.ServiceInstance,
        binding.Subject, binding.VaultId, binding.Space, AllowLocalEdits = true, HistoryGeneration = generation
    }, Wire.Json);

    public async Task<IResult?> RestrictAsync(HttpRequest request, string subject, string token, string space, CancellationToken ct)
    {
        try
        {
            var result = await Confirm(subject, token, ct);
            if (result.Binding is not { } binding) return TenantFailure(result.Status);
            if (binding.Space != space) return TenantFailure(NumaVaultConfirmationStatus.NotFound);
            if (!HeaderEquals(request, VaultHeader, binding.VaultId))
                return Failure(403, "forbidden", "vínculo atual do cofre obrigatório");
            if (!HeaderEquals(request, HistoryHeader, generation))
                return Failure(409, "history_generation_changed", "confirme a geração do histórico antes de sincronizar");
            return null;
        }
        catch (Exception e) when (e is SqliteException or NumaVaultSchemaException)
        {
            return TenantFailure(NumaVaultConfirmationStatus.Unavailable);
        }
    }

    private async ValueTask<NumaVaultConfirmation> Confirm(string subject, string token, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var vaultId = bindings.FindCanonicalVault(subject);
        if (vaultId is null) return new(NumaVaultConfirmationStatus.NotFound);
        var result = await confirmation.ConfirmAsync(token, vaultId, ct);
        return result.Binding is { } binding && binding.Subject != subject
            ? new(NumaVaultConfirmationStatus.Unauthenticated)
            : result;
    }

    internal static string? Bearer(HttpRequest request)
    {
        var value = request.Headers.Authorization;
        return value.Count == 1 && value[0] is { Length: > 7 } header &&
            header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
    }

    private static bool HeaderEquals(HttpRequest request, string name, string expected) =>
        request.Headers.TryGetValue(name, out var actual) && actual.Count == 1 && actual[0] == expected;

    private static IResult TenantFailure(NumaVaultConfirmationStatus status) => status switch
    {
        NumaVaultConfirmationStatus.Unauthenticated => new DiscoveryUnauthenticated(),
        NumaVaultConfirmationStatus.ReadOnly => Failure(403, "forbidden", "vínculo sem concessão vigente de escrita"),
        NumaVaultConfirmationStatus.NotFound => Failure(404, "not_found", "vínculo não encontrado"),
        _ => Results.StatusCode(503)
    };

    private static IResult Failure(int status, string code, string message) =>
        Results.Json(new ErrorResponse(new ErrorBody(code, message)), Wire.Json, statusCode: status);

    private sealed class DiscoveryUnauthenticated : IResult
    {
        public Task ExecuteAsync(HttpContext context)
        {
            context.Response.Headers.WWWAuthenticate = "Bearer";
            return Failure(401, "unauthenticated", "token ausente, inválido ou revogado").ExecuteAsync(context);
        }
    }
}
