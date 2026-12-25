using System.Collections.Concurrent;
using System.Text.Json;

namespace Ecosystem.Sync.Server;

public enum SpaceAccess { Read, ReadWrite }

/// <summary>Who is calling and which spaces they may touch. A space not listed here does not exist for them.</summary>
public sealed record Principal(string Id, IReadOnlyDictionary<string, SpaceAccess> Spaces);

/// <summary>
/// Turns a bearer token into a principal. Called on every request (no caching in the server), so a revoked token stops
/// working at once. A real identity provider is an open decision (ADR-0053); nothing here implements one.
/// </summary>
public interface IPrincipalResolver
{
    ValueTask<Principal?> ResolveAsync(string bearerToken, CancellationToken ct);
}

/// <summary>
/// Optional operational probe of existing local dependencies. No provisioning, schema repair or credentials.
/// A positive result does not grant access or substitute for per-request authorization.
/// </summary>
public interface IReadinessProbe
{
    bool IsReady();
}

/// <summary>
/// DEVELOPMENT AND TEST ONLY. Static tokens kept in memory, no hashing, no expiry, no rotation. It exists so the contract
/// and the isolation can be exercised; it must never face a network that is not the developer's own loopback.
/// </summary>
public sealed class DevStaticTokenResolver : IPrincipalResolver
{
    private readonly ConcurrentDictionary<string, Principal> _tokens = new(StringComparer.Ordinal);

    public DevStaticTokenResolver Add(string token, string principalId, params (string Space, SpaceAccess Access)[] spaces)
    {
        _tokens[token] = new Principal(principalId, spaces.ToDictionary(s => s.Space, s => s.Access, StringComparer.Ordinal));
        return this;
    }

    public bool Revoke(string token) => _tokens.TryRemove(token, out _);

    public ValueTask<Principal?> ResolveAsync(string bearerToken, CancellationToken ct) =>
        ValueTask.FromResult(_tokens.GetValueOrDefault(bearerToken));

    /// <summary>[{"token":"...","principal":"p1","spaces":{"s1":"rw","s2":"r"}}]</summary>
    public static DevStaticTokenResolver FromJson(string json)
    {
        var resolver = new DevStaticTokenResolver();
        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var spaces = e.GetProperty("spaces").EnumerateObject()
                .Select(p => (p.Name, p.Value.GetString() == "rw" ? SpaceAccess.ReadWrite : SpaceAccess.Read)).ToArray();
            resolver.Add(e.GetProperty("token").GetString()!, e.GetProperty("principal").GetString()!, spaces);
        }
        return resolver;
    }
}
