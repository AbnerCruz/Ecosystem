namespace Ecosystem.Sync.Server;

/// <summary>P12 (#1113), LABORATORY: operator commands on the authorization file. Exit 0 ok, 1 refused, 64 usage.</summary>
public static class AuthzCommand
{
    public const string Usage = "uso: authz provision <dono> <espaço> | assign-owner <dono> <espaço> <por> | owner <espaço> | orphans | grant <conta> <espaço> r|rw <por> | revoke <conta> <espaço> | revoke-session <sid> | revoke-token <jti> | revoke-subject <conta> | show <conta>";

    public static int Run(SqliteAuthorization a, ISpaceHistory history, string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            switch (args)
            {
                case ["provision", var owner, var space]:
                    switch (a.Provision(owner, space, history))
                    {
                        case ProvisionResult.Created: output.WriteLine($"{space}: dono {owner}"); return 0;
                        case ProvisionResult.AlreadyOwned: error.WriteLine($"{space} já tem dono."); return 1;
                        case ProvisionResult.HistoryWithoutOwner: error.WriteLine($"{space} já tem histórico sem dono reconhecido; associe explicitamente com assign-owner."); return 1;
                        default: error.WriteLine("histórico de sincronização ilegível ou ausente (ECO_SYNC_DB): estado desconhecido não é tratado como vazio."); return 1;
                    }
                case ["assign-owner", var owner, var space, var by]:
                    if (a.AssignOwner(owner, space, by)) { output.WriteLine($"{space}: dono {owner}"); return 0; }
                    error.WriteLine($"{space} já tem dono; não é substituído."); return 1;
                case ["orphans"]:
                    if (a.Unowned(history) is not { } orphans) { error.WriteLine("histórico de sincronização ilegível ou ausente: não dá para listar."); return 1; }
                    foreach (var sp in orphans) output.WriteLine(sp);
                    return 0;
                case ["owner", var space]:
                    output.WriteLine(a.OwnerOf(space) ?? "(sem dono)"); return 0;
                case ["grant", var subject, var space, "r" or "rw", var by]:
                    a.Grant(subject, space, args[3] == "rw" ? SpaceAccess.ReadWrite : SpaceAccess.Read, by); output.WriteLine("ok"); return 0;
                case ["revoke", var subject, var space]:
                    if (a.Revoke(subject, space)) { output.WriteLine("ok"); return 0; }
                    error.WriteLine("não havia essa permissão (a titularidade não é removida por revoke)"); return 1;
                case ["revoke-session", var v]: a.RevokeSession(v); output.WriteLine("ok"); return 0;
                case ["revoke-token", var v]: a.RevokeToken(v); output.WriteLine("ok"); return 0;
                case ["revoke-subject", var v]: a.RevokeSubject(v); output.WriteLine("ok"); return 0;
                case ["show", var subject]:
                    foreach (var (space, access) in a.For(subject).OrderBy(p => p.Key, StringComparer.Ordinal))
                        output.WriteLine($"{space} {(access == SpaceAccess.ReadWrite ? "rw" : "r")}");
                    return 0;
                default:
                    error.WriteLine(Usage);
                    return 64;
            }
        }
        catch (ArgumentException e) { error.WriteLine(e.Message); return 1; }
    }
}
