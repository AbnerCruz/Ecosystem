using Lunet.Ai;
using Lunet.Core;

namespace Lunet.Desktop;

/// <summary>Which backend <see cref="DesktopSecretVault.Open"/> selected for this process.</summary>
public enum DesktopSecretBackend
{
    /// <summary>OS vault (DPAPI / Keychain / libsecret) — secrets persist across restarts.</summary>
    OperatingSystem,

    /// <summary>In-memory only — OS vault missing; never writes plaintext; banner must warn.</summary>
    Session,
}

/// <summary>Result of opening the desktop secret vault (LUN-R39).</summary>
public sealed record DesktopSecretVaultResult(
    ISecretVault Vault,
    DesktopSecretBackend Backend,
    SecretMigrationResult Migration,
    string? UserWarning);

/// <summary>
/// Chooses the OS secret store for the desktop head: Windows DPAPI (CurrentUser), macOS Keychain,
/// Linux libsecret/Secret Service. If none is available, returns a session vault and a warning —
/// never a silent plaintext <see cref="FileSecretVault"/>.
/// </summary>
public static class DesktopSecretVault
{
    public const string KindSecrets = "secrets";

    public static string UnavailableTitle => "Cofre do sistema indisponível";

    public static string UnavailableDetail =>
        "O Lunet não encontrou o cofre do sistema (DPAPI no Windows, Keychain no macOS, Secret Service no Linux). "
        + "Chaves de IA e o token Git ficam só nesta sessão, na memória. "
        + "Nada novo é gravado em texto puro; arquivos antigos de segredos foram mantidos. "
        + "Instale/ative o cofre do sistema e reabra o Lunet para guardar com segurança.";

    /// <summary>
    /// Opens the best available vault, migrates <paramref name="legacySecretsFile"/> when present,
    /// and reports a user-facing warning when persistence is session-only.
    /// </summary>
    /// <param name="forceSession">
    /// When true, skips the OS vault and uses a session vault (deterministic tests; Pity B7).
    /// </param>
    /// <param name="injectedVault">
    /// Optional vault used instead of probing the OS (tests inject a fake). Backend is OS when
    /// <paramref name="forceSession"/> is false, otherwise Session.
    /// </param>
    public static DesktopSecretVaultResult Open(
        string protectedDirectory,
        string legacySecretsFile,
        bool forceSession = false,
        ISecretVault? injectedVault = null)
    {
        if (injectedVault is not null)
        {
            var backend = forceSession ? DesktopSecretBackend.Session : DesktopSecretBackend.OperatingSystem;
            var migration = SecretVaultMigration.MigrateLegacyFile(
                legacySecretsFile, injectedVault, persistent: backend == DesktopSecretBackend.OperatingSystem);
            return new DesktopSecretVaultResult(
                injectedVault,
                backend,
                migration,
                backend == DesktopSecretBackend.Session ? UnavailableDetail : null);
        }

        if (!forceSession)
        {
            var os = TryCreateOsVault(protectedDirectory);
            if (os is not null && Probe(os))
            {
                var migration = SecretVaultMigration.MigrateLegacyFile(legacySecretsFile, os, persistent: true);
                string? warning = migration.Status == SecretMigrationStatus.FailedPreserved
                    ? "Não foi possível migrar os segredos antigos para o cofre (" + (migration.Error ?? "erro")
                      + "). O arquivo antigo foi mantido."
                    : null;
                return new DesktopSecretVaultResult(os, DesktopSecretBackend.OperatingSystem, migration, warning);
            }
        }

        var session = new SessionSecretVault(legacySecretsFile);
        var seeded = SecretVaultMigration.MigrateLegacyFile(legacySecretsFile, session, persistent: false);
        return new DesktopSecretVaultResult(session, DesktopSecretBackend.Session, seeded, UnavailableDetail);
    }

    private static ISecretVault? TryCreateOsVault(string protectedDirectory)
    {
        try
        {
            if (OperatingSystem.IsWindows())
#pragma warning disable CA1416 // guarded by OperatingSystem.IsWindows
                return new WindowsDpapiSecretVault(protectedDirectory);
#pragma warning restore CA1416
            if (OperatingSystem.IsMacOS())
#pragma warning disable CA1416
                return new MacOsKeychainSecretVault();
#pragma warning restore CA1416
            if (OperatingSystem.IsLinux())
#pragma warning disable CA1416
                return LinuxLibsecretSecretVault.TryCreate();
#pragma warning restore CA1416
        }
        catch (Exception)
        {
            return null;
        }

        return null;
    }

    private static bool Probe(ISecretVault vault)
    {
        const string probeName = "lunet.secrets.probe";
        try
        {
            vault.Set(probeName, "1");
            var ok = string.Equals(vault.Get(probeName), "1", StringComparison.Ordinal);
            vault.Delete(probeName);
            return ok;
        }
        catch (Exception)
        {
            try { vault.Delete(probeName); } catch (Exception) { /* ignore */ }
            return false;
        }
    }
}
