using Lunet.Ai;
using Lunet.Core;

namespace Lunet.Client.Shell;

/// <summary>
/// LUN-R39: Git account identity stays in <see cref="GitAccountStore"/>; the token lives in
/// <see cref="ISecretVault"/> when one is provided. Without a vault (Android today), behaviour is unchanged.
/// </summary>
public static class GitAccountVaultStore
{
    public const string TokenSecretName = "lunet.git.token";

    /// <summary>
    /// Loads the account. When a vault is set, prefers the vault token and migrates a plaintext
    /// token out of the file only when <paramref name="persistentVault"/> is true and verify succeeds.
    /// </summary>
    public static GitAccount Load(string path, ISecretVault? vault, bool persistentVault)
    {
        var store = new GitAccountStore(path);
        var account = store.Load();
        if (vault is null) return account;

        try
        {
            if (!string.IsNullOrEmpty(account.Token))
            {
                vault.Set(TokenSecretName, account.Token);
                if (persistentVault && string.Equals(vault.Get(TokenSecretName), account.Token, StringComparison.Ordinal))
                {
                    var stripped = CopyWithoutToken(account);
                    store.Save(stripped);
                    account = stripped;
                    account.Token = vault.Get(TokenSecretName) ?? "";
                    return account;
                }
                // Session vault or verify failed: keep the file so the secret is not lost.
            }

            if (vault.Get(TokenSecretName) is { Length: > 0 } fromVault)
                account.Token = fromVault;
        }
        catch (Exception)
        {
            // Broken vault → fall back to whatever the file still holds; never crash the shell.
        }

        return account;
    }

    /// <summary>
    /// Saves identity fields to the account file and the token to the vault when present.
    /// A persistent vault clears the token from the file after a verified write.
    /// A session vault never writes the token as plaintext and never strips a legacy file token.
    /// </summary>
    public static void Save(string path, GitAccount account, ISecretVault? vault, bool persistentVault)
    {
        ArgumentNullException.ThrowIfNull(account);
        var store = new GitAccountStore(path);
        if (vault is null)
        {
            store.Save(account);
            return;
        }

        var token = account.Token ?? "";
        if (token.Length > 0)
        {
            vault.Set(TokenSecretName, token);
            if (persistentVault && !string.Equals(vault.Get(TokenSecretName), token, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Não foi possível confirmar o token no cofre; o arquivo antigo não foi alterado.");
        }
        else
        {
            vault.Delete(TokenSecretName);
        }

        if (persistentVault)
        {
            store.Save(CopyWithoutToken(account));
            return;
        }

        // Session: update non-secret fields only; leave any legacy plaintext token on disk untouched.
        var existing = store.Load();
        store.Save(new GitAccount
        {
            Name = account.Name,
            Email = account.Email,
            Username = account.Username,
            Token = existing.Token,
        });
    }

    private static GitAccount CopyWithoutToken(GitAccount account) => new()
    {
        Name = account.Name,
        Email = account.Email,
        Username = account.Username,
        Token = "",
    };
}
