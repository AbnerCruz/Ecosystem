using Ecosystem.Sync.Server;

// Local operator mode and verified Numa laboratory are explicit; static development stays the default.
if (args.FirstOrDefault() is "numa-vault" or "numa-lab" or "numa-check")
    return await NumaSyncCommand.RunAsync(args, Console.Out, Console.Error);

// Laboratory only. The executable has no operational identity route.
var dbPath = Environment.GetEnvironmentVariable("ECO_SYNC_DB") ?? "eco-sync.db";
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
var app = EcoSyncServer.CreateLaboratory(new EcoSyncOptions { DatabasePath = dbPath, Url = url }, DevStaticTokenResolver.FromJson(tokens));
await app.RunAsync();
return 0;
