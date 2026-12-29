using System.Collections.Concurrent;
using Lunet.Core;

namespace Lunet.Ai;

/// <summary>In-memory secret store for one process lifetime. Never writes to disk.</summary>
public sealed class MemorySecretVault : ISecretVault
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    public string? Get(string name) => _values.TryGetValue(name, out var value) ? value : null;

    public void Set(string name, string value) => _values[name] = value;

    public void Delete(string name) => _values.TryRemove(name, out _);
}
