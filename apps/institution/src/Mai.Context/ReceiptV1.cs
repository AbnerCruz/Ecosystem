using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mai.Context;

// Proposal only. No default path, registration, token or discovery.
internal sealed record ReplyQuery(int Version,string Room,string Message,string Execution,string Agent,
    string Nonce,string Binding)
{
    internal bool Valid()=>Version==1 && Id(Room) && Id(Message) && Id(Execution) && Id(Agent) &&
        Hex(Nonce,32) && Hex(Binding,64);
    internal static bool Id(string value)=>value is {Length:>0 and <=64} &&
        value.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    internal static bool Hex(string value,int length)=>value?.Length==length && value.All(char.IsAsciiHexDigitLower);

    // Equality only. Authentication and grant checks remain mandatory.
    internal string Bind(ContextHttpProfile profile,ContextPerson actor)=>Digest("mai.receipt.1.request",
        profile.Policy.Origin.AbsoluteUri,profile.Target.AbsoluteUri,actor.Issuer,profile.Policy.Client,
        profile.Policy.Audience,actor.Subject,actor.Instance,actor.Participant,Room,Message,Execution,Agent,Nonce);

    internal string Confirm(string id,long seq,string prompt,string reply)=>Digest("mai.receipt.1.result",
        Binding,id,seq.ToString(System.Globalization.CultureInfo.InvariantCulture),prompt,reply);

    private static string Digest(params string[] fields)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> size=stackalloc byte[4];
        foreach(var field in fields)
        {
            var bytes=Encoding.UTF8.GetBytes(field);
            BinaryPrimitives.WriteInt32BigEndian(size,bytes.Length);
            hash.AppendData(size);
            hash.AppendData(bytes);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}

internal sealed record ReplyProof(int Version,string Message,long Sequence,string PromptHash,string ReplyHash,string Binding);

[JsonSerializable(typeof(ReplyQuery))]
[JsonSerializable(typeof(ReplyProof))]
internal sealed partial class ReceiptJson : JsonSerializerContext
{
    internal const int Limit=1024;
    internal static readonly ReceiptJson Strict=new(new JsonSerializerOptions {
        PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower, AllowDuplicateProperties=false,
        RespectRequiredConstructorParameters=true, RespectNullableAnnotations=true,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow, MaxDepth=3
    });
}
