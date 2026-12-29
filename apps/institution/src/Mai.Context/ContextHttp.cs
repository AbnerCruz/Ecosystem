using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mai.Context;

// Candidate codec for the read port. Neither endpoint nor identity configuration is
// discoverable from chat, a catalog or a response. No production profile is defined.
internal sealed record ContextHttpProfile(ContextPolicy Policy, Uri Target, string Issuer, string Instance)
{
    internal bool Valid()
    {
        static bool Id(string? value) => value is { Length: > 0 and <= 256 } &&
            !value.Any(char.IsControl) && !value.Any(char.IsWhiteSpace);
        return Policy?.Origin is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
                   UserInfo: "", PathAndQuery: "/", Fragment: "" } &&
               Target is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
                   UserInfo: "", Query: "", Fragment: "" } &&
               Target.OriginalString == Target.AbsoluteUri && Target.Host == Policy.Origin.Host &&
               Target.AbsolutePath.Length > 1 && !Target.AbsolutePath.Contains('%') &&
               !Target.AbsolutePath.Contains("//", StringComparison.Ordinal) &&
               Uri.TryCreate(Issuer, UriKind.Absolute, out var issuer) &&
               issuer is { Scheme: "https", UserInfo: "", Query: "", Fragment: "" } &&
               Id(Instance) && Id(Policy.Client) && Id(Policy.Audience) && Policy.Client != Policy.Audience;
    }
}

internal sealed record ContextRequest(string ConversationId);
internal sealed record ContextResult(ConversationWork Data);

[JsonSerializable(typeof(ContextRequest))]
[JsonSerializable(typeof(ContextResult))]
internal sealed partial class ContextJson : JsonSerializerContext
{
    internal const int MaxRequest = 2048;
    internal const int MaxResponse = 4 * 1024 * 1024;
    internal static readonly ContextJson Strict = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 12
    });
}
