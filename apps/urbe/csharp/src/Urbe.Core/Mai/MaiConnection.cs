using System.Text.Json;
using System.Text.Json.Nodes;
using Urbe.Core.Assistant;

namespace Urbe.Core.Mai;

/// <summary>
/// Where this vault asks for durable work: the address of the executor, the access token, the link (the designated folder of this
/// vault's space) and the agent that does the work. Off by default. The token is never printed.
/// </summary>
public sealed record MaiConnection(string Url, string Token, string LinkId, string AgentId, string Folder = "Mai/", bool Enabled = false)
{
    public override string ToString() => "MaiConnection { Url = " + Url + ", LinkId = " + LinkId + ", AgentId = " + AgentId + ", Folder = " + Folder + ", Enabled = " + Enabled + ", Token = *** }";

    /// <summary>A sentence for the person when the connection cannot be used, else null. Same rule as the sync server: https, plain http only on the device itself.</summary>
    public static string? Problem(string? url, string? token, string? linkId, string? agentId, string? folder)
    {
        if (string.IsNullOrWhiteSpace(url)) return "Escreva o endereço da Mai.";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host))
            return "O endereço da Mai precisa começar com https:// (por exemplo, https://mai.exemplo.com).";
        if (uri.Scheme == "http" && !uri.IsLoopback) return "O token seguiria sem proteção. Use https://; http:// só vale para o próprio aparelho (localhost).";
        if (!string.IsNullOrEmpty(uri.UserInfo)) return "Não escreva usuário e senha no endereço; o token vai no campo próprio.";
        if (string.IsNullOrWhiteSpace(token)) return "Escreva o token de acesso da Mai.";
        if (string.IsNullOrWhiteSpace(linkId)) return "Escreva o vínculo (a pasta designada deste vault na Mai).";
        if (string.IsNullOrWhiteSpace(agentId)) return "Escreva o agente que fará o trabalho.";
        var f = (folder ?? "").Trim();
        if (f.Length == 0 || !f.EndsWith('/') || f.StartsWith('/') || f.Contains("..") || f.Contains('\\')) return "A pasta designada precisa ser relativa e terminar em / (por exemplo, Mai/).";
        return null;
    }

    public Uri BaseAddress => new(Url.Trim().TrimEnd('/') + "/", UriKind.Absolute);
}

/// <summary>
/// The Mai connection of each vault, in the same private device storage that keeps the sync connection (never in the vault, never in
/// an export): one small file next to <c>sync-connections.v1.json</c>. Unreadable or newer content reads as "nothing saved" = off.
/// </summary>
public sealed class MaiDeviceStore(IAssistantStorage storage)
{
    public const string FileName = "mai-connections.v1.json";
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
        if (storage.Read(FileName) != text) throw new IOException("Não foi possível guardar a conexão com a Mai neste aparelho.");
    }

    public MaiConnection? Load(string vaultKey)
    {
        lock (_gate)
        {
            if (Read()[vaultKey] is not JsonObject v) return null;
            string S(string n) => v[n]?.GetValue<string>() ?? "";
            return S("url").Length > 0 && S("token").Length > 0 ? new MaiConnection(S("url"), S("token"), S("link"), S("agent"), S("folder") is { Length: > 0 } f ? f : "Mai/", v["enabled"]?.GetValue<bool>() == true) : null;
        }
    }

    public void Save(string vaultKey, MaiConnection c)
    {
        lock (_gate)
        {
            var vaults = Read();
            vaults[vaultKey] = new JsonObject { ["url"] = c.Url.Trim(), ["token"] = c.Token.Trim(), ["link"] = c.LinkId.Trim(), ["agent"] = c.AgentId.Trim(), ["folder"] = c.Folder.Trim(), ["enabled"] = c.Enabled };
            Write(vaults);
        }
    }

    public void Forget(string vaultKey)
    {
        lock (_gate)
        {
            var vaults = Read();
            if (vaults.Remove(vaultKey)) Write(vaults);
        }
    }
}
