using Ecosystem.Sync.Server;

// Explicit Numa modes never fall through to the static development resolver.
if (args.FirstOrDefault() is "numa-vault" or "numa-lab" or "numa-check" or "numa-service")
    return await NumaSyncCommand.RunAsync(args, Console.Out, Console.Error);

// The default entry point remains a loopback-only laboratory.
var dbPath = Environment.GetEnvironmentVariable("ECO_SYNC_DB") ?? "eco-sync.db";
var tokens = Environment.GetEnvironmentVariable("ECO_SYNC_DEV_TOKENS");
if (string.IsNullOrWhiteSpace(tokens))
{
    Console.Error.WriteLine("ECO_SYNC_DEV_TOKENS ausente: o modo padrão é exclusivo do laboratório (ADR-0053); recusando iniciar.");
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
