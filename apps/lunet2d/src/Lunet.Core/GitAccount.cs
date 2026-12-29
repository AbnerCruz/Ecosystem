using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lunet.Core;

/// <summary>Identidade e credencial usadas nos commits e no acesso ao servidor Git (por exemplo GitHub).</summary>
public sealed class GitAccount
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";

    /// <summary>Usuário do servidor (no GitHub pode ficar vazio ao usar token).</summary>
    public string Username { get; set; } = "";

    /// <summary>
    /// Token de acesso pessoal. Em memória sempre; no disco só quando o store não tem
    /// <see cref="ISecretVault"/> (Android hoje). No desktop o token vive no cofre (LUN-R39).
    /// </summary>
    public string Token { get; set; } = "";

    public bool CanCommit => Name.Trim().Length > 0 && Email.Contains('@');
}

/// <summary>
/// Identity file for <see cref="GitAccount"/>. When an <see cref="ISecretVault"/> is supplied, the token is
/// stored there and omitted from the JSON (desktop LUN-R39). Without a vault, the token stays in the file
/// (Android private storage — unchanged).
/// </summary>
public sealed class GitAccountStore
{
    public const string TokenSecretName = "lunet.git.token";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly string _path;
    private readonly ISecretVault? _vault;
    private readonly bool _persistSecrets;

    /// <param name="path">JSON path for non-secret identity fields (and the token when <paramref name="vault"/> is null).</param>
    /// <param name="vault">Optional secret vault for the token (desktop). Null = serialize token in the file (Android).</param>
    /// <param name="persistSecrets">
    /// True when the vault persists across restarts (OS vault). False for session-only memory: never write a new
    /// plaintext token; clearing/changing the token also clears any legacy file token.
    /// </param>
    public GitAccountStore(string path, ISecretVault? vault = null, bool persistSecrets = true)
    {
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _vault = vault;
        _persistSecrets = persistSecrets;
    }

    /// <summary>
    /// True after <see cref="Load"/> when the vault failed to read (not the same as an absent token).
    /// <see cref="Save"/> refuses to overwrite credentials while this is set.
    /// </summary>
    public bool VaultReadFailed { get; private set; }

    public GitAccount Load()
    {
        VaultReadFailed = false;
        var account = LoadIdentityFile();
        if (_vault is null) return account;

        string? fromVault;
        try
        {
            fromVault = _vault.Get(TokenSecretName);
        }
        catch (Exception ex)
        {
            VaultReadFailed = true;
            throw new InvalidOperationException(
                "Não foi possível ler o token Git no cofre. Nada foi alterado.", ex);
        }

        var fileToken = account.Token;
        if (!string.IsNullOrEmpty(fileToken))
        {
            // Migrate legacy plaintext token: never overwrite a different value already in the vault.
            if (fromVault is null)
            {
                try
                {
                    _vault.Set(TokenSecretName, fileToken);
                    if (!string.Equals(_vault.Get(TokenSecretName), fileToken, StringComparison.Ordinal))
                    {
                        // Verify failed — keep the file so the secret is not lost.
                        account.Token = fileToken;
                        return account;
                    }
                    fromVault = fileToken;
                }
                catch (Exception)
                {
                    account.Token = fileToken;
                    return account;
                }
            }

            if (_persistSecrets)
            {
                // Strip token from disk only after the vault holds a value (file or pre-existing).
                SaveIdentityFile(CopyWithoutToken(account));
            }
        }

        account.Token = fromVault ?? "";
        return account;
    }

    public void Save(GitAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (VaultReadFailed)
            throw new InvalidOperationException(
                "O cofre falhou na leitura anterior; a conta não foi gravada para não apagar o token.");

        if (_vault is null)
        {
            SaveIdentityFile(account);
            return;
        }

        var token = account.Token ?? "";
        try
        {
            if (token.Length > 0)
            {
                _vault.Set(TokenSecretName, token);
                if (_persistSecrets && !string.Equals(_vault.Get(TokenSecretName), token, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "Não foi possível confirmar o token no cofre; o arquivo não foi alterado.");
            }
            else
            {
                _vault.Delete(TokenSecretName);
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Não foi possível gravar o token Git no cofre; o arquivo não foi alterado.", ex);
        }

        // Desktop (vault): never serialize the token. Session mode also clears any legacy file token
        // so a later Load does not resurrect a value the person changed or deleted (B3).
        SaveIdentityFile(CopyWithoutToken(account));
    }

    private GitAccount LoadIdentityFile()
    {
        try
        {
            return File.Exists(_path)
                ? JsonSerializer.Deserialize<GitAccount>(File.ReadAllText(_path), Options) ?? new GitAccount()
                : new GitAccount();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new GitAccount();
        }
    }

    private void SaveIdentityFile(GitAccount account)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(account, Options));
    }

    private static GitAccount CopyWithoutToken(GitAccount account) => new()
    {
        Name = account.Name,
        Email = account.Email,
        Username = account.Username,
        Token = "",
    };
}
