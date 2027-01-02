using Lunet.Ai;
using Lunet.Core;

namespace Lunet.Desktop;

/// <summary>Which backend <see cref="DesktopSecretVault.Open(string, string)"/> selected for this process.</summary>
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
/// never a silent plaintext file.
/// </summary>
public static class DesktopSecretVault
{
    public static string UnavailableTitle => "Cofre do sistema indisponível";

    public static string UnavailableDetail =>
        "Chaves de IA e o token Git ficam só nesta sessão, na memória. "
        + "Ative o cofre do sistema (DPAPI, Keychain ou Secret Service) e reabra o Lunet para guardá-los.";

    public static string LockedTitle => "Cofre do sistema bloqueado";

    public static string LockedDetail =>
        "O chaveiro está bloqueado. Desbloqueie-o e reabra o Lunet para guardar as chaves de IA e o token Git. "
        + "Enquanto isso, eles ficam só nesta sessão, na memória.";

    public static string SessionCompactTitle => "Segredos só nesta sessão";

    /// <summary>Opens the OS vault of this platform, or the session vault when it is unavailable.</summary>
    public static DesktopSecretVaultResult Open(string protectedDirectory, string legacySecretsFile) =>
        Open(legacySecretsFile, () => TryCreateOsVault(protectedDirectory));

    /// <summary>Same selection with an injected OS vault factory (tests); a null factory result means unavailable.</summary>
    public static DesktopSecretVaultResult Open(string legacySecretsFile, Func<ISecretVault?> osVault)
    {
        ISecretVault? os;
        try { os = osVault(); }
        catch (Exception) { os = null; }

        if (os is not null && Probe(os))
        {
            SecretMigrationResult migration;
            try { migration = SecretVaultMigration.MigrateLegacyFile(legacySecretsFile, os, persistent: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Never lose the legacy file or block startup on a migration I/O failure.
                return new DesktopSecretVaultResult(os, DesktopSecretBackend.OperatingSystem,
                    new SecretMigrationResult(SecretMigrationStatus.FailedPreserved, 0, ex.Message),
                    "Não foi possível migrar os segredos antigos para o cofre. O arquivo antigo foi mantido.");
            }
            string? warning = migration.Status == SecretMigrationStatus.FailedPreserved
                ? "Não foi possível migrar os segredos antigos para o cofre. O arquivo antigo foi mantido."
                : null;
            return new DesktopSecretVaultResult(os, DesktopSecretBackend.OperatingSystem, migration, warning);
        }

        var session = new SessionSecretVault(legacySecretsFile);
        var detail = OperatingSystem.IsLinux() && LinuxLibsecretSecretVault.LastFailureWasLocked
            ? LockedDetail
            : UnavailableDetail;
        return new DesktopSecretVaultResult(session, DesktopSecretBackend.Session, session.Migration, detail);
    }

    /// <summary>The OS vault of the current platform, or null when unavailable.</summary>
    public static ISecretVault? TryCreateOsVault(string protectedDirectory)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return new WindowsDpapiSecretVault(protectedDirectory);
            if (OperatingSystem.IsMacOS()) return new MacOsKeychainSecretVault();
            if (OperatingSystem.IsLinux()) return LinuxLibsecretSecretVault.TryCreate();
        }
        catch (Exception)
        {
            return null;
        }
        return null;
    }

    private static bool Probe(ISecretVault vault)
    {
        var probeName = "lunet.secrets.probe." + Guid.NewGuid().ToString("N");
        try
        {
            vault.Set(probeName, "1");
            var ok = string.Equals(vault.Get(probeName), "1", StringComparison.Ordinal);
            vault.Delete(probeName);
            return ok;
        }
        catch (Exception)
        {
            try { vault.Delete(probeName); } catch (Exception) { }
            return false;
        }
    }
}
