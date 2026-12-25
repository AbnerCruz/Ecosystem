using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

public sealed class OperationalHealthTests : IDisposable
{
    private const string Issuer = "https://id.lab.invalid/realms/eco", Audience = "sync-lab", Client = "numa-lab";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("eco-numa-readiness-");

    public void Dispose() => _root.Delete(true);

    [Theory]
    [InlineData("authorization-missing")]
    [InlineData("history-missing")]
    [InlineData("authorization-schema")]
    [InlineData("binding-schema")]
    [InlineData("history-schema")]
    public async Task VerifiedNumaReadinessFailsClosedWithoutRecreatingAuthority(string failure)
    {
        var ct = TestContext.Current.CancellationToken;
        var authorizationPath = VerifiedSyncHost.AuthorizationPath(_root.FullName, Issuer, Audience);
        var historyPath = VerifiedSyncHost.HistoryPath(_root.FullName, Issuer, Audience);
        var auth = new SqliteAuthorization(authorizationPath);
        new SqliteNumaVaultBindings(auth).Migrate();
        using (var history = new SyncStore(historyPath, 8192)) { }
        using var key = RSA.Create(2048);
        var publicKey = new RsaSecurityKey(key.ExportParameters(false)) { KeyId = "public-test" };
        var options = new NumaSyncHost.Options(Issuer, Audience, Client, new Uri("https://sync.lab.invalid/"),
            "lab-instance", "generation", "http://127.0.0.1:0");
        await using var app = NumaSyncHost.CreateLaboratory(_root.FullName, options, [publicKey]);
        await app.StartAsync(ct);
        using var http = new HttpClient
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())
        };

        async Task Verify(string route, HttpStatusCode status, string state)
        {
            using var response = await http.GetAsync(route, ct);
            Assert.Equal(status, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var payload = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!.AsObject();
            Assert.Equal(state, (string?)payload["status"]);
            Assert.Single(payload);
        }

        await Verify("/health/live", HttpStatusCode.OK, "live");
        await Verify("/health/ready", HttpStatusCode.OK, "ready");
        var path = failure.StartsWith("history", StringComparison.Ordinal) ? historyPath : authorizationPath;
        var missing = failure.EndsWith("missing", StringComparison.Ordinal);
        if (missing) File.Move(path, path + ".held");
        try
        {
            if (!missing)
            {
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = failure switch
                {
                    "authorization-schema" => "ALTER TABLE grants DROP COLUMN granted_by",
                    "binding-schema" => "DROP TABLE numa_vault_bindings",
                    _ => "UPDATE meta SET v='999' WHERE k='schema'"
                };
                command.ExecuteNonQuery();
            }
            await Verify("/health/ready", HttpStatusCode.ServiceUnavailable, "unavailable");
            await Verify("/health/live", HttpStatusCode.OK, "live");
            if (missing) Assert.False(File.Exists(path));
            // These are operations probes, not replacements for existing public metadata or auth checks.
            using var info = await http.GetAsync("/eco-sync/v1/info", ct);
            Assert.Equal(HttpStatusCode.OK, info.StatusCode);
            using var anonymous = await http.GetAsync("/eco-sync/v1/me/vault", ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        finally
        {
            if (missing) File.Move(path + ".held", path);
            await app.StopAsync(ct);
        }
    }
}
