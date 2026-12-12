using Ecosystem.Sync.Server;

// eco-sync server entry point.
// Common: ECO_SYNC_DB (default ./eco-sync.db), ECO_SYNC_URL (default http://127.0.0.1:5077).
// Identity, one of:
//   OIDC (P10/P12, CANDIDATE): ECO_SYNC_OIDC_ISSUER, ECO_SYNC_OIDC_AUDIENCE, ECO_SYNC_OIDC_JWKS_FILE (all required together),
//     ECO_SYNC_AUTHZ_DB (default ./eco-sync-authz.db) holds the space grants and revocations.
//   Development: ECO_SYNC_DEV_TOKENS (JSON). Static tokens, loopback only.
// Operator commands on the authorization file (no server started):
//   authz provision <owner> <space> | authz grant <subject> <space> r|rw <by> | authz revoke <subject> <space>
//   authz revoke-session <sid> | authz revoke-token <jti> | authz revoke-subject <subject> | authz show <subject>
var authzPath = Environment.GetEnvironmentVariable("ECO_SYNC_AUTHZ_DB") ?? "eco-sync-authz.db";
if (args.Length > 0 && args[0] == "authz") return AuthzCommand.Run(new SqliteAuthorization(authzPath), args[1..], Console.Out, Console.Error);

var options = new EcoSyncOptions
{
    DatabasePath = Environment.GetEnvironmentVariable("ECO_SYNC_DB") ?? "eco-sync.db",
    Url = Environment.GetEnvironmentVariable("ECO_SYNC_URL") ?? "http://127.0.0.1:5077",
};

var issuer = Environment.GetEnvironmentVariable("ECO_SYNC_OIDC_ISSUER");
var audience = Environment.GetEnvironmentVariable("ECO_SYNC_OIDC_AUDIENCE");
var jwksFile = Environment.GetEnvironmentVariable("ECO_SYNC_OIDC_JWKS_FILE");
IPrincipalResolver resolver;
if (!string.IsNullOrWhiteSpace(issuer) || !string.IsNullOrWhiteSpace(audience) || !string.IsNullOrWhiteSpace(jwksFile))
{
    if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(audience) || string.IsNullOrWhiteSpace(jwksFile) || !File.Exists(jwksFile))
    {
        Console.Error.WriteLine("OIDC incompleto: ECO_SYNC_OIDC_ISSUER, ECO_SYNC_OIDC_AUDIENCE e ECO_SYNC_OIDC_JWKS_FILE (existente) são exigidos juntos; recusando iniciar.");
        return 2;
    }
    var keys = OidcResolverOptions.KeysFromJwks(File.ReadAllText(jwksFile));
    if (keys.Count == 0) { Console.Error.WriteLine("JWKS sem chave de assinatura; recusando iniciar."); return 2; }
    var authz = new SqliteAuthorization(authzPath);
    resolver = new OidcAccessTokenResolver(new OidcResolverOptions { Issuer = issuer, Audience = audience, SigningKeys = keys }, authz, authz);
    Console.Error.WriteLine("Identidade: OIDC (candidata, sem IdP validado em laboratório). Chaves lidas uma vez: rotação exige reinício.");
}
else
{
    var tokens = Environment.GetEnvironmentVariable("ECO_SYNC_DEV_TOKENS");
    if (string.IsNullOrWhiteSpace(tokens))
    {
        Console.Error.WriteLine("Sem identidade: configure OIDC (ECO_SYNC_OIDC_*) ou, só em desenvolvimento, ECO_SYNC_DEV_TOKENS; recusando iniciar.");
        return 2;
    }
    Console.Error.WriteLine("AVISO: resolvedor de tokens ESTÁTICOS de desenvolvimento, sem TLS. Não use fora do loopback.");
    resolver = DevStaticTokenResolver.FromJson(tokens);
}
var app = EcoSyncServer.Create(options, resolver);
await app.RunAsync();
return 0;
