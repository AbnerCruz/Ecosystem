using System.Text;

namespace Lunet.Core;

/// <summary>
/// Thrown when a packaged asset requires a third-party notice but none was supplied (LUN-R15).
/// The message always names the missing asset path.
/// </summary>
public sealed class ThirdPartyNoticeException : InvalidOperationException
{
    public ThirdPartyNoticeException(string assetPath, string message) : base(message)
    {
        AssetPath = assetPath;
    }

    public string AssetPath { get; }
}

/// <summary>
/// Opens a packaged Android asset by relative path (for example
/// <c>licenses/SharpGLTF/LICENSE.txt</c>). Returns null when the asset is absent.
/// Injected in tests; on device the Android head supplies an Assets opener.
/// </summary>
public delegate Stream? AndroidAssetOpener(string relativePath);

/// <summary>
/// Builds the combined third-party notices document for a game APK (LUN-R15):
/// asset notices from <see cref="ProvenanceLedger"/> plus runtime notices under
/// <c>apps/lunet2d/third-party/**</c> and/or packaged Android assets under
/// <c>licenses/**</c> (injectable for tests). Refuses the build when
/// <see cref="ProvenanceLedgerEntry.NoticeRequired"/> is true and the notice text is empty.
/// </summary>
public static class ThirdPartyNotices
{
    /// <summary>Path key for <see cref="OfflineGameApkBuilder.Build"/> (<c>game/…</c> → <c>assets/game/…</c>).</summary>
    public const string PackageEntryPath = "game/THIRD-PARTY.txt";

    /// <summary>Final ZIP entry path inside a signed game APK.</summary>
    public const string ApkAssetPath = "assets/game/THIRD-PARTY.txt";

    /// <summary>Well-known SharpGLTF license path inside the Android APK asset tree.</summary>
    public const string AndroidSharpGltfLicensePath = "licenses/SharpGLTF/LICENSE.txt";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly string[] AndroidPackagedLicensePaths =
    [
        AndroidSharpGltfLicensePath,
    ];

    /// <summary>
    /// Validates the ledger then returns the full UTF-8 text of <c>THIRD-PARTY.txt</c>.
    /// </summary>
    public static string GenerateDocument(
        ProvenanceLedger ledger,
        string? runtimeThirdPartyRoot = null,
        AndroidAssetOpener? androidAssets = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        Validate(ledger);
        var runtimeNotices = CollectAllRuntimeNotices(runtimeThirdPartyRoot, androidAssets);
        return Render(ledger, runtimeNotices);
    }

    /// <summary>
    /// Pure helper: produces the <c>game/THIRD-PARTY.txt</c> map entry ready for injection into
    /// <see cref="OfflineGameApkBuilder"/> / a future <c>GameBuildPipeline</c> wiring (after R16).
    /// </summary>
    public static KeyValuePair<string, byte[]> CreatePackageEntry(
        ProvenanceLedger ledger,
        string? runtimeThirdPartyRoot = null,
        AndroidAssetOpener? androidAssets = null)
    {
        string text = GenerateDocument(ledger, runtimeThirdPartyRoot, androidAssets);
        return new KeyValuePair<string, byte[]>(PackageEntryPath, Utf8.GetBytes(text));
    }

    /// <summary>
    /// R15 refusal rule: every entry with <see cref="ProvenanceLedgerEntry.NoticeRequired"/> must
    /// carry a non-empty <see cref="ProvenanceLedgerEntry.NoticeText"/>.
    /// </summary>
    public static void Validate(ProvenanceLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        foreach (var entry in ledger.Assets)
        {
            if (!entry.NoticeRequired) continue;
            if (!string.IsNullOrWhiteSpace(entry.NoticeText)) continue;
            string path = string.IsNullOrWhiteSpace(entry.AssetPath) ? "(sem caminho)" : entry.AssetPath;
            throw new ThirdPartyNoticeException(
                path,
                $"Aviso de terceiros exigido ausente para o asset '{path}'. " +
                "Preencha a atribuição/aviso antes de gerar o APK.");
        }
    }

