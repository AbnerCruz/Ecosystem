using Ecosystem.Sync.Server;

// eco-sync server. DEV ONLY entry point: the only principal resolver available is the static-token one.
// ECO_SYNC_DB (default ./eco-sync.db), ECO_SYNC_URL (default http://127.0.0.1:5077), ECO_SYNC_DEV_TOKENS (JSON, required).
var tokens = Environment.GetEnvironmentVariable("ECO_SYNC_DEV_TOKENS");
if (string.IsNullOrWhiteSpace(tokens))
{
    Console.Error.WriteLine("ECO_SYNC_DEV_TOKENS ausente: não existe resolvedor de identidade real (ADR-0053); recusando iniciar.");
    return 2;
}
Console.Error.WriteLine("AVISO: resolvedor de tokens ESTÁTICOS de desenvolvimento, sem TLS. Não use fora do loopback.");
var options = new EcoSyncOptions
{
    DatabasePath = Environment.GetEnvironmentVariable("ECO_SYNC_DB") ?? "eco-sync.db",
    Url = Environment.GetEnvironmentVariable("ECO_SYNC_URL") ?? "http://127.0.0.1:5077",
};
var app = EcoSyncServer.Create(options, DevStaticTokenResolver.FromJson(tokens));
await app.RunAsync();
return 0;
