using Microsoft.Data.Sqlite;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Server;

/// <summary>
/// Reads an already-authorized binding in this issuer/audience/instance namespace.
/// No write or self-registration action is provided. The opaque vault id is not a local path.
/// </summary>
public interface INumaVaultBindings
{
    ValueTask<string?> FindSpaceAsync(string authenticatedSubject, string vaultId, CancellationToken cancellationToken);
}

public enum NumaVaultConfirmationStatus { InvalidInput, Unauthenticated, NotFound, ReadOnly, Unavailable, Confirmed }
public sealed record NumaVaultBinding(string Issuer, string Audience, string Client, Uri ServiceOrigin,
    string ServiceInstance, string Subject, string VaultId, string Space);
public sealed record NumaVaultConfirmation(NumaVaultConfirmationStatus Status, NumaVaultBinding? Binding = null);

/// <summary>
/// P25 confirmation for an already-provisioned vault. This is not an offline lease, a binding writer,
/// or a substitute for live P12 push/pull checks. No HTTP endpoint or host activation is introduced here.
/// </summary>
public sealed class NumaVaultConfirmationService
{
    private readonly EcoAccessTokenResolver _identity;
    private readonly INumaVaultBindings _bindings;
    private readonly string _issuer, _audience, _numaClient, _instance;
    private readonly Uri _origin;

    public NumaVaultConfirmationService(string issuer, string audience, string numaClient, Uri serviceOrigin,
        string serviceInstance, IEnumerable<RsaSecurityKey> publicKeys, SqliteAuthorization authority,
        INumaVaultBindings existingBindings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(numaClient);
        ArgumentNullException.ThrowIfNull(serviceOrigin);
        if (!serviceOrigin.IsAbsoluteUri || serviceOrigin.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrEmpty(serviceOrigin.Host) || serviceOrigin.AbsolutePath != "/" ||
            serviceOrigin.UserInfo.Length != 0 || serviceOrigin.Query.Length != 0 || serviceOrigin.Fragment.Length != 0)
            throw new ArgumentException("Expected an explicit HTTPS service origin.", nameof(serviceOrigin));
        if (!Validation.Token(serviceInstance, 64))
            throw new ArgumentException("Expected a stable instance identifier.", nameof(serviceInstance));
        ArgumentNullException.ThrowIfNull(authority);
        _identity = new EcoAccessTokenResolver(issuer, audience, publicKeys, [numaClient], authority, authority);
        _bindings = existingBindings ?? throw new ArgumentNullException(nameof(existingBindings));
        (_issuer, _audience, _numaClient, _origin, _instance) = (issuer, audience, numaClient, serviceOrigin, serviceInstance);
    }

    public async ValueTask<NumaVaultConfirmation> ConfirmAsync(string bearerToken, string vaultId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Validation.Token(vaultId, 64)) return new(NumaVaultConfirmationStatus.InvalidInput);
        try
        {
            var principal = await _identity.ResolveAsync(bearerToken, ct);
            if (principal is null) return new(NumaVaultConfirmationStatus.Unauthenticated);
            var space = await _bindings.FindSpaceAsync(principal.Id, vaultId, ct);
            if (space is null || !Validation.Token(space, 64))
                return new(NumaVaultConfirmationStatus.NotFound);

            // The lookup may wait; read live grants/revocations again before returning a binding.
            var current = await _identity.ResolveAsync(bearerToken, ct);
            if (current is null || current.Id != principal.Id) return new(NumaVaultConfirmationStatus.Unauthenticated);
            if (!current.Spaces.TryGetValue(space, out var access))
                return new(NumaVaultConfirmationStatus.NotFound);
            if (access != SpaceAccess.ReadWrite) return new(NumaVaultConfirmationStatus.ReadOnly);
            // A binding can be revoked independently of a live space grant.
            if (await _bindings.FindSpaceAsync(principal.Id, vaultId, ct) != space)
                return new(NumaVaultConfirmationStatus.NotFound);
            return new(NumaVaultConfirmationStatus.Confirmed,
                new(_issuer, _audience, _numaClient, _origin, _instance, principal.Id, vaultId, space));
        }
        catch (Exception e) when (e is SqliteException or NumaVaultSchemaException) { return new(NumaVaultConfirmationStatus.Unavailable); }
    }
}
