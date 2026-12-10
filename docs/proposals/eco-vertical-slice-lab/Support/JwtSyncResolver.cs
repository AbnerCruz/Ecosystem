using EcoIdentityLab;

namespace EcoVerticalSliceLab;

/// <summary>
/// Adapter from the identity-lab resolver to the server's <c>IPrincipalResolver</c>. The two interfaces have the same shape on purpose
/// (the identity lab copied it); only the Principal/SpaceAccess types differ, so this maps them one to one and adds nothing: no cache,
/// no extra grants, fail closed (null -> 401). The inner resolver is not thread-safe, hence the lock.
/// </summary>
public sealed class JwtSyncResolver(JwtPrincipalResolver inner) : Ecosystem.Sync.Server.IPrincipalResolver
{
    private readonly object _gate = new();
    public int Validations { get; private set; }

    public ValueTask<Ecosystem.Sync.Server.Principal?> ResolveAsync(string bearerToken, CancellationToken ct)
    {
        EcoIdentityLab.Principal? p;
        lock (_gate) { Validations++; p = inner.Validate(bearerToken); }
        if (p is null) return ValueTask.FromResult<Ecosystem.Sync.Server.Principal?>(null);
        var spaces = p.Spaces.ToDictionary(s => s.Key,
            s => s.Value == EcoIdentityLab.SpaceAccess.ReadWrite ? Ecosystem.Sync.Server.SpaceAccess.ReadWrite : Ecosystem.Sync.Server.SpaceAccess.Read,
            StringComparer.Ordinal);
        return ValueTask.FromResult<Ecosystem.Sync.Server.Principal?>(new Ecosystem.Sync.Server.Principal(p.Id, spaces));
    }
}
