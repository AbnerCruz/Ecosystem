using System.Net.Http.Json;
using System.Security.Cryptography;
using Ecosystem.Identity.Client;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Urbe.Client;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

static void Check(bool value) { if(!value) throw new Exception("check failed"); }
var root = Directory.CreateTempSubdirectory("p25-check-").FullName;
try {
var db = Path.Combine(root,"authority.db");
var authority = new SqliteAuthorization(db);
authority.Grant("conta-a","space-a",SpaceAccess.ReadWrite,"operator");
using var rsa = RSA.Create(2048);
var key = new RsaSecurityKey(rsa){KeyId="test-key"};
var verify = new RsaSecurityKey(rsa.ExportParameters(false)){KeyId=key.KeyId};
const string issuer="https://id.lab.invalid/realms/eco", audience="eco-sync", client="numa-android", vault="cofre-a";
var origin = new Uri("https://sync.lab.invalid");
var service = new NumaVaultConfirmationService(issuer,audience,client,origin,"instance-a",[verify],SqliteAuthorization.OpenExisting(db),new Existing());
var now=DateTime.UtcNow;
var jwt=new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor {
 Issuer=issuer,Audience=audience,TokenType="at+jwt",IssuedAt=now.AddSeconds(-1),Expires=now.AddMinutes(5),
 Claims=new Dictionary<string,object>{{"sub","conta-a"},{"client_id",client},{"sid","session-conta-a"},{"jti","test-conta-a"}},
 SigningCredentials=new SigningCredentials(key, SecurityAlgorithms.RsaSha256)});
var memory=new MemoryRefreshTokenStore();
memory.Save("synthetic");
using var idp=new HttpClient(new Idp(jwt));
var session=new AccountSession(idp,new(new(issuer+"/auth"),new(issuer+"/token"),new(issuer+"/revoke"),client,new("https://numa.invalid/return")),memory);
using var numa=new NumaAccount(session);
Check(await numa.ResumeAsync(default));
var result=await service.ConfirmAsync((await session.GetAccessTokenAsync(default))!,vault,default);
var expected=new NumaVaultBinding(issuer,audience,client,origin,"instance-a","conta-a",vault,"space-a");
Check(result.Status==NumaVaultConfirmationStatus.Confirmed && result.Binding==expected);
var binding=result.Binding!;
var reads=0;
string? Read(CancellationToken ct) {
 reads++;
 var token=session.GetAccessTokenAsync(ct).GetAwaiter().GetResult();
 if(token is null) return null;
 var current=service.ConfirmAsync(token,vault,ct).AsTask().GetAwaiter().GetResult();
 return current.Status==NumaVaultConfirmationStatus.Confirmed && current.Binding==binding ? token : null;
}
var grant=new ProvisionedTypedSyncSession(new(binding.Issuer,binding.Subject,binding.ServiceInstance,binding.Space),binding.ServiceOrigin,Read);
Check(grant.ReadVerifiedToken(default)==jwt);
Console.WriteLine("PASS Numa session -> P12 RW -> exact provisioned scope and origin");
var local=Path.Combine(root,"local");
var queue=Path.Combine(root,"queue");
DataOp Create(string type)=>DataOp.CreateType(new TypeDef(type,1,[new FieldDef("amount",FieldKind.Number)]));
using(var old=SyncedTypedDataStore.Open(local))old.Commit([Create("Local")]);
var journal=Path.Combine(local,"sync.json");
var before=File.ReadAllBytes(journal);
try {using var claimed=SyncedTypedDataStore.OpenForAccount(local,grant.Scope);throw new Exception("adopted");} catch(IOException){}
await using(var tables=new TypedSyncAccountSession(queue,grant)){
 await tables.RunLocalAsync(s=>s.Commit([Create("Item")]));
 Check(reads==1);
 authority.RevokeSession("session-conta-a");
 var outcome=await tables.SyncAsync();
 Check(outcome.Interrupted && outcome.Pending==1 && outcome.Pushed==0 && reads>1);
}
var net=new Count();
using var http=new HttpClient(net){BaseAddress=grant.Origin};
var clientSync=new HttpSyncAuthority(http,grant.Scope.Space,()=>grant.ReadVerifiedToken(default)??throw new IOException());
using(var reopened=SyncedTypedDataStore.OpenForAccount(queue,grant.Scope)){
 Check(reopened.PendingCount==1 && reopened.GetType("Item")!=null && reopened.GetType("Local")==null);
 int prior=reads;
 var retry=reopened.SyncForAccount(clientSync,grant.Scope);
 Check(reads>prior && net.Sends==0 && retry.Interrupted && retry.Pushed==0 && retry.Pending==1);
}
Check(before.SequenceEqual(File.ReadAllBytes(journal)));
Console.WriteLine("PASS revoked on reconnect, interrupted, zero transport calls on retry, one pending after reopen, local journal unchanged");
} finally {Directory.Delete(root,true);}
sealed class Existing:INumaVaultBindings {
 public ValueTask<string?> FindSpaceAsync(string subject,string id,CancellationToken ct)=>ValueTask.FromResult<string?>(subject=="conta-a"&&id=="cofre-a"?"space-a":null);
}
sealed class Idp(string jwt):HttpMessageHandler {
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)=>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=JsonContent.Create(new{access_token=jwt,token_type="Bearer",expires_in=300,refresh_token="rotated"})});
}
sealed class Count:HttpMessageHandler {
 public int Sends;
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct){ Sends++;throw new Exception("unexpected transport"); }
}
