using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Server;

/// <summary>Local operator command, with the path selected by the existing verified host namespace.</summary>
public static class NumaVaultBindingCommand
{
    public const string Usage = "uso: numa-vault migrate | numa-vault bind <subject> <vault> <space> <operator> --allow-local-edits | numa-vault revoke <subject> <vault>";

    public static int Run(string authzDb, string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            switch (args)
            {
                case ["migrate"]:
                    Open(authzDb).Migrate();
                    output.WriteLine("ok: esquema de vínculos Numa disponível");
                    return 0;
                case ["bind", var subject, var vault, var space, var actor, "--allow-local-edits"]:
                    var result = Open(authzDb).Bind(subject, vault, space, actor, allowLocalEdits: true);
                    if (result is VaultBindResult.Created or VaultBindResult.AlreadyBound)
                    {
                        output.WriteLine(result);
                        return 0;
                    }
                    error.WriteLine(result);
                    return 1;
                case ["revoke", var subject, var vault]:
                    var revoked = Open(authzDb).Revoke(subject, vault);
                    (revoked ? output : error).WriteLine(revoked ? "vínculo retirado" : "vínculo ativo não encontrado");
                    return revoked ? 0 : 1;
                default:
                    error.WriteLine(Usage);
                    return 64;
            }
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or ArgumentException or NumaVaultSchemaException)
        {
            error.WriteLine("operação de vínculo recusada: confira esquema, argumentos e autorização local");
            return 1;
        }
    }

    private static SqliteNumaVaultBindings Open(string authzDb) => new(SqliteAuthorization.OpenExisting(authzDb));
}
