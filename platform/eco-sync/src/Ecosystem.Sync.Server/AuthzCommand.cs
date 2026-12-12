namespace Ecosystem.Sync.Server;

/// <summary>P12 (#1113), CANDIDATE: operator commands on the authorization file. Exit 0 ok, 1 refused, 64 usage.</summary>
public static class AuthzCommand
{
    public static int Run(SqliteAuthorization a, string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            switch (args)
            {
                case ["provision", var owner, var space]:
                    if (a.Provision(owner, space)) { output.WriteLine($"{space}: dono {owner}"); return 0; }
                    error.WriteLine($"{space} já tem quem acesse; use grant pelo dono."); return 1;
                case ["grant", var subject, var space, "r" or "rw", var by]:
                    a.Grant(subject, space, args[3] == "rw" ? SpaceAccess.ReadWrite : SpaceAccess.Read, by); output.WriteLine("ok"); return 0;
                case ["revoke", var subject, var space]:
                    if (a.Revoke(subject, space)) { output.WriteLine("ok"); return 0; }
                    error.WriteLine("não havia essa permissão"); return 1;
                case ["revoke-session", var v]: a.RevokeSession(v); output.WriteLine("ok"); return 0;
                case ["revoke-token", var v]: a.RevokeToken(v); output.WriteLine("ok"); return 0;
                case ["revoke-subject", var v]: a.RevokeSubject(v); output.WriteLine("ok"); return 0;
                case ["show", var subject]:
                    foreach (var (space, access) in a.For(subject).OrderBy(p => p.Key, StringComparer.Ordinal))
                        output.WriteLine($"{space} {(access == SpaceAccess.ReadWrite ? "rw" : "r")}");
                    return 0;
                default:
                    error.WriteLine("uso: authz provision <dono> <espaço> | grant <conta> <espaço> r|rw <por> | revoke <conta> <espaço> | revoke-session <sid> | revoke-token <jti> | revoke-subject <conta> | show <conta>");
                    return 64;
            }
        }
        catch (ArgumentException e) { error.WriteLine(e.Message); return 1; }
    }
}
