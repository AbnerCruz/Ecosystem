using System.Text.Json;
using System.Text.Json.Nodes;
using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

/// <summary>Where one vault syncs to: the server, the space of this vault at it and the token the person was given.</summary>
public sealed record NoteSyncConnection(string Url, string Space, string Token)
{
    /// <summary>The token is never printed (logs, exceptions, test output).</summary>
    public override string ToString() => "NoteSyncConnection { Url = " + Url + ", Space = " + Space + ", Token = *** }";

    /// <summary>
    /// A sentence for the person when the connection cannot be used, else null. The token travels in a header, so the address must
    /// be https:// (plain http only for the device itself: localhost, 127.0.0.1, ::1).
    /// </summary>
    public static string? Problem(string? url, string? space, string? token)
    {
        if (string.IsNullOrWhiteSpace(url)) return "Escreva o endereço do servidor.";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host))
            return "O endereço do servidor precisa começar com https:// (por exemplo, https://sync.exemplo.com).";
        if (uri.Scheme == "http" && !uri.IsLoopback)
            return "O token seguiria sem proteção. Use um endereço https://; http:// só vale para o próprio aparelho (localhost).";
        if (!string.IsNullOrEmpty(uri.UserInfo)) return "Não escreva usuário e senha no endereço; o token vai no campo próprio.";
        if (string.IsNullOrWhiteSpace(space)) return "Escreva o espaço deste vault no servidor.";
        if (space.Trim().Length > 128) return "O nome do espaço é longo demais.";
        if (string.IsNullOrWhiteSpace(token)) return "Escreva o token de acesso.";
        return null;
    }

    public Uri BaseAddress => new(Url.Trim().TrimEnd('/') + "/", UriKind.Absolute);
}

/// <summary>
/// What this device keeps about each vault's sync that must never be in the vault: the server, the space and the token, and which
/// conflicts the person already saw. One small file in the app's private data (the same place that holds the Assistente's
/// keys: <c>UrbeApp.AssistantFolder</c>), keyed by the vault's identity on this device. Not in <c>notas.json</c>, not in
/// <c>.urbe/sync</c>, not in an export. Unreadable or newer-version content reads as "nothing saved".
/// </summary>
public sealed class NoteSyncDeviceStore(IAssistantStorage storage)
{
    public const string FileName = "sync-connections.v1.json";
    public const int Version = 1;

    private readonly object _gate = new();

    private JsonObject Read()
    {
        try
        {
            if (storage.Read(FileName) is { Length: > 0 } text && JsonNode.Parse(text.TrimStart('﻿')) is JsonObject o
                && o["version"]?.GetValue<int>() == Version && o["vaults"] is JsonObject vaults) return (JsonObject)vaults.DeepClone();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        return [];
    }

    /// <summary>A file this version cannot read (newer, or damaged) is copied aside before it is replaced, so no saved token is lost.</summary>
    private void KeepUnreadable()
    {
        var old = storage.Read(FileName);
        if (string.IsNullOrWhiteSpace(old)) return;
        try { if (JsonNode.Parse(old.TrimStart('\uFEFF')) is JsonObject o && o["version"]?.GetValue<int>() == Version && o["vaults"] is JsonObject) return; }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        var name = FileName + ".unreadable-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(old)))[..12].ToLowerInvariant();
        if (storage.Read(name) == old) return;
        storage.Write(name, old);
        if (storage.Read(name) != old) throw new IOException("Não foi possível guardar a cópia do arquivo de conexões; nada foi alterado.");
    }

    private void Write(JsonObject vaults)
    {
        var text = new JsonObject { ["version"] = Version, ["vaults"] = vaults }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
        KeepUnreadable();
        storage.Write(FileName, text);
        if (storage.Read(FileName) != text) throw new IOException("Não foi possível guardar a conexão de sincronização neste aparelho.");
    }

    /// <summary>The object of this vault inside <paramref name="vaults"/>, created in it when there is none (a JSON node has one parent only).</summary>
    private static JsonObject Entry(JsonObject vaults, string vaultKey)
    {
        if (vaults[vaultKey] is JsonObject existing) return existing;
        var created = new JsonObject();
        vaults[vaultKey] = created;
        return created;
    }

    public NoteSyncConnection? Load(string vaultKey)
    {
        lock (_gate)
            return Read()[vaultKey] is JsonObject v && v["url"]?.GetValue<string>() is { Length: > 0 } url
                && v["space"]?.GetValue<string>() is { Length: > 0 } space && v["token"]?.GetValue<string>() is { Length: > 0 } token
                ? new NoteSyncConnection(url, space, token) : null;
    }

    public void Save(string vaultKey, NoteSyncConnection connection)
    {
        lock (_gate)
        {
            var vaults = Read();
            var entry = Entry(vaults, vaultKey);
            entry["url"] = connection.Url.Trim();
            entry["space"] = connection.Space.Trim();
            entry["token"] = connection.Token.Trim();
            Write(vaults);
        }
    }

    /// <summary>Forgets the server and token of this vault on this device (the acknowledged conflicts stay).</summary>
    public void Forget(string vaultKey)
    {
        lock (_gate)
        {
            var vaults = Read();
            if (vaults[vaultKey] is not JsonObject entry) return;
            entry.Remove("url"); entry.Remove("space"); entry.Remove("token");
            Write(vaults);
        }
    }

    /// <summary>The operations whose conflict or refusal the person has already seen.</summary>
    public IReadOnlySet<Guid> Acknowledged(string vaultKey)
    {
        lock (_gate)
            return (Read()[vaultKey]?["acknowledged"] as JsonArray ?? [])
                .Select(n => Guid.TryParse(n?.GetValue<string>(), out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToHashSet();
    }

    public void Acknowledge(string vaultKey, IEnumerable<Guid> operations)
    {
        lock (_gate)
        {
            var vaults = Read();
            var entry = Entry(vaults, vaultKey);
            var all = (entry["acknowledged"] as JsonArray ?? []).Select(n => n?.GetValue<string>() ?? "").Where(s => s.Length > 0)
                .Concat(operations.Select(o => o.ToString("D"))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var array = new JsonArray();
            foreach (var id in all) array.Add(id);
            entry["acknowledged"] = array;
            Write(vaults);
        }
    }
}
