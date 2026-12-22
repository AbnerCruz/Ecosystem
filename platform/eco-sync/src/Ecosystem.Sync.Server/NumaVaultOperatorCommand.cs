using System.Text.Json;

namespace Ecosystem.Sync.Server;

internal static class NumaVaultOperatorCommand
{
    public const string Usage = """
        prepare | migrate
        owner-assign <subject> <space> <operator>
        grant-rw <subject> <space> <operator> | grant-revoke <subject> <space>
        bind <subject> <vault> <space> <operator> --allow-local-edits | revoke <subject> <vault>
        backup <new-dir> <new-receipt-file> | verify-backup <dir> <receipt-file>
        restore <dir> <receipt-file> <new-private-root> <current-generation> <next-generation>
        """;

    public static int Run(string root, string issuer, string audience, string[] command, TextWriter output, TextWriter error)
    {
        root = NumaSyncOffline.RequirePrivateDirectory(root);
        var authz = VerifiedSyncHost.AuthorizationPath(root, issuer, audience);
        switch (command)
        {
            case ["prepare"]:
                output.WriteLine(VerifiedSyncHost.PrepareEmptyOffline(root, issuer, audience)
                    ? "bases vazias preparadas; autorizações e migração de vínculo são explícitas"
                    : "bases existentes; nenhuma alteração");
                return 0;
            case ["owner-assign", var subject, var space, var actor]:
                var authority = OpenAuthority(authz);
                if (!authority.AssignOwner(subject, space, actor) && authority.OwnerOf(space) != subject)
                    throw new BackupException("O espaço já tem outro titular.");
                output.WriteLine("titularidade confirmada");
                return 0;
            case ["grant-rw", var subject, var space, var actor]:
                var grantAuthority = OpenAuthority(authz);
                if (grantAuthority.OwnerOf(space) is null) throw new BackupException("O espaço exige titularidade declarada antes da concessão.");
                grantAuthority.Grant(subject, space, SpaceAccess.ReadWrite, actor);
                output.WriteLine("concessão de leitura e escrita registrada");
                return 0;
            case ["grant-revoke", var subject, var space]:
                OpenAuthority(authz).Revoke(subject, space);
                output.WriteLine("concessão explícita ausente");
                return 0;
            case ["backup", var directory, var receipt]:
                RequireDatabaseFiles(root, issuer, audience);
                Backup(root, issuer, audience, directory, receipt);
                output.WriteLine("cópia preparada e recibo separado; confira com verify-backup");
                return 0;
            case ["verify-backup", var directory, var receipt]:
                directory = RequireBackup(directory);
                VerifiedSyncHost.VerifyReceipt(root, issuer, audience, directory, ReadReceipt(receipt));
                output.WriteLine("cópia e recibo conferem");
                return 0;
            case ["restore", var directory, var receipt, var nextRoot, var currentGeneration, var nextGeneration]:
                if (!Validation.Token(currentGeneration, 64) || !Validation.Token(nextGeneration, 64) || currentGeneration == nextGeneration)
                    throw new BackupException("A restauração exige geração externa nova e distinta da vigente.");
                RequireDatabaseFiles(root, issuer, audience);
                directory = RequireBackup(directory);
                nextRoot = NumaSyncOffline.RequirePrivateDirectory(nextRoot);
                VerifiedSyncHost.RestoreOffline(root, issuer, audience, directory, ReadReceipt(receipt), nextRoot);
                output.WriteLine("bases preparadas em raiz separada; nenhuma ativação");
                output.WriteLine($"historyGeneration={nextGeneration}");
                return 0;
            case ["migrate"] or ["revoke", _, _] or ["bind", _, _, _, _, "--allow-local-edits"]:
                RequireAuthorityFile(authz);
                return NumaVaultBindingCommand.Run(authz, command, output, error);
            default:
                error.WriteLine(Usage);
                return 64;
        }
    }

    private static SqliteAuthorization OpenAuthority(string path)
    {
        RequireAuthorityFile(path);
        return SqliteAuthorization.OpenExisting(path);
    }

    private static void RequireAuthorityFile(string path)
    {
        NumaSyncOffline.RequireDataDirectory(Path.GetDirectoryName(path)!);
        NumaSyncOffline.RequireRegularFile(path);
    }

    private static void RequireDatabaseFiles(string root, string issuer, string audience)
    {
        RequireAuthorityFile(VerifiedSyncHost.AuthorizationPath(root, issuer, audience));
        NumaSyncOffline.RequireRegularFile(VerifiedSyncHost.HistoryPath(root, issuer, audience));
    }

    private static string RequireBackup(string directory)
    {
        directory = NumaSyncOffline.RequirePrivateDirectory(directory);
        foreach (var file in new[] { BackupSet.ManifestFile, BackupSet.AuthzFile, BackupSet.SyncFile })
            NumaSyncOffline.RequireRegularFile(Path.Combine(directory, file));
        return directory;
    }

    private static VerifiedSyncHost.RecoveryReceipt ReadReceipt(string receipt)
    {
        receipt = NumaSyncOffline.Absolute(receipt);
        NumaSyncOffline.RequirePrivateDirectory(Path.GetDirectoryName(receipt)!);
        NumaSyncOffline.RequireRegularFile(receipt);
        using var stream = File.OpenRead(receipt);
        if (stream.Length is < 2 or > 16384) throw new BackupException("Recibo inválido.");
        return JsonSerializer.Deserialize<VerifiedSyncHost.RecoveryReceipt>(stream, Wire.Json)
            ?? throw new BackupException("Recibo inválido.");
    }

    private static void Backup(string root, string issuer, string audience, string directory, string receipt)
    {
        directory = NumaSyncOffline.NewPathInPrivateDirectory(directory);
        receipt = NumaSyncOffline.NewPathInPrivateDirectory(receipt);
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (directory.Equals(receipt, pathComparison)) throw new BackupException("O recibo deve ficar separado da cópia.");
        var backupStage = NumaSyncOffline.CreateStage(Path.GetDirectoryName(directory)!);
        string? receiptStage = null;
        try
        {
            receiptStage = NumaSyncOffline.CreateStage(Path.GetDirectoryName(receipt)!);
            var recorded = VerifiedSyncHost.BackupOffline(root, issuer, audience, backupStage);
            var stagedReceipt = Path.Combine(receiptStage, "receipt");
            var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(stagedReceipt, fileOptions))
            {
                JsonSerializer.Serialize(stream, recorded, Wire.Json);
                stream.Flush(flushToDisk: true);
            }
            Directory.Move(backupStage, directory);
            try { File.Move(stagedReceipt, receipt); }
            catch (IOException)
            {
                throw new BackupException("Cópia preservada; o recibo não chegou ao destino. Faça outra cópia em novos destinos.");
            }
        }
        finally
        {
            if (Directory.Exists(backupStage)) Directory.Delete(backupStage, recursive: true);
            if (receiptStage is not null) Directory.Delete(receiptStage, recursive: true);
        }
    }
}
