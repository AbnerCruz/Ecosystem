using Ecosystem.Sync.Server;

// eco-sync server. DEV ONLY entry point: the only principal resolver available is the static-token one, and startup refuses
// anything but loopback or any operational identity setting next to it.
// ECO_SYNC_DB (default ./eco-sync.db), ECO_SYNC_URL (default http://127.0.0.1:5077), ECO_SYNC_DEV_TOKENS (JSON, required).
// The OIDC resolver (P10) and the durable grants and ownership (P12) exist as a library, NOT wired here: the operational route
// stays off until the P10 review and the P11 laboratory proof close (#1113).
// Operator commands on the laboratory authorization file ECO_SYNC_AUTHZ_DB (default ./eco-sync-authz.db), no server started:
//   see AuthzCommand.Usage.
// Backup sets of both files (P13, preparation): see BackupCommand.Usage.
var dbPath = Environment.GetEnvironmentVariable("ECO_SYNC_DB") ?? "eco-sync.db";
if (args.Length > 0 && args[0] == "authz")
    return AuthzCommand.Run(new SqliteAuthorization(Environment.GetEnvironmentVariable("ECO_SYNC_AUTHZ_DB") ?? "eco-sync-authz.db"),
        new SyncDatabaseHistory(dbPath), args[1..], Console.Out, Console.Error);

if (args.Length > 0 && args[0] == "backup")
    return BackupCommand.Run(dbPath, Environment.GetEnvironmentVariable("ECO_SYNC_AUTHZ_DB") ?? "eco-sync-authz.db", args[1..], Console.Out, Console.Error);

var tokens = Environment.GetEnvironmentVariable("ECO_SYNC_DEV_TOKENS");
if (string.IsNullOrWhiteSpace(tokens))
{
    Console.Error.WriteLine("ECO_SYNC_DEV_TOKENS ausente: não existe resolvedor de identidade real (ADR-0053); recusando iniciar.");
    return 2;
}
var url = Environment.GetEnvironmentVariable("ECO_SYNC_URL") ?? "http://127.0.0.1:5077";
if (StartupGuard.DevModeProblem(url, Environment.GetEnvironmentVariable) is { } problem)
{
    Console.Error.WriteLine("Recusando iniciar: " + problem);
    return 2;
}
Console.Error.WriteLine("AVISO: resolvedor de tokens ESTÁTICOS de desenvolvimento, sem TLS, só loopback.");
var app = EcoSyncServer.Create(new EcoSyncOptions { DatabasePath = dbPath, Url = url }, DevStaticTokenResolver.FromJson(tokens));
await app.RunAsync();
return 0;
