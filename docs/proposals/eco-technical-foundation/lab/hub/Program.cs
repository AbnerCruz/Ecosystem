using Hub.Core;
using System.Security.Cryptography;
if(args.Length!=2) return 10;
string apk=args[0], tampered=args[1];
const string hash="7a6e7fb348473aae71ae33f9c8d6843b13196493733f71d1786b8b396d11359c";
long size=new FileInfo(apk).Length;
using var original=File.OpenRead(apk);
using var copy=new MemoryStream();
await InstallationPolicy.CopyVerifiedAsync(original,copy,size,hash);
if (!string.Equals(hash,Convert.ToHexString(SHA256.HashData(copy.ToArray())),StringComparison.OrdinalIgnoreCase)) return 11;
Console.WriteLine($"PASS: copiar APK publicado aceitou {copy.Length} bytes e preservou hash");
using var altered=File.OpenRead(tampered);
using var discard=new MemoryStream();
try { await InstallationPolicy.CopyVerifiedAsync(altered,discard,size,hash); return 12; }
catch(InvalidDataException) { Console.WriteLine("PASS: um byte modificado em cópia do APK foi rejeitado na conferência final"); }
var cert=new string('A',64);
var policy=new AndroidProductTrust("alpha","io.alpha.app","acme/catalog","alpha-v",cert,"DEC-LAB","", "apps/alpha",true);
policy=policy with { ApprovalOption=InstallationPolicy.ApprovalOptionFor(policy) };
var artifact=new ArtifactChoice("alpha","Alpha",new(new("acme","catalog"),"https://github.com/acme/catalog/releases","alpha-v"),"alpha-v2",new("alpha.apk","https://github.com/acme/catalog/releases/download/alpha-v2/alpha.apk",size,hash),false);
var candidate=new AndroidPackageEvidence("io.alpha.app",20,"2.0",[cert]);
if(!InstallationPolicy.Evaluate(policy,artifact,candidate,null,true).Allowed) return 13;
Console.WriteLine("PASS: decisão de primeira instalação permitida com metadados sintéticos coerentes");
if(InstallationPolicy.Evaluate(policy,artifact,candidate,null,false).Allowed) return 14;
Console.WriteLine("PASS: consentimento negado não autoriza instalação");
if(InstallationPolicy.Evaluate(policy,artifact,candidate with { CurrentSigners=[new string('B',64)] },null,true).Allowed) return 15;
Console.WriteLine("PASS: certificado divergente não autoriza instalação");
if(InstallationPolicy.Evaluate(policy,artifact,candidate,candidate with { VersionCode=21 },true).Allowed) return 16;
Console.WriteLine("PASS: downgrade recusado");
return 0;
