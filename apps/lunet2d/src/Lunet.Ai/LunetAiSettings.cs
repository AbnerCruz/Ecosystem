using System.Text.Json;
using Lunet.Core;

namespace Lunet.Ai;

/// <summary>A provider the person can pick by name instead of typing an endpoint.</summary>
public sealed record LunetAiProvider(string Id, string Name, string Endpoint, string KeyHint, string KeyUrl,
    IReadOnlyList<string> SuggestedModels);

/// <summary>Known OpenAI-compatible chat-completions providers (LUNET-481). Endpoints are public documentation, not secrets.</summary>
public static class LunetAiProviders
{
    public static IReadOnlyList<LunetAiProvider> All { get; } =
    [
        new("openrouter", "OpenRouter", "https://openrouter.ai/api/v1/chat/completions", "sk-or-…",
            "https://openrouter.ai/keys",
            ["anthropic/claude-sonnet-5", "openai/gpt-5.1", "google/gemini-3-pro", "deepseek/deepseek-chat", "qwen/qwen3-coder"]),
        new("anthropic", "Anthropic", "https://api.anthropic.com/v1/chat/completions", "sk-ant-…",
            "https://console.anthropic.com/settings/keys",
            ["claude-sonnet-5", "claude-opus-5-5", "claude-haiku-4-5-20251001"]),
        new("openai", "OpenAI", "https://api.openai.com/v1/chat/completions", "sk-…",
            "https://platform.openai.com/api-keys", ["gpt-5.1", "gpt-5-mini"]),
        new("gemini", "Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions", "AIza…",
            "https://aistudio.google.com/apikey", ["gemini-3-pro", "gemini-2.5-flash"]),
        new("deepseek", "DeepSeek", "https://api.deepseek.com/v1/chat/completions", "sk-…",
            "https://platform.deepseek.com/api_keys", ["deepseek-chat", "deepseek-reasoner"]),
        new("groq", "Groq", "https://api.groq.com/openai/v1/chat/completions", "gsk_…",
            "https://console.groq.com/keys", ["llama-3.3-70b-versatile", "qwen/qwen3-32b"]),
        new("custom", "Outro (compatível com OpenAI)", "", "chave", "", []),
    ];

    public static LunetAiProvider Find(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal)) ?? All[^1];
}

/// <summary>Non-secret AI preferences. The API key never lives here.</summary>
public sealed record LunetAiSettings(string ProviderId, string Endpoint, string Model, int MaxSteps, bool AllowWrites,
    bool WebResearch = true, LunetAiMode DefaultMode = LunetAiMode.Teach)
{
    public static LunetAiSettings Default { get; } =
        new("openrouter", LunetAiProviders.All[0].Endpoint, "", LunetAiRunOptions.DefaultMaxSteps, true);
}

public sealed record LunetAiLoadedSettings(LunetAiSettings Settings, string? ApiKey)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(Settings.Model)
                                && !string.IsNullOrWhiteSpace(Settings.Endpoint);
}

/// <summary>Persists AI preferences atomically in app-private storage and the key in the <see cref="ISecretVault"/>.</summary>
public sealed class LunetAiSettingsStore(string path, ISecretVault vault)
{
    public const string SecretName = "lunet.ai.apiKey";

    /// <summary>True when keys live only in memory for this session (no OS vault).</summary>
    public bool SecretsAreSessionOnly => vault is SessionSecretVault;

    /// <summary>Each provider keeps its own key (like the notes product), so switching provider never loses a key.</summary>
    public static string SecretFor(string providerId) => SecretName + "." + providerId;

    public LunetAiLoadedSettings Load()
    {
        var settings = LunetAiSettings.Default;
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length <= 64_000)
                settings = JsonSerializer.Deserialize<LunetAiSettings>(File.ReadAllText(path)) ?? settings;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        settings = settings with
        {
            MaxSteps = IsValidSteps(settings.MaxSteps) ? settings.MaxSteps : LunetAiRunOptions.DefaultMaxSteps,
            ProviderId = string.IsNullOrWhiteSpace(settings.ProviderId) ? "custom" : settings.ProviderId,
            Endpoint = settings.Endpoint ?? "",
            Model = settings.Model ?? "",
            DefaultMode = LunetAiMode.Teach,
        };
        var key = KeyFor(settings.ProviderId);
        // The old shared key belongs to the provider configured in the legacy file.
        if (key is null)
        {
            try
            {
                // Only a confirmed absence allows the move; a failed read throws and leaves both entries alone.
                if (vault.Get(SecretFor(settings.ProviderId)) is null && vault.Get(SecretName) is { } legacy)
                {
                    if (!SecretsAreSessionOnly)
                    {
                        vault.Set(SecretFor(settings.ProviderId), legacy);
                        vault.Delete(SecretName);
                    }
                    key = legacy;
                }
            }
            catch (Exception) { }
        }
        return new LunetAiLoadedSettings(settings, key);
    }

    /// <summary>The key saved for <paramref name="providerId"/>; keys saved before LUNET-498 (one shared key) still work.</summary>
    public string? KeyFor(string providerId)
    {
        try { return vault.Get(SecretFor(providerId)); }
        catch (Exception) { return null; } // a broken keystore entry means "not configured", never a crash
    }

    public bool HasKey(string providerId)
    {
        try
        {
            if (vault.Get(SecretFor(providerId)) is not null) return true;
            return SecretsAreSessionOnly && vault.Get(SecretName) is not null
                && string.Equals(Load().Settings.ProviderId, providerId, StringComparison.Ordinal);
        }
        catch (Exception) { return false; }
    }

    public void Save(LunetAiSettings settings, string? apiKey)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            // Fail closed: do not replace a key the vault cannot currently read.
            try { _ = vault.Get(SecretFor(settings.ProviderId)); }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Não foi possível ler a chave no cofre. Nada foi alterado.", ex);
            }
        }
        if (SecretsAreSessionOnly && !string.IsNullOrWhiteSpace(apiKey) && vault.Get(SecretName) is not null
            && string.Equals(Load().Settings.ProviderId, settings.ProviderId, StringComparison.Ordinal))
            vault.Delete(SecretName); // the replaced shared key must not come back
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
        File.Move(temporary, path, overwrite: true);
        if (!string.IsNullOrWhiteSpace(apiKey)) vault.Set(SecretFor(settings.ProviderId), apiKey.Trim());
    }

    public void ClearKey(string providerId)
    {
        vault.Delete(SecretFor(providerId));
        vault.Delete(SecretName);
    }

    /// <summary>Forgets every saved key (all providers and the pre-LUNET-498 shared key).</summary>
    public void ClearKey()
    {
        foreach (var provider in LunetAiProviders.All) vault.Delete(SecretFor(provider.Id));
        vault.Delete(SecretName);
    }

    private static bool IsValidSteps(int steps)
    {
        try { LunetAiRunOptions.ValidateMaxSteps(steps); return true; }
        catch (ArgumentOutOfRangeException) { return false; }
    }
}
