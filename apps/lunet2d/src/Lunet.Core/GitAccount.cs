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
    /// Token de acesso pessoal. Com um <see cref="ISecretVault"/> (desktop) fica só no cofre e nunca é gravado no
    /// arquivo da conta; sem cofre (Android) continua no armazenamento privado do app.
    /// </summary>
    public string Token { get; set; } = "";

    /// <summary>True when the vault could not be read: <see cref="Token"/> is unknown, and saving is refused.</summary>
    [JsonIgnore]
    public bool TokenUnavailable { get; set; }

    /// <summary>
    /// True when the person chose to replace an unreadable vault token with a new value.
    /// <see cref="GitAccountStore.Save"/> then writes the new token instead of refusing.
    /// </summary>
    [JsonIgnore]
    public bool ReplaceUnavailableToken { get; set; }

    public bool CanCommit => Name.Trim().Length > 0 && Email.Contains('@');
}

/// <summary>
/// Guarda a <see cref="GitAccount"/>. Com <see cref="ISecretVault"/>, a identidade vai para o arquivo e o token para o
/// cofre (LUN-R39). Sem cofre, tudo continua no arquivo privado (Android).
/// </summary>
public sealed class GitAccountStore
{
    public const string TokenSecretName = "lunet.git.token";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string _path;
    private readonly ISecretVault? _vault;
    private readonly bool _persistSecrets;

    /// <param name="path">Arquivo da conta.</param>
    /// <param name="vault">Cofre do token (desktop). Null mantém o token no arquivo (Android).</param>
    /// <param name="persistSecrets">
    /// False para o cofre só de sessão: um token legado continua no arquivo até a pessoa trocá-lo ou apagá-lo,
    /// e nenhum token novo é gravado em texto puro.
    /// </param>
    public GitAccountStore(string path, ISecretVault? vault = null, bool persistSecrets = true)
    {
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _vault = vault;
        _persistSecrets = persistSecrets;
    }

    /// <summary>True after a <see cref="Load"/> whose vault read failed; <see cref="Save"/> refuses until a read succeeds.</summary>
    public bool VaultReadFailed { get; private set; }

    /// <summary>True when a legacy token stayed in the file because moving it into the vault or rewriting the file failed.</summary>
    public bool MigrationPending { get; private set; }

    public GitAccount Load()
    {
        var account = LoadFile();
        if (_vault is null) return account;

        var stored = ReadVault();
        var legacy = account.Token ?? "";
        MigrationPending = false;
        if (legacy.Length > 0)
        {
            if (stored is null)
            {
                try
                {
                    _vault.Set(TokenSecretName, legacy);
                    if (!string.Equals(_vault.Get(TokenSecretName), legacy, StringComparison.Ordinal))
                        throw new InvalidOperationException("A leitura após a gravação não conferiu.");
                    stored = legacy;
                }
                catch (Exception)
                {
                    // Keep the file so the secret is not lost. Drop an unverified vault copy when possible;
                    // a failed cleanup leaves MigrationPending so the UI can warn without blocking open.
                    var cleaned = false;
                    try { _vault.Delete(TokenSecretName); cleaned = true; }
                    catch (Exception) { cleaned = false; }
                    MigrationPending = true;
                    if (!cleaned)
                        account.Token = legacy; // file kept; vault may still hold an unverified copy
                    else
                        account.Token = legacy;
                    return account;
                }
            }

            // A value already in the vault wins over the legacy file.
            if (_persistSecrets)
            {
                try { WriteIdentity(account); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The atomic write left the old file in place; the vault copy is verified.
                    MigrationPending = true;
                }
            }
        }

        account.Token = stored ?? "";
        return account;
    }

    /// <summary>Like <see cref="Load"/>, but a failed vault read yields the identity with <see cref="GitAccount.TokenUnavailable"/>.</summary>
    public GitAccount LoadForDisplay()
    {
        try { return Load(); }
        catch (InvalidOperationException) when (VaultReadFailed)
        {
            var account = LoadFile();
            account.Token = "";
            account.TokenUnavailable = true;
            return account;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Migration / file I/O must never block opening the app.
            MigrationPending = true;
            var account = LoadFile();
            return account;
        }
    }

    public void Save(GitAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (_vault is null)
        {
            WriteFile(JsonSerializer.Serialize(account, Options));
            return;
        }

        var replacing = account.ReplaceUnavailableToken;
        if ((account.TokenUnavailable || VaultReadFailed) && !replacing)
            throw new InvalidOperationException("O cofre não pôde ser lido; a conta não foi gravada para não apagar o token.");

        var token = (account.Token ?? "").Trim();
        if (replacing && token.Length == 0)
            throw new InvalidOperationException("Informe um token novo. Nada foi alterado no cofre.");

        string? stored;
        if (replacing)
        {
            try { stored = ReadVault(); }
            catch (InvalidOperationException)
            {
                // The person is replacing an unreadable secret; writing a new value is allowed.
                stored = null;
                VaultReadFailed = false;
            }
        }
        else
        {
            // Fail closed: only replace a token the vault can currently read.
            stored = ReadVault();
        }

        var legacy = LoadFile().Token ?? "";
        try
        {
            if (token.Length > 0)
            {
                if (!string.Equals(stored, token, StringComparison.Ordinal))
                {
                    _vault.Set(TokenSecretName, token);
                    if (!string.Equals(_vault.Get(TokenSecretName), token, StringComparison.Ordinal))
                        throw new InvalidOperationException("A leitura após a gravação não conferiu.");
                }
            }
            else if (stored is not null || legacy.Length > 0)
            {
                _vault.Delete(TokenSecretName);
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Não foi possível gravar o token Git no cofre; o arquivo não foi alterado.", ex);
        }

        if (!_persistSecrets && legacy.Length > 0 && string.Equals(legacy, token, StringComparison.Ordinal))
        {
            // Session mode, token unchanged: only the identity changes; the legacy token stays for a later migration.
            try
            {
                WriteFile(JsonSerializer.Serialize(new GitAccount
                {
                    Name = account.Name, Email = account.Email, Username = account.Username, Token = legacy,
                }, Options));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException("Não foi possível atualizar o arquivo da conta. O token legado foi mantido.", ex);
            }
            return;
        }

        // Desktop never serializes the token; a replaced or deleted legacy token leaves the file.
        try
        {
            WriteIdentity(account);
            MigrationPending = false;
            VaultReadFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Vault already holds the new value when one was written; the old file is untouched (AtomicFile).
            MigrationPending = true;
            throw new InvalidOperationException(
                legacy.Length > 0 && (token.Length == 0 || !string.Equals(legacy, token, StringComparison.Ordinal))
                    ? "Não foi possível limpar o token antigo do arquivo. O cofre foi atualizado; o arquivo legado ficou intacto."
                    : "Não foi possível atualizar o arquivo da conta. Nada foi perdido.",
                ex);
        }
    }

    private string? ReadVault()
    {
        try
        {
            var value = _vault!.Get(TokenSecretName);
            VaultReadFailed = false;
            return value;
        }
        catch (Exception ex)
        {
            VaultReadFailed = true;
            throw new InvalidOperationException("Não foi possível ler o token Git no cofre. Nada foi alterado.", ex);
        }
    }

    private GitAccount LoadFile()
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

    private void WriteIdentity(GitAccount account) =>
        WriteFile(JsonSerializer.Serialize(new Identity(account.Name, account.Email, account.Username), Options));

    private void WriteFile(string json)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        AtomicFile.WriteAllText(_path, json);
    }

    private sealed record Identity(string Name, string Email, string Username);
}
