using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mai.Client;

// Separate from the session snapshot. Never deserialize an inbox, a command or a binding.
internal sealed record WrittenItem(string Item,string Result,string Evidence);
internal sealed record WrittenRound(int Round,DateTimeOffset Sent,WrittenItem[] Items);
internal sealed record PersonalCopy(string? Text=null,WorkPlan? Plan=null,WrittenRound[]? Submissions=null)
{
    internal const int Limit=1024*1024;
    private static readonly JsonSerializerOptions Options=new(){AllowDuplicateProperties=false,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};

    internal static PersonalCopy PersonalPlan(WorkPlan plan)
    {
        // Keep local references and revision numbers, but omit other people's profiles.
        return new(Plan:plan with {Team=plan.Team.Select((role,i)=>role.Agent?role:role with {
            History=role.History.Select(_=>new ProfileRevision($"Pessoa local {i+1}","Perfil omitido")).ToArray()
        }).ToArray()});
    }

    private static string Count(int n,string one,string many)=>n+" "+(n==1?one:many);
    internal string Summary=>Plan is {} p?p.Name+" · "+Count(p.Missions.Length,"missão","missões")+" · "+
        Count(p.Missions.Sum(m=>m.Attempts?.Length??0),"entrega","entregas"):
        Text is {} text?"Rascunho · "+Count(text.Length,"caractere","caracteres"):
        "Meus envios · "+Count(Submissions!.Length,"rodada","rodadas");

    private void Validate()
    {
        if((Text!=null?1:0)+(Plan!=null?1:0)+(Submissions!=null?1:0)!=1) throw new InvalidDataException();
        if(Text!=null && (Text.Length>100000 || string.IsNullOrWhiteSpace(Text))) throw new InvalidDataException();
        Plan?.Checked();
        if(Submissions is {} rounds && (rounds.Length is <1 or >100 ||
            rounds.Any(r=>r.Round<=0 || r.Items.Length is <1 or >8 ||
                r.Items.Any(i=>!Creation.Printable(i.Item,48) || !MissingDelivery.Valid(i.Result,i.Evidence)))))
            throw new InvalidDataException();
    }

    // v1: magic, random salt, nonce, authentication tag, ciphertext.
    private static ReadOnlySpan<byte> Magic=>"MAICOPY1"u8;
    private static byte[] Key(string password,byte[] file)=>
        Rfc2898DeriveBytes.Pbkdf2(password,file.AsSpan(8,16),600000,HashAlgorithmName.SHA256,32);
    internal byte[] Seal(string password)
    {
        Validate();
        var plain=JsonSerializer.SerializeToUtf8Bytes(this,Options);
        if(plain.Length>Limit-52) throw new InvalidDataException();
        var file=new byte[plain.Length+52];
        Magic.CopyTo(file);
        RandomNumberGenerator.Fill(file.AsSpan(8,28));
        var key=Key(password,file);
        try
        {
            using var aes=new AesGcm(key,16);
            aes.Encrypt(file.AsSpan(24,12),plain,file.AsSpan(52),file.AsSpan(36,16),Magic);
            return file;
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
    }
    internal static PersonalCopy Open(byte[] file,string password)
    {
        if(file.Length is <=52 or >Limit || !file.AsSpan().StartsWith(Magic)) throw new InvalidDataException();
        var plain=new byte[file.Length-52];
        var key=Key(password,file);
        try
        {
            using var aes=new AesGcm(key,16);
            aes.Decrypt(file.AsSpan(24,12),file.AsSpan(52),file.AsSpan(36,16),plain,Magic);
            var copy=JsonSerializer.Deserialize<PersonalCopy>(plain,Options)??throw new InvalidDataException();
            copy.Validate();
            return copy;
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
    }
}
