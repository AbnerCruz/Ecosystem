using System.Security.Cryptography;
using System.Text;

namespace Lunet.Core;

/// <summary>
/// Simple content fingerprint of the project (everything <see cref="LunetProject.ListFiles"/> sees —
/// which already excludes <c>.lunet/</c>, <c>bin/</c>, <c>obj/</c>, <c>.git/</c>). Persisted under
/// <c>.lunet/apk-content-stamp</c> when an APK is successfully built so the shell can tell that
/// later edits made the previous APK stale.
/// </summary>
public static class ApkContentStamp
{
    public const string RelativePath = ".lunet/apk-content-stamp";
    public const string ObsoleteMessage = "APK desatualizado — gere de novo";

    /// <summary>SHA-256 (uppercase hex) of the sorted relative paths and file bytes.</summary>
    public static string Compute(LunetProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, Encoding.UTF8.GetBytes("lunet-apk-content-v1"));
        foreach (var path in project.ListFiles().OrderBy(p => p, StringComparer.Ordinal))
        {
            Append(hash, Encoding.UTF8.GetBytes(path));
            Append(hash, project.ReadBytes(path));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Remembers the stamp of the project that was just packed into an APK.</summary>
    public static void RememberBuilt(LunetProject project, string? stamp = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        project.WriteText(RelativePath, stamp ?? Compute(project));
    }

    /// <summary>Stamp stored after the last successful APK build, or null when none yet.</summary>
    public static string? LoadRemembered(LunetProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        try
        {
            if (!project.Exists(RelativePath)) return null;
            var text = project.ReadText(RelativePath).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProjectException)
        {
            return null;
        }
    }

    /// <summary>
    /// True when a previous APK stamp exists and the project content no longer matches it.
    /// False when no APK was built yet (nothing to mark stale).
    /// </summary>
    public static bool IsObsolete(LunetProject project)
    {
        var remembered = LoadRemembered(project);
        if (remembered is null) return false;
        return !string.Equals(remembered, Compute(project), StringComparison.Ordinal);
    }

    private static void Append(IncrementalHash hash, ReadOnlySpan<byte> data)
    {
        hash.AppendData(BitConverter.GetBytes(data.Length));
        hash.AppendData(data);
    }
}
