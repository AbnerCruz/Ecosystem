using Ecosystem.Identity.Client;
using System.Net.Http.Json;
using Urbe.Client;

if (args is ["--store"])
{
    RefreshStoreChecks.Run();
    RefreshStoreChecks.CheckSelection();
    Console.WriteLine("PASS encrypted file lifecycle (memory keys)");
    return;
}

if (typeof(NumaAccount).Assembly.GetName().Name != "Urbe.Client")
    throw new Exception("Expected the native client adapter");

await BrowserChecks.Run();
await VaultRenewalChecks.Run();
await SubjectRenewalChecks.Run();
var handler = new Local();
using var http = new HttpClient(handler);
var store = new MemoryRefreshTokenStore();
var origin = new Uri("https://identity.invalid");
AccountSession Open() => new(http, new(new(origin, "auth"), new(origin, "token"),
    new(origin, "revoke"), "numa-test", new(origin, "return")), store);

using (var absent = new NumaAccount(Open()))
    if (await absent.ResumeAsync(default) || handler.Calls != 0)
        throw new Exception("Unexpected session without credentials");

store.Save("initial");
var account = Open();
using var owner = new NumaAccount(account);
if (handler.Calls != 0 || !await owner.ResumeAsync(default) || handler.Calls != 1 || store.Load() != "rotated")
    throw new Exception("Refresh rotation failed");
if (!await owner.ResumeAsync(default) || handler.Calls != 1)
    throw new Exception("Fresh access token not reused");
await owner.SignOutAsync(default);
if (store.Load() != null || account.State != SessionState.SignedOut)
    throw new Exception("Local session persisted after logout");
Console.WriteLine("PASS Urbe.Client: no credential, rotation, reuse, logout");

sealed class Local : HttpMessageHandler
{
    public int Calls;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                access_token = "synthetic", token_type = "Bearer", expires_in = 300, refresh_token = "rotated"
            })
        });
    }
}
