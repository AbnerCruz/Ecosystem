using System.Text.Json;
using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

/// <summary>
/// The opt-in of note sync, kept in the vault's own sync folder (<c>.urbe/sync/settings.json</c>, next to the journal)
/// so it travels with nothing else and a vault that never turned sync on has no file at all: reading an absent, unreadable
/// or newer-version file means "off", never an error. The authority for "is sync on for this vault" is this file alone.
/// </summary>
public static class NoteSyncSettings
{
    public const string FileName = "settings.json";
    public const int Version = 1;

    /// <summary>True only when the file exists, is of this version and says <c>"enabled": true</c>.</summary>
    public static bool IsEnabled(IAssistantStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        try
        {
            if (storage.Read(FileName) is not { Length: > 0 } text) return false;
            using var json = JsonDocument.Parse(text.TrimStart('﻿'));
            var root = json.RootElement;
            return root.ValueKind == JsonValueKind.Object
                   && root.TryGetProperty("version", out var v) && v.TryGetInt32(out var version) && version == Version
                   && root.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Turns sync on or off for this vault. The write is read back; a failure is an <see cref="IOException"/>.</summary>
    public static void Set(IAssistantStorage storage, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(storage);
        var text = "{\n \"version\": " + Version + ",\n \"enabled\": " + (enabled ? "true" : "false") + "\n}\n";
        storage.Write(FileName, text);
        if (storage.Read(FileName) != text || IsEnabled(storage) != enabled)
            throw new IOException("Não foi possível gravar a opção de sincronização.");
    }
}
