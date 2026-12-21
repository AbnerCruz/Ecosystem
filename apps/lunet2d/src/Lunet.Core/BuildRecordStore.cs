using System.Text;
using System.Text.Json;

namespace Lunet.Core;

/// <summary>
/// Persists the latest <see cref="BuildRecord"/> under <c>.lunet/builds/record.json</c> in the project folder.
/// Uses its own local atomic write; does not call <c>AtomicFile</c> or <c>ProjectStore</c> (LUN-R16).
/// </summary>
public sealed class BuildRecordStore
{
    public const string RelativeFilePath = ".lunet/builds/record.json";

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

    public string RelativePath => RelativeFilePath;

    public void Save(BuildRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var json = record.ToJson();
        if (_localDirectory is { } root)
        {
            WriteAtomicLocal(root, json);
            return;
        }
        if (_project is null)
            throw new InvalidOperationException("BuildRecordStore sem diretório local nem projeto.");
        // SAF / non-local project: the project file layer already writes atomically.
        _project.WriteText(RelativeFilePath, json);
    }

    public BuildRecord? TryLoad()
    {
        try
        {
            if (_localDirectory is { } root)
            {
                var path = Path.Combine(root, RelativeFilePath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path)) return null;
                return BuildRecord.Parse(File.ReadAllText(path, Utf8));
            }
            if (_project is null || !_project.Exists(RelativeFilePath)) return null;
            return BuildRecord.Parse(_project.ReadText(RelativeFilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    public BuildRecord Load() => TryLoad() ?? throw new FileNotFoundException("BuildRecord ausente.", RelativeFilePath);

    private static void WriteAtomicLocal(string projectRoot, string json)
    {
        var path = Path.Combine(projectRoot, RelativeFilePath.Replace('/', Path.DirectorySeparatorChar));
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
