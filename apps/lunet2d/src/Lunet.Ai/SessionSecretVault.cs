using System.Text.Json;
using Lunet.Core;

namespace Lunet.Ai;

/// <summary>
/// Session-only vault used when the OS vault is unavailable (LUN-R39). Secrets live in memory. Legacy entries of
/// the old plaintext file are loaded at creation; deleting or replacing one also removes it from that file, so the
/// old value does not come back on the next launch. No new secret value is ever written to disk.
/// </summary>
public sealed class SessionSecretVault : ISecretVault
{
    private readonly MemorySecretVault _memory = new();
    private readonly string? _legacyFile;
    private readonly Lock _gate = new();

    public SessionSecretVault(string? legacySecretsFile = null)
    {
        _legacyFile = legacySecretsFile;
        if (string.IsNullOrWhiteSpace(_legacyFile) || !File.Exists(_legacyFile))
        {
            Migration = new SecretMigrationResult(SecretMigrationStatus.NothingToMigrate, 0);
            return;
        }
        try
        {
            var entries = ReadLegacy();
            foreach (var (name, value) in entries)
                if (value is not null) _memory.Set(name, value);
            Migration = new SecretMigrationResult(SecretMigrationStatus.SeededSessionKeptFile, entries.Count);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Migration = new SecretMigrationResult(SecretMigrationStatus.FailedPreserved, 0, ex.GetType().Name);
        }
    }

    public SecretMigrationResult Migration { get; }

    public string? Get(string name) => _memory.Get(name);

    public void Set(string name, string value)
    {
        lock (_gate)
        {
            RemoveFromLegacy(name, keepIfEqualTo: value);
            _memory.Set(name, value);
        }
    }

    public void Delete(string name)
    {
        lock (_gate)
        {
            RemoveFromLegacy(name, keepIfEqualTo: null);
            _memory.Delete(name);
        }
    }

    private Dictionary<string, string> ReadLegacy() =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_legacyFile!)) ?? [];

    private void RemoveFromLegacy(string name, string? keepIfEqualTo)
    {
        if (string.IsNullOrWhiteSpace(_legacyFile) || !File.Exists(_legacyFile)) return;
        Dictionary<string, string> entries;
        try { entries = ReadLegacy(); }
        catch (JsonException) { return; } // unreadable legacy content is never loaded back either
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Não foi possível atualizar o arquivo antigo de segredos.", ex);
        }
        if (!entries.TryGetValue(name, out var legacy)) return;
        if (keepIfEqualTo is not null && string.Equals(legacy, keepIfEqualTo, StringComparison.Ordinal)) return;
        entries.Remove(name);
        try
        {
            if (entries.Count == 0)
            {
                File.Delete(_legacyFile);
                return;
            }
            var temporary = _legacyFile + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(entries));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temporary, _legacyFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Não foi possível atualizar o arquivo antigo de segredos.", ex);
        }
    }
}