    /// <summary>
    /// Walks parents from the Core assembly looking for <c>apps/lunet2d/third-party</c>
    /// (or a bare <c>third-party</c> next to the Lunet product root).
    /// </summary>
    public static string ResolveDefaultThirdPartyRoot()
    {
        for (DirectoryInfo? cursor = new(AppContext.BaseDirectory);
             cursor is not null;
             cursor = cursor.Parent)
        {
            string nested = Path.Combine(cursor.FullName, "apps", "lunet2d", "third-party");
            if (Directory.Exists(nested)) return nested;
            string sibling = Path.Combine(cursor.FullName, "third-party");
            if (Directory.Exists(sibling) &&
                (File.Exists(Path.Combine(cursor.FullName, "Lunet.slnx")) ||
                 File.Exists(Path.Combine(cursor.FullName, "AGENTS.md"))))
                return sibling;
        }
        throw new DirectoryNotFoundException(
            "Pasta apps/lunet2d/third-party não encontrada a partir do runtime atual.");
    }

    /// <summary>
    /// Builds an <see cref="AndroidAssetOpener"/> that reads relative paths from a filesystem
    /// tree (test stand-in for <c>Context.Assets.Open</c> on Android).
    /// </summary>
    public static AndroidAssetOpener DirectoryAssetOpener(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string full = Path.GetFullPath(root);
        return relative =>
        {
            if (string.IsNullOrWhiteSpace(relative)) return null;
            string normalized = relative.Replace('\\', '/').Trim().TrimStart('/');
            if (normalized.Split('/').Any(p => p is "" or "." or "..")) return null;
            string path = Path.Combine(full, normalized.Replace('/', Path.DirectorySeparatorChar));
            if (!path.StartsWith(full, StringComparison.Ordinal) || !File.Exists(path)) return null;
            return File.OpenRead(path);
        };
    }

