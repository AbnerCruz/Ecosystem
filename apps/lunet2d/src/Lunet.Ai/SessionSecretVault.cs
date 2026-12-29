using System.Text.Json;
using Lunet.Core;

namespace Lunet.Ai;

/// <summary>
/// Session-only vault: secrets live in memory. When a legacy plaintext <paramref name="legacySecretsFile"/>
/// is known, <see cref="Delete"/> also removes that entry from the file so a cleared AI key does not
/// return on the next launch (LUN-R39 B4). Never writes new secret values as plaintext.
/// </summary>
public sealed class SessionSecretVault(string? legacySecretsFile = null) : ISecretVault
{
    private readonly MemorySecretVault _memory = new();

    public string? Get(string name) => _memory.Get(name);

    public void Set(string name, string value) => _memory.Set(name, value);

    public void Delete(string name)
    {
        _memory.Delete(name);
        RemoveFromLegacyFile(name);
    }

    private void RemoveFromLegacyFile(string name)
    {
        if (string.IsNullOrWhiteSpace(legacySecretsFile) || !File.Exists(legacySecretsFile)) return;
        try
        {
            var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(legacySecretsFile))
                          ?? new Dictionary<string, string>(StringComparer.Ordinal);
            if (!entries.Remove(name)) return;
            if (entries.Count == 0)
            {
                File.Delete(legacySecretsFile);
                return;
            }

            var temporary = legacySecretsFile + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(entries));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temporary, legacySecretsFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Best-effort: memory already forgot the key; a leftover file entry is still better than resurrecting
            // into memory this session. Next Open will re-seed unless Delete succeeded.
        }
    }
}
