using System.Text;
using System.Text.Json;

namespace Lunet.Core;

/// <summary>
/// Persists a <see cref="BuildRecord"/> under <c>.lunet/builds/{PlayableRevision.Key}.json</c>
/// in the project folder, plus a <c>latest.json</c> pointer to the most recent save.
/// Uses its own local atomic write; does not call <c>AtomicFile</c> or <c>ProjectStore</c> (LUN-R16).
/// </summary>
public sealed class BuildRecordStore
{
    public const string BuildsDirectory = ".lunet/builds";
    public const string LatestFileName = "latest.json";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string? _localDirectory;
    private readonly LunetProject? _project;

    public BuildRecordStore(string projectDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        _localDirectory = Path.GetFullPath(projectDirectory);
    }

    public BuildRecordStore(LunetProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _project = project;
        _localDirectory = project.Files.LocalDirectory is { } disk ? Path.GetFullPath(disk) : null;
    }

    /// <summary>Relative path keyed by <see cref="PlayableRevision.Key"/> / <see cref="BuildRecord.SourceRevision"/>.</summary>
    public static string RelativePathFor(string sourceRevision) =>
        BuildsDirectory + "/" + NormalizeKey(sourceRevision) + ".json";

    public static string LatestRelativePath => BuildsDirectory + "/" + LatestFileName;

    /// <summary>Legacy single-file path kept only so callers reading old docs still resolve something sensible.</summary>
    public string RelativePath => LatestRelativePath;

    public void Save(BuildRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var keyed = RelativePathFor(record.SourceRevision);
        var json = record.ToJson();
        Write(keyed, json);
        Write(LatestRelativePath, json);
    }

    public BuildRecord? TryLoad(string sourceRevision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRevision);
        return TryRead(RelativePathFor(sourceRevision));
    }

    /// <summary>Loads the most recently saved record (<c>latest.json</c>).</summary>
    public BuildRecord? TryLoad() => TryRead(LatestRelativePath);

    public BuildRecord Load(string sourceRevision) =>
        TryLoad(sourceRevision) ?? throw new FileNotFoundException("BuildRecord ausente.", RelativePathFor(sourceRevision));

    public BuildRecord Load() => TryLoad() ?? throw new FileNotFoundException("BuildRecord ausente.", LatestRelativePath);

    private void Write(string relativePath, string json)
    {
        if (_localDirectory is { } root)
        {
            WriteAtomicLocal(root, relativePath, json);
            return;
        }
        if (_project is null)
            throw new InvalidOperationException("BuildRecordStore sem diretório local nem projeto.");
        _project.WriteText(relativePath, json);
    }

    private BuildRecord? TryRead(string relativePath)
    {
        try
        {
            if (_localDirectory is { } root)
            {
                var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path)) return null;
                return BuildRecord.Parse(File.ReadAllText(path, Utf8));
            }
            if (_project is null || !_project.Exists(relativePath)) return null;
            return BuildRecord.Parse(_project.ReadText(relativePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Accepts a <see cref="PlayableRevision.Key"/> (64 hex) or any non-empty revision token sanitized for paths.</summary>
    private static string NormalizeKey(string sourceRevision)
    {
        var key = sourceRevision.Trim();
        if (key.Length == 0) throw new ArgumentException("SourceRevision vazia.", nameof(sourceRevision));
        if (key.Length == 64 && key.All(Uri.IsHexDigit))
            return key.ToUpperInvariant();
        // Non-hex test tokens: keep path-safe characters only.
        var safe = new string(key.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (safe.Length == 0) throw new ArgumentException("SourceRevision inválida para caminho.", nameof(sourceRevision));
        return safe;
    }

    private static void WriteAtomicLocal(string projectRoot, string relativePath, string json)
    {
        var path = Path.Combine(projectRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Utf8))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); }
                catch (IOException) { /* leftover temp is harmless */ }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
