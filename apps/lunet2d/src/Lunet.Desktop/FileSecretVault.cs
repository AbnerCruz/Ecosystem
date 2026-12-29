using System.Text.Json;
using Lunet.Core;

namespace Lunet.Desktop;

/// <summary>
/// Legacy plaintext JSON secret file (pre-LUN-R39). Kept only so <see cref="DesktopSecretVault"/> can migrate
/// existing keys into the OS vault. New desktop installs must not use this as the live store.
/// </summary>
public sealed class FileSecretVault(string path) : ISecretVault
{
    private Dictionary<string, string> Read()
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    private void Write(Dictionary<string, string> values)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(values));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, path, overwrite: true);
    }

    public string? Get(string name) => Read().GetValueOrDefault(name);
    public void Set(string name, string value) { var v = Read(); v[name] = value; Write(v); }
    public void Delete(string name) { var v = Read(); if (v.Remove(name)) Write(v); }
}
