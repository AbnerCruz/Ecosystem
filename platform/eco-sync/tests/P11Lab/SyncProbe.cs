using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.JsonWebTokens;

internal static class SyncProbe
{
    public static async Task Run(JsonElement data, string subject)
    {
        var token = data[3][0].GetString()!;
        var dir = Directory.CreateTempSubdirectory("p12-loopback-");
        try
        {
            var db = Path.Combine(dir.FullName, "authz.db");
            var writer = new SqliteAuthorization(db);
            var reader = SqliteAuthorization.OpenExisting(db);
            var resolver = new OidcAccessTokenResolver(new OidcResolverOptions
            {
                Issuer = "http://127.0.0.1:17610/realms/eco-lab", Audience = "eco-sync",
                SigningKeys = OidcResolverOptions.KeysFromJwks(data[0].GetRawText()), ClockSkew = TimeSpan.Zero
            }, reader, reader);
            await using var app = EcoSyncServer.Create(new EcoSyncOptions
            {
                DatabasePath = Path.Combine(dir.FullName, "sync.db"), Url = "http://127.0.0.1:0"
            }, resolver);
            await app.StartAsync();
            try
            {
                using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
                    { BaseAddress = new Uri(app.Urls.Single()) };
                async Task Expect(string bearer, HttpStatusCode status, bool push = false)
                {
                    using var request = new HttpRequestMessage(push ? HttpMethod.Post : HttpMethod.Get,
                        "eco-sync/v1/spaces/lab/" + (push ? "push" : "pull"));
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
                    if (push)
                        request.Content = JsonContent.Create(new
                        {
                            replicaId = "r1", opId = "op1", recordType = "test.rec", recordId = "n1",
                            kind = "put", revision = "rev-1", body = "synthetic",
                            bodyHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("synthetic")))
                        });
                    using var response = await http.SendAsync(request);
                    if (response.StatusCode != status)
                        throw new InvalidOperationException($"Expected {status}, received {response.StatusCode}");
                    if (status != HttpStatusCode.OK) return;
                    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                    if (push ? doc.RootElement.GetProperty("receipt").GetProperty("author").GetString() != subject
                             : doc.RootElement.GetProperty("deltas").GetArrayLength() != 1)
                        throw new InvalidOperationException("Sync receipt or history mismatch");
                }
                await Expect(data[1][0].GetString()!, HttpStatusCode.Unauthorized);
                await Expect(data[2][0].GetString()!, HttpStatusCode.Unauthorized);
                await Expect(data[3][1].GetString()!, HttpStatusCode.Unauthorized);
                await Expect(token, HttpStatusCode.NotFound);
                writer.Grant(subject, "lab", SpaceAccess.Read, "lab");
                await Expect(token, HttpStatusCode.Forbidden, push: true);
                writer.Grant(subject, "lab", SpaceAccess.ReadWrite, "lab");
                await Expect(token, HttpStatusCode.OK, push: true);
                await Expect(token, HttpStatusCode.OK);
                writer.Revoke(subject, "lab");
                await Expect(token, HttpStatusCode.NotFound);
                writer.Grant(subject, "lab", SpaceAccess.Read, "lab");
                await Expect(token, HttpStatusCode.OK);
                writer.RevokeToken(new JsonWebToken(token).Id);
                await Expect(token, HttpStatusCode.Unauthorized);
                Console.WriteLine("PASS P12 strict eco-sync audience, author, push/pull, grant changes and live jti denial");
            }
            finally { await app.StopAsync(); }
        }
        finally { dir.Delete(recursive: true); }
    }
}
