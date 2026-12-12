using System.Net;
using System.Security.Cryptography;
using System.Text;
using EcoIdentityLab;

namespace EcoVerticalSliceLab;

/// <summary>A native client logging in: ephemeral 127.0.0.1 listener, code + PKCE S256, state check (same flow as the identity lab, RFC 8252).</summary>
public static class NativeLogin
{
    public static async Task<TokenPair> LoginAsync(Idp idp, string sub, string device)
    {
        var port = FreePort();
        using var l = new HttpListener();
        l.Prefixes.Add($"http://127.0.0.1:{port}/cb/"); l.Start();
        var redirect = $"http://127.0.0.1:{port}/cb";
        var verifier = B64.Enc(RandomNumberGenerator.GetBytes(32));
        var challenge = B64.Enc(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = B64.Enc(RandomNumberGenerator.GetBytes(16));
        var url = idp.Authorize(Idp.Client, redirect, challenge, "S256", state, sub, device);   // the "browser" follows it to the loopback listener
        var waiter = l.GetContextAsync();
        using var http = new HttpClient();
        _ = http.GetAsync(url);
        var ctx = await waiter;
        var q = System.Web.HttpUtility.ParseQueryString(ctx.Request.Url!.Query);
        ctx.Response.StatusCode = 200; ctx.Response.Close();
        if (q["state"] != state) throw new InvalidOperationException("state mismatch");
        return idp.ExchangeCode(Idp.Client, q["code"]!, verifier, redirect);
    }

    public static string SessionId(string accessToken) =>
        System.Text.Json.Nodes.JsonNode.Parse(B64.Dec(accessToken.Split('.')[1]))!["sid"]!.GetValue<string>();

    private static int FreePort() { var t = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); t.Start(); var p = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop(); return p; }
}
