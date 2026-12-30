using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mai.Context;

// Candidate codecs for distinct ports. Neither endpoint nor identity configuration is
// discoverable from chat, a catalog or a response. No production profile is defined.
internal sealed record ContextHttpProfile(ContextPolicy Policy, Uri Target, string Issuer, string Instance)
{
    // Proposed transport only. No active profile opts in.
    internal bool DirectoryV2 {get;init;}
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

internal sealed record ContextRequest(string ConversationId)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? GuidanceMission {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ResultMission {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? DirectoryCursorV2 {get;init;}
}
internal sealed record ContextResult(ConversationWork Data)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DirectoryPageV2? DirectoryV2 {get;init;}
}
internal sealed record DirectoryPageV2(string Stamp,bool Missions,int Start,string? Next)
{
    internal const int Size=100;
}

// No principal or grant is accepted from the body. The fingerprint is an
// equality check against the authenticated viewer, never proof of identity.
internal sealed record MissionPost(string ConversationId, string OrganizationId, string Binding, string? Title)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool CheckAssignment {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public HumanAssignment? Assignment {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool CheckRename {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public MissionRename? Rename {get;init;}
    internal static string Fingerprint(ContextPerson viewer) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(viewer, ContextJson.Strict.ContextPerson)));
}
internal sealed record MissionReply(string ConversationId, string OrganizationId, string Binding, Guid? Key, string? MissionId);

internal sealed record CreationPort(ContextHttpProfile Reader, ContextHttpProfile Writer)
{
    internal bool Valid(string messagesClient, string messagesAudience) =>
        Reader.Valid() && Writer.Valid() && Reader.Target != Writer.Target &&
        Reader.Policy.Origin == Writer.Policy.Origin && Reader.Issuer == Writer.Issuer &&
        Reader.Instance == Writer.Instance && Writer.Policy.Client != Reader.Policy.Client &&
        Writer.Policy.Audience != Reader.Policy.Audience && Writer.Policy.Client != messagesClient &&
        Writer.Policy.Audience != messagesAudience;
}

[JsonSerializable(typeof(ContextPerson))]
[JsonSerializable(typeof(MissionPost))]
[JsonSerializable(typeof(MissionReply))]
[JsonSerializable(typeof(ContextRequest))]
[JsonSerializable(typeof(ContextResult))]
internal sealed partial class ContextJson : JsonSerializerContext
{
    internal const string ResultHeader = "Mai-Mission-Result";
    internal const string GuidanceHeader = "Mai-Mission-Guidance";
    internal const string CompareHeader = "Mai-Compare-Agents";
    internal const string ProfileHeader = "Mai-Query-Profile";
    internal const string AgentHeader = "Mai-Agent-Status";
    internal const string VersionHeader = "Mai-Mission-Versions";
    internal const string CandidateHeader = "Mai-Human-Candidates";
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
