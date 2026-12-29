namespace Lunet.Core;

/// <summary>
/// Platform secret storage (Android Keystore, desktop OS vault, or in-memory session).
/// <see cref="Get"/> returns null when the secret is absent; it must throw when the store fails to read
/// (distinct from absence — callers fail closed and must not treat errors as empty).
/// Implementations must never write plaintext secrets to disk.
/// </summary>
public interface ISecretVault
{
    string? Get(string name);
    void Set(string name, string value);
    void Delete(string name);
}
