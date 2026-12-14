using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Android.Content;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace Institution.Android;

public sealed class ApiException(string code, string message, int status, JsonObject? extra = null) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
    public JsonObject? Extra { get; } = extra;
    public bool Offline => Status == 0;
    public string Human => Code switch
    {
        "offline" => "Sem conexão com o servidor. Mostrando dados salvos.",
        "unauthenticated" => "Sessão expirada ou revogada. Entre novamente.",
        "forbidden" => "Sem permissão: " + Message,
        "approval_required" => "Esta ação requer aprovação.",
        "version_conflict" => "Alguém alterou este item antes. Recarregue e tente de novo.",
        _ => string.IsNullOrWhiteSpace(Message) ? $"Falha no servidor ({(Status > 0 ? Status.ToString() : Code)})." : Message,
    };
}

/// <summary>Authenticated client for /api/v1. Mutations carry an idempotency key, so a retry never duplicates.</summary>
public sealed class Api(string baseUrl, string? token)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(40) };
    public string BaseUrl { get; } = baseUrl.TrimEnd('/');
    public string? Token { get; } = token;

    private HttpRequestMessage Req(HttpMethod m, string path, JsonNode? body = null, string? idem = null)
    {
        var r = new HttpRequestMessage(m, BaseUrl + path);
        if (Token != null) r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        if (idem != null) r.Headers.Add("Idempotency-Key", idem);
        if (body != null) r.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return r;
    }

    public async Task<JsonNode?> Send(HttpRequestMessage req, CancellationToken ct = default)
    {
        HttpResponseMessage resp;
        try { resp = await Http.SendAsync(req, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { throw new ApiException("offline", ex.Message, 0); }
        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            JsonObject? j = null;
            try { j = JsonNode.Parse(text) as JsonObject; } catch { }
            if (resp.IsSuccessStatusCode) return j?["data"]?.DeepClone() ?? j;
            var e = j?["error"] as JsonObject;
            throw new ApiException(e?["code"]?.ToString() ?? "http_" + (int)resp.StatusCode, e?["message"]?.ToString() ?? text, (int)resp.StatusCode, e);
        }
    }

    public Task<JsonNode?> Cmd(string name, JsonObject? args = null, CancellationToken ct = default)
        => Send(Req(HttpMethod.Post, "/api/v1/commands/" + name, args ?? new JsonObject(), IsMutation(name) ? Guid.NewGuid().ToString("N") : null), ct);

    // Reuse the same HTTP idempotency key until the service confirms the send.
    internal Task<JsonNode?> SendConversationMessage(ConversationSendAttempt attempt, CancellationToken ct = default)
        => Send(Req(HttpMethod.Post, "/api/v1/commands/messages.send", attempt.Arguments(), attempt.RequestId), ct);

    private static bool IsMutation(string n) => !(n.EndsWith(".list") || n.EndsWith(".get") || n.EndsWith(".log") || n.EndsWith(".read") || n.EndsWith(".search") || n.EndsWith(".status") || n.EndsWith(".usage"));

    public async Task<JsonObject> Ready(CancellationToken ct = default)
    {
        try
        {
            using var resp = await Http.GetAsync(BaseUrl + "/ready", ct);
            return JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)) as JsonObject ?? throw new ApiException("bad_response", "Resposta inesperada", (int)resp.StatusCode);
        }
        catch (ApiException) { throw; }
        catch (Exception ex) { throw new ApiException("offline", ex.Message, 0); }
    }

    public Task<JsonNode?> Bootstrap(string code, string owner) => Send(Req(HttpMethod.Post, "/api/v1/bootstrap", new JsonObject { ["install_code"] = code, ["owner_name"] = owner, ["device_label"] = global::Android.OS.Build.Model }));

    /// <summary>Long-poll for events after a cursor (works on mobile networks where SSE is fragile).</summary>
    public async Task<(JsonArray events, long cursor)> Events(long after, CancellationToken ct)
    {
        var d = await Send(Req(HttpMethod.Get, $"/api/v1/events?format=json&wait=25&after={after}"), ct) as JsonObject;
        return ((d?["events"] as JsonArray) ?? new JsonArray(), d?["cursor"]?.GetValue<long>() ?? after);
    }

    public async Task<byte[]> Download(string path, CancellationToken ct = default)
    {
        using var resp = await Http.SendAsync(Req(HttpMethod.Get, path), ct);
        if (!resp.IsSuccessStatusCode) throw new ApiException("http_" + (int)resp.StatusCode, "Falha no download", (int)resp.StatusCode);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<JsonNode?> Upload(string path, byte[] body, CancellationToken ct = default)
    {
        var r = Req(HttpMethod.Post, path); r.Content = new ByteArrayContent(body);
        return await Send(r, ct);
    }
}

/// <summary>Token kept encrypted with an AES key that lives in the Android Keystore (non-exportable).</summary>
public static class SecureStore
{
    private const string Alias = "institution_token_key";
    private static ISharedPreferences Prefs(Context c) => c.GetSharedPreferences("institution", FileCreationMode.Private)!;

    private static IKey Key()
    {
        var ks = KeyStore.GetInstance("AndroidKeyStore")!; ks.Load(null);
        if (ks.ContainsAlias(Alias)) return ks.GetKey(Alias, null)!;
        var gen = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        gen.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm).SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone).SetKeySize(256).Build());
        return gen.GenerateKey()!;
    }

    public static void Save(Context c, string server, string token)
    {
        var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
        cipher.Init(CipherMode.EncryptMode, Key());
        var enc = cipher.DoFinal(Encoding.UTF8.GetBytes(token))!;
        Prefs(c).Edit()!.PutString("server", server)!.PutString("iv", Convert.ToBase64String(cipher.GetIV()!))!.PutString("tok", Convert.ToBase64String(enc))!.Apply();
    }

    public static (string? server, string? token) Load(Context c)
    {
        var p = Prefs(c);
        var server = p.GetString("server", null);
        try
        {
            var iv = p.GetString("iv", null); var tok = p.GetString("tok", null);
            if (iv == null || tok == null) return (server, null);
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(128, Convert.FromBase64String(iv)));
            return (server, Encoding.UTF8.GetString(cipher.DoFinal(Convert.FromBase64String(tok))!));
        }
        catch { return (server, null); }
    }

    public static void ClearToken(Context c) => Prefs(c).Edit()!.Remove("iv")!.Remove("tok")!.Apply();
}

/// <summary>Read cache: last successful answer per query, with its time. Never used for mutations.</summary>
public sealed class ReadCache(Context c)
{
    private readonly string _dir = Path.Combine(c.CacheDir!.AbsolutePath, "reads");
    private static string Name(string key) => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(key)));
    public void Put(string key, JsonNode? value)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, Name(key)), new JsonObject { ["at"] = DateTimeOffset.UtcNow.ToString("O"), ["v"] = value?.DeepClone() }.ToJsonString());
    }
    public (JsonNode? value, DateTimeOffset at)? Get(string key)
    {
        var f = Path.Combine(_dir, Name(key));
        if (!File.Exists(f)) return null;
        var j = JsonNode.Parse(File.ReadAllText(f))!;
        return (j["v"], DateTimeOffset.Parse(j["at"]!.ToString()));
    }
    public void Clear() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
}
