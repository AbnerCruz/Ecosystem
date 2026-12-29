using System.Text.Json;
using Lunet.Core;

namespace Lunet.Ai;

/// <summary>Outcome of migrating a legacy plaintext JSON secret file into an <see cref="ISecretVault"/>.</summary>
public enum SecretMigrationStatus
{
    /// <summary>No legacy file, or file empty — nothing to do.</summary>
    NothingToMigrate,

    /// <summary>All entries written and verified; legacy file deleted.</summary>
    MigratedAndDeleted,

    /// <summary>Write or verify failed; legacy file left intact so the secret is not lost.</summary>
    FailedPreserved,

    /// <summary>
    /// Entries seeded into a non-persistent (session) vault; legacy file intentionally kept
    /// so a later launch with an OS vault can finish the migration.
    /// </summary>
    SeededSessionKeptFile,
}

/// <summary>Result of <see cref="SecretVaultMigration.MigrateLegacyFile"/>.</summary>
public sealed record SecretMigrationResult(SecretMigrationStatus Status, int EntryCount, string? Error = null);

/// <summary>
/// LUN-R39 migration: read the old plaintext <c>secrets.json</c>, write into the target vault,
/// verify each value, and only then delete the file. A failed write/verify never deletes the file.
/// Never overwrites a different value already present in the vault (keeps the vault's copy).
/// </summary>
public static class SecretVaultMigration
{
    /// <summary>
    /// Migrates every entry from <paramref name="legacyFilePath"/> into <paramref name="target"/>.
    /// When <paramref name="persistent"/> is false (session vault), the file is never deleted.
    /// </summary>
    public static SecretMigrationResult MigrateLegacyFile(string legacyFilePath, ISecretVault target, bool persistent)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(legacyFilePath) || !File.Exists(legacyFilePath))
            return new SecretMigrationResult(SecretMigrationStatus.NothingToMigrate, 0);

        Dictionary<string, string> entries;
        try
        {
            var text = File.ReadAllText(legacyFilePath);
            entries = JsonSerializer.Deserialize<Dictionary<string, string>>(text) ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new SecretMigrationResult(SecretMigrationStatus.FailedPreserved, 0, ex.Message);
        }

        if (entries.Count == 0)
        {
            if (persistent)
            {
                try { File.Delete(legacyFilePath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new SecretMigrationResult(SecretMigrationStatus.FailedPreserved, 0, ex.Message);
                }
            }
            return new SecretMigrationResult(
                persistent ? SecretMigrationStatus.MigratedAndDeleted : SecretMigrationStatus.SeededSessionKeptFile,
                0);
        }

        try
        {
            foreach (var (name, value) in entries)
            {
                string? existing;
                try { existing = target.Get(name); }
                catch (Exception ex)
                {
                    return new SecretMigrationResult(SecretMigrationStatus.FailedPreserved, entries.Count, ex.Message);
                }

                if (existing is not null)
                {
                    // Vault already has a value — do not overwrite (may be newer than the file).
                    continue;
                }

                target.Set(name, value);
                if (!string.Equals(target.Get(name), value, StringComparison.Ordinal))
                {
                    target.Delete(name); // an unverified copy must not win over the file next time
                    return new SecretMigrationResult(SecretMigrationStatus.FailedPreserved, entries.Count,
                        "A leitura após a gravação não conferiu; o arquivo antigo foi mantido.");
                }
            }
        }
        catch (Exception ex)
        {
            return new SecretMigrationResult(SecretMigrationStatus.FailedPreserved, entries.Count, ex.Message);
        }

        if (!persistent)
            return new SecretMigrationResult(SecretMigrationStatus.SeededSessionKeptFile, entries.Count);

        try
        {
            File.Delete(legacyFilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SecretMigrationResult(SecretMigrationStatus.FailedPreserved, entries.Count, ex.Message);
        }

        return new SecretMigrationResult(SecretMigrationStatus.MigratedAndDeleted, entries.Count);
    }
}