    private static IReadOnlyList<(string RelativePath, string Text)> CollectAllRuntimeNotices(
        string? runtimeThirdPartyRoot,
        AndroidAssetOpener? androidAssets)
    {
        var byKey = new Dictionary<string, (string RelativePath, string Text)>(StringComparer.OrdinalIgnoreCase);

        string? root = runtimeThirdPartyRoot;
        if (root is null)
        {
            try { root = ResolveDefaultThirdPartyRoot(); }
            catch (DirectoryNotFoundException) { root = null; }
        }
        if (root is not null)
        {
            foreach (var notice in CollectRuntimeNotices(root))
                byKey[NormalizeNoticeKey(notice.RelativePath)] = notice;
        }

        foreach (var notice in CollectAndroidPackagedNotices(androidAssets))
        {
            string key = NormalizeNoticeKey(notice.RelativePath);
            // Filesystem third-party wins when both exist; Android fill gaps (device APK).
            byKey.TryAdd(key, notice);
        }

        return byKey.Values
            .OrderBy(n => n.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string NormalizeNoticeKey(string relativePath)
    {
        string n = relativePath.Replace('\\', '/');
        // sharpgltf/LICENSE.txt and licenses/SharpGLTF/LICENSE.txt are the same component.
        if (n.EndsWith("sharpgltf/LICENSE.txt", StringComparison.OrdinalIgnoreCase) ||
            n.EndsWith("SharpGLTF/LICENSE.txt", StringComparison.OrdinalIgnoreCase))
            return "sharpgltf/LICENSE.txt";
        return n;
    }

    private static IReadOnlyList<(string RelativePath, string Text)> CollectAndroidPackagedNotices(
        AndroidAssetOpener? androidAssets)
    {
        if (androidAssets is null) return [];
        var result = new List<(string, string)>();
        foreach (var relative in AndroidPackagedLicensePaths)
        {
            Stream? stream = null;
            try
            {
                stream = androidAssets(relative);
                if (stream is null) continue;
                using var reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: true);
                stream = null; // ownership transferred to reader
                string text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text)) continue;
                result.Add((relative.Replace('\\', '/'), text.TrimEnd() + "\n"));
            }
            finally
            {
                stream?.Dispose();
            }
        }
        return result;
    }

    private static IReadOnlyList<(string RelativePath, string Text)> CollectRuntimeNotices(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return [];

        var result = new List<(string, string)>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                     .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(file);
            if (!IsNoticeFileName(name)) continue;
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            string text = File.ReadAllText(file);
            if (string.IsNullOrWhiteSpace(text)) continue;
            result.Add((relative, text.TrimEnd() + "\n"));
        }
        return result;
    }

    private static bool IsNoticeFileName(string name) =>
        name.Equals("LICENSE", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("LICENSE.md", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("NOTICE", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("NOTICE.txt", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("COPYING", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("COPYING.txt", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".LICENSE.txt", StringComparison.OrdinalIgnoreCase);

    private static string Render(
        ProvenanceLedger ledger,
        IReadOnlyList<(string RelativePath, string Text)> runtimeNotices)
    {
        var sb = new StringBuilder();
        sb.AppendLine("THIRD-PARTY NOTICES");
        sb.AppendLine("===================");
        sb.AppendLine();
        sb.AppendLine("Este arquivo lista avisos de terceiros do runtime Lunet e dos assets");
        sb.AppendLine("embutidos neste jogo. Gerado localmente no build offline (LUN-R15).");
        sb.AppendLine();

        sb.AppendLine("## Runtime");
        sb.AppendLine();
        if (runtimeNotices.Count == 0)
        {
            sb.AppendLine("(nenhum notice de runtime encontrado)");
            sb.AppendLine();
        }
        else
        {
            foreach (var (relative, text) in runtimeNotices)
            {
                sb.AppendLine("---");
                sb.AppendLine("Componente: " + relative);
                sb.AppendLine();
                sb.Append(text);
                if (!text.EndsWith('\n')) sb.AppendLine();
                sb.AppendLine();
            }
        }

        sb.AppendLine("## Assets do jogo");
        sb.AppendLine();
        var withNotice = ledger.Assets
            .Where(a => a.NoticeRequired || !string.IsNullOrWhiteSpace(a.NoticeText) ||
                        !string.Equals(a.License, ProvenanceLedgerEntry.UnknownMarker, StringComparison.Ordinal))
            .OrderBy(a => a.AssetPath, StringComparer.Ordinal)
            .ToArray();
        if (withNotice.Length == 0)
        {
            sb.AppendLine("(nenhum asset com licença/aviso registrado)");
            sb.AppendLine();
        }
        else
        {
            foreach (var entry in withNotice)
            {
                sb.AppendLine("---");
                sb.AppendLine("Asset: " + entry.AssetPath);
                if (!string.IsNullOrWhiteSpace(entry.AssetId))
                    sb.AppendLine("Id: " + entry.AssetId);
                sb.AppendLine("Versão: " + entry.Version);
                sb.AppendLine("SHA-256: " + entry.Sha256);
                sb.AppendLine("Licença: " + entry.License);
                sb.AppendLine("Origem: " + entry.Origin);
                if (!string.IsNullOrWhiteSpace(entry.Attribution))
                    sb.AppendLine("Atribuição: " + entry.Attribution);
                if (!string.IsNullOrWhiteSpace(entry.NoticeText))
                {
                    sb.AppendLine();
                    sb.AppendLine(entry.NoticeText.TrimEnd());
                }
                sb.AppendLine();
            }
        }

        // Stable trailing newline for ZIP integrity comparisons.
        if (sb.Length == 0 || sb[^1] != '\n') sb.AppendLine();
        return sb.ToString();
    }
}
