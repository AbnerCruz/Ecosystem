using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Institution.Server;

// Optional host policy. Never provision from claims, display names, local accounts or Sync.
internal sealed class MessagesAuthority
{
    private sealed record Pair(string Client, string Audience);
    private sealed record Profile(string Origin, string Instance, string Issuer, string Client,
        string Audience, string SyncAudience, string KeyId, string PublicKey)
    {
        public Pair[] AdditionalPairs { get; init; } = [];
    }
    internal sealed record Grant(string Subject, string Participant, string Session, string TokenId);
    private sealed record Ledger(string Profile, Grant[] Grants);
    private static readonly JsonSerializerOptions Strict = new()
    {
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true
    };
    private readonly Profile _profile;
    private readonly FrozenDictionary<string, string> _pairs;
    private readonly MessagesSessions? _sessions;
    private readonly string _path, _digest, _host;
    private readonly TokenValidationParameters _parameters;
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };

    private static bool Id(string? s) => s is { Length: > 0 and <= 256 } && !s.Any(char.IsWhiteSpace) && !s.Any(char.IsControl);
    private static bool Endpoint(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) &&
        u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo == "" && u.Fragment == "" &&
        u.Query == "" && u.AbsoluteUri == s;

    public MessagesAuthority(string path, Platform platform, string? sessions = null)
    {
        if (!Path.IsPathFullyQualified(path) || !platform.HasOwner) throw new InvalidDataException();
        path = Path.GetFullPath(path);
        // A restored conversation database must not restore access grants.
        var relative = Path.GetRelativePath(platform.Options.DataDir, path);
        if ((!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) ||
            new FileInfo(path) is not { LinkTarget: null, Length: > 0 and <= 32768 })
            throw new InvalidDataException("Expected an independent Messages policy");
        var bytes = File.ReadAllBytes(path);
        var p = _profile = JsonSerializer.Deserialize<Profile>(bytes, Strict) ?? throw new InvalidDataException();
        if (!Endpoint(p.Origin) || new Uri(p.Origin).AbsolutePath != "/" || !Endpoint(p.Issuer) ||
            !Id(p.Instance) || p.Instance != platform.Setting("instance.id") || !Id(p.Client) ||
            !Id(p.Audience) || !Id(p.SyncAudience) || p.Audience == p.SyncAudience ||
            !Id(p.KeyId) || !p.PublicKey.StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid Messages profile");
        // Only the live, revocable session authority can admit additional clients.
        // The digest below binds both independent stores to the entire reviewed list.
        if (sessions == null && p.AdditionalPairs.Length != 0)
            throw new InvalidDataException("Additional clients require live sessions");
        Pair[] pairs = [new(p.Client, p.Audience), .. p.AdditionalPairs];
        var names = new HashSet<string>(StringComparer.Ordinal) { p.SyncAudience };
        foreach (var pair in pairs)
            if (pair == null || !Id(pair.Client) || !Id(pair.Audience) ||
                pair.Client.IndexOfAny(['*', '?']) >= 0 || pair.Audience.IndexOfAny(['*', '?']) >= 0 ||
                !names.Add(pair.Client) || !names.Add(pair.Audience))
                throw new InvalidDataException("Expected distinct, exact Messages pairs");
        _pairs = pairs.ToFrozenDictionary(x => x.Client, x => x.Audience, StringComparer.Ordinal);
        _host = new Uri(p.Origin).Authority;
        _digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        _path = path + ".grants";
        using var rsa = RSA.Create();
        rsa.ImportFromPem(p.PublicKey);
        if (rsa.KeySize < 2048) throw new InvalidDataException();
        _parameters = new()
        {
            ValidIssuer = p.Issuer, ValidAudiences = _pairs.Values, ValidateIssuer = true, ValidateAudience = true,
            IgnoreTrailingSlashWhenValidatingAudience = false, ValidTypes = ["at+jwt"], RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256], ValidateIssuerSigningKey = true,
            IssuerSigningKey = new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = p.KeyId },
            TryAllIssuerSigningKeys = false, RequireExpirationTime = true, ValidateLifetime = true, ClockSkew = TimeSpan.Zero
        };
        if (sessions == null) _ = ReadGrants();
        else
        {
            var sessionRelative = Path.GetRelativePath(platform.Options.DataDir, sessions);
            if (!Path.IsPathFullyQualified(sessions) || Path.GetFullPath(sessions) != sessions ||
                !sessionRelative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                Path.GetDirectoryName(sessions) == Path.GetDirectoryName(path) ||
                new FileInfo(sessions).LinkTarget != null || new FileInfo(path + ".policy").LinkTarget != null ||
                p.Issuer != p.Origin + "realms/eco" || p.Client == p.Audience || File.Exists(_path))
                throw new InvalidDataException("Expected distinct stores and the registered local realm");
            _sessions = new MessagesSessions(path, sessions, _digest, p.Issuer);
        }
    }

    internal MessageWorkerProfile BindWorker(Platform platform, string path, string? pin, bool maiReplies=false)
    {
        var file = path + (maiReplies ? ".mai-worker" : ".worker");
        byte[] Read()
        {
            if (new FileInfo(file) is not { LinkTarget: null, Length: > 0 and <= 4096 })
                throw new InvalidDataException("Invalid worker policy file");
            return File.ReadAllBytes(file);
        }
        var bytes = Read();
        if (_sessions == null || pin != Ids.Sha256(bytes) ||
            JsonSerializer.Deserialize<MessageWorkerProfile>(bytes, Strict) is not { } w ||
            w.AuthoritySha256 != _digest) throw new InvalidDataException("Unbound worker");
        bool Current() => Ids.Sha256(Read()) == pin && _sessions.CurrentRevision(w.Participant, w.Revision);
        if(maiReplies)
        {
            if(!_pairs.TryGetValue(MaiReplyHttp.Client,out var audience) || audience!=MaiReplyHttp.Audience ||
                _host!="conta.abicruz.com.br") throw new InvalidDataException("Mai registration unavailable");
            if(w.UnixSocket!=null) platform.BindUnixReply(w,Current);
            else platform.BindLoopbackReply(w,Current);
        }
        else platform.BindMessageWorker(w,Current);
        return w;
    }

    private Grant[] ReadGrants()
    {
        if (new FileInfo(_path).LinkTarget != null) throw new InvalidDataException();
        using var file = File.OpenRead(_path);
        if (file.Length is < 1 or > 1048576) throw new InvalidDataException();
        var ledger = JsonSerializer.Deserialize<Ledger>(file, Strict);
        if (ledger == null || ledger.Profile != _digest || ledger.Grants.Any(g => g == null ||
            !Id(g.Subject) || !Id(g.Participant) || !Id(g.Session) || !Id(g.TokenId)) ||
            ledger.Grants.DistinctBy(g => g.TokenId).Count() != ledger.Grants.Length ||
            ledger.Grants.GroupBy(g => g.Subject).Any(x => x.DistinctBy(g => g.Participant).Count() != 1) ||
            ledger.Grants.GroupBy(g => g.Participant).Any(x => x.DistinctBy(g => g.Subject).Count() != 1))
            throw new InvalidDataException("Invalid Messages grants");
        return ledger.Grants;
    }

    internal sealed class Access(Actor actor, JsonObject identity, Action<Ctx> validate)
    {
        internal Actor Actor => actor;
        internal JsonObject Identity => identity;
        internal void Validate(Ctx context) => validate(context);
    }

    public async Task<Access?> Resolve(Platform platform, HttpContext ctx, string token)
    {
        if (token.Length > 16384 || ctx.Request.Host.Value != _host || ctx.Request.QueryString.HasValue ||
            ctx.Request.Headers.Authorization.Count != 1) return null;
        TokenValidationResult result;
        try { result = await _handler.ValidateTokenAsync(token, _parameters); }
        catch (Exception e) when (e is SecurityTokenException or ArgumentException or FormatException) { return null; }
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt || jwt.Kid != _profile.KeyId) return null;

        JsonElement claims;
        try { claims = JsonElement.Parse(Base64UrlEncoder.DecodeBytes(jwt.EncodedPayload), new JsonDocumentOptions { AllowDuplicateProperties = false }); }
        catch (JsonException) { return null; }
        string? Text(string key) => claims.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (claims.ValueKind != JsonValueKind.Object || Text("iss") != _profile.Issuer ||
            Text("client_id") is not { } client || !_pairs.TryGetValue(client, out var audience) ||
            !claims.TryGetProperty("aud", out var aud) ||
            !(Text("aud") == audience || aud.ValueKind == JsonValueKind.Array && aud.GetArrayLength() == 1 &&
              aud[0].ValueKind == JsonValueKind.String && aud[0].GetString() == audience) ||
            !claims.TryGetProperty("iat", out var iat) || iat.ValueKind != JsonValueKind.Number || !iat.TryGetInt64(out var issued) ||
            !claims.TryGetProperty("exp", out var exp) || exp.ValueKind != JsonValueKind.Number || !exp.TryGetInt64(out var expires) ||
            issued > DateTimeOffset.UtcNow.ToUnixTimeSeconds() || expires <= issued) return null;

        Grant? Live()
        {
            try
            {
                return ReadGrants().SingleOrDefault(g => g.Subject == Text("sub") && g.Session == Text("sid") &&
                    g.TokenId == Text("jti"));
            }
            catch (Exception e) when (e is JsonException or IOException or InvalidDataException or UnauthorizedAccessException)
            { return null; }
        }
        Grant? grant;
        if (_sessions == null) grant = Live();
        else
        {
            var sub = Text("sub");
            var sid = Text("sid");
            var jti = Text("jti");
            if (!Id(sub) || !Id(sid) || !Id(jti) || Text("azp") != client ||
                expires - issued > 300 || issued < 0) return null;
            try
            {
                // Realm SSO can share sid across clients. Rotate within one pair only.
                // Preserve the original single-client cache and global token uniqueness.
                var login = _pairs.Count == 1 ? sid! : JsonSerializer.Serialize(new[] { client, sid! });
                grant = await _sessions.Admit(token, sub!, login, jti!, issued, expires,
                    ctx.Request.Path == "/api/v1/whoami", ctx.RequestAborted);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                or InvalidDataException or Microsoft.Data.Sqlite.SqliteException) { return null; }
        }
        if (grant == null) return null;
        var actor = new Actor(grant.Participant, false, "human", null, Ids.New("cor"));
        bool Active(Ctx x) => Db.Scalar(x.C, x.Tx, """
            SELECT 1 FROM principals WHERE id=$id AND kind='human' AND is_owner=0 AND state='active'
            AND (SELECT value FROM settings WHERE key='instance.id')=$instance
            """, ("$id", grant.Participant), ("$instance", _profile.Instance)) != null;
        if (!platform.Db.Read(c => Active(new Ctx(platform, actor, c, null)))) return null;
        return new(actor, new JsonObject
        {
            ["you"] = grant.Participant, ["is_owner"] = false, ["instance_id"] = _profile.Instance,
            ["iss"] = _profile.Issuer, ["aud"] = audience, ["client_id"] = client,
            ["sub"] = grant.Subject, ["origin"] = _profile.Origin
        }, x =>
        {
            // The body may have stalled or a writer waited. Check again inside
            // the command, before an existing receipt as well as before a write.
            if (!Active(x) || (_sessions == null ? Live() != grant : !_sessions.Current(grant, issued, expires)) ||
                DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= expires)
                throw new DomainException("unauthenticated", "Messages access ended", 401);
        });
    }
}
