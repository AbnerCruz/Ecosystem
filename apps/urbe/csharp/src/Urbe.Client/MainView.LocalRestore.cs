using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Urbe.Core;

namespace Urbe.Client;

public sealed partial class MainView
{
    /// <summary>Desktop folder picker override for host tests. A SAF URI is never a local path.</summary>
    public Func<Task<string?>>? RestoreParentPicker { get; set; }

    private async Task<string?> PickRestoreParentAsync()
    {
        if (RestoreParentPicker is not null) return await RestoreParentPicker();
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true } storage)
            throw new IOException("Não foi possível selecionar uma pasta local.");
        var picked = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { Title = "Onde criar o cofre restaurado?", AllowMultiple = false });
        if (picked.Count == 0) return null;
        return picked[0].TryGetLocalPath() ?? throw new IOException("Escolha uma pasta local.");
    }

    private static async Task<VaultArchiveImportResult> ReadRestoreArchiveAsync(ImportSelection selection)
    {
        if (selection.IsDirectory || selection.Sources.Count != 1)
            throw new InvalidDataException("Escolha um único ZIP exportado pelo Numa.");
        var limits = new ImportLimits();
        await using var input = await selection.Sources[0].OpenRead(CancellationToken.None);
        using var bytes = new MemoryStream();
        var chunk = new byte[65536];
        while (await input.ReadAsync(chunk) is var count && count > 0)
        {
            if (bytes.Length + count > limits.TotalBytes) throw new InvalidDataException("O ZIP excede o limite de importação.");
            bytes.Write(chunk, 0, count);
        }
        var archive = await Task.Run(() => VaultArchive.Import(bytes.GetBuffer().AsMemory(0, (int)bytes.Length), limits));
        if (archive.Manifest is not { } manifest || archive.Verification is not { Ok: true } ||
            (manifest.TypedData is not null && archive.TypedDataSnapshot is null) ||
            (manifest.Semantics is not null && archive.SemanticDeclarations is null))
            throw new InvalidDataException("O ZIP está incompleto ou não confere com o manifesto do Numa.");
        return archive;
    }

    private static void CheckNewDestination(string target, string active, string database)
    {
        var comparison = StringComparison.OrdinalIgnoreCase;
        foreach (var reserved in new[] { active, Path.GetDirectoryName(database)! })
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(reserved));
            if (target.Equals(root, comparison) || target.StartsWith(root + Path.DirectorySeparatorChar, comparison))
                throw new InvalidDataException("Escolha uma pasta fora do cofre atual e dos dados privados do Numa.");
        }
        for (var dir = new DirectoryInfo(target); dir is not null; dir = dir.Parent)
            if (dir.LinkTarget is not null) throw new InvalidDataException("Escolha uma pasta local sem links simbólicos.");
        if (Directory.Exists(target) || File.Exists(target) || Directory.Exists(database) || File.Exists(database))
            throw new InvalidDataException("O destino já existe ou contém dados anteriores. Escolha outra pasta.");
    }

    private async Task RestoreLocalCopyAsync(ImportSelection selection)
    {
        try
        {
            var host = _vault;
            var identity = host?.AtlasVaultSessionKey;
            var archive = await ReadRestoreArchiveAsync(selection);
            if (host is IRestoreTreeHost provider && identity is not null)
            {
                if (await provider.PickRestoreParentAsync() is not { } destination) return;
                if (!await Dialogs.ConfirmAsync("Criar cofre restaurado?",
                    $"Criar {destination.Name} com {archive.Files.Count} arquivo(s) na pasta escolhida? O cofre aberto será mantido.",
                    "Criar cópia")) return;
                if (!ReferenceEquals(host, _vault) || host.AtlasVaultSessionKey != identity)
                    throw new InvalidDataException("O cofre mudou. Inicie a restauração novamente.");
                var installed = InstalledVersion;
                var warnings = await Task.Run(() => DocumentTreeRestore.Write(archive, destination, identity,
                    TypedDataDirectoryFor, installed, CancellationToken.None));
                await Dialogs.AlertAsync(warnings.Count == 0 ? "Cópia criada" : "Cópia criada com avisos",
                    $"Em Pasta no dispositivo, escolha {destination.Name} para abrir a cópia." +
                    (warnings.Count == 0 ? "" : "\n" + string.Join("\n", warnings)));
                return;
            }
            if (_vault is not FolderVaultStorage { Folder: { } active } source) return;
            if (await PickRestoreParentAsync() is not { } parent) return;
            var target = Path.Combine(Path.GetFullPath(parent), "Numa restaurado");
            var database = TypedDataDirectoryFor(target);
            CheckNewDestination(target, active, database);
            var summary = archive.TypedDataSnapshot is null ? "sem banco de tabelas" : "com banco de tabelas";
            if (!await Dialogs.ConfirmAsync("Criar cofre restaurado?",
                $"{archive.Files.Count} arquivo(s), {summary}. Destino: {target}\nO cofre aberto e as preferências atuais serão mantidos.",
                "Criar cópia")) return;
            if (!ReferenceEquals(source, _vault) || source.Folder != active || database != TypedDataDirectoryFor(target))
                throw new InvalidDataException("O cofre mudou. Inicie a restauração novamente.");
            CheckNewDestination(target, active, database);
            var version = InstalledVersion;
            var report = await Task.Run(() => VaultArchive.RestoreEmpty(archive, target, database, version, new HashSet<string>()));
            var detail = $"Para abrir a cópia, escolha Pasta no dispositivo e selecione {target}.";
            if (report.Diagnostics.Count > 0) detail += "\n" + string.Join("\n", report.Diagnostics);
            await Dialogs.AlertAsync(report.Diagnostics.Count == 0 ? "Cópia criada" : "Cópia criada com avisos", detail);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Dialogs.AlertAsync("Não foi possível restaurar", ex.Message);
        }
    }
}
