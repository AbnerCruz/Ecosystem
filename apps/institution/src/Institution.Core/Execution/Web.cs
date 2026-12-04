using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Institution.Core.Execution;

/// <summary>
/// Outbound HTTP for agents: public destinations only. DNS is resolved and every address checked
/// (loopback, private, link-local/metadata, CGNAT, multicast, unique-local are refused); the connection is
/// pinned to the checked address (no DNS rebinding) and every redirect is re-validated.
/// When the host must use an egress proxy (HTTPS_PROXY), the name is still checked before the request.
/// </summary>
public static class Egress
{
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast)) return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] == 10 || b[0] == 0 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || b[0] >= 224 || (b[0] == 192 && b[1] == 0 && b[2] == 0) || (b[0] == 198 && (b[1] == 18 || b[1] == 19)));
        }
        if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal) return false;
        return true;
    }

    public static async Task<IPAddress[]> ResolvePublic(string host, CancellationToken ct)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".internal") || host.EndsWith(".local"))
            throw new DomainException("egress_denied", $"Destination '{host}' is not public", 403);
        var addrs = IPAddress.TryParse(host, out var lit) ? [lit] : await Dns.GetHostAddressesAsync(host, ct);
        if (addrs.Length == 0 || addrs.Any(a => !IsPublic(a))) throw new DomainException("egress_denied", $"Destination '{host}' resolves to a non-public address", 403);
        return addrs;
    }

    public static void CheckUrl(Uri u)
    {
        if (u.Scheme is not ("http" or "https")) throw new DomainException("egress_denied", "Only http/https", 403);
        if (!u.IsDefaultPort && u.Port is not (80 or 443 or 8080 or 8443)) throw new DomainException("egress_denied", "Port not allowed", 403);
        if (!string.IsNullOrEmpty(u.UserInfo)) throw new DomainException("egress_denied", "Credentials in URL are not allowed", 403);
    }

    public static HttpClient CreateClient(Func<HttpMessageHandler>? factory = null)
    {
        if (factory != null) return new HttpClient(factory()) { Timeout = TimeSpan.FromSeconds(30) };
        var proxied = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HTTPS_PROXY") ?? Environment.GetEnvironmentVariable("https_proxy"));
        var h = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = proxied, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };
        if (!proxied)
            h.ConnectCallback = async (ctx, ct) =>
            {
                var addrs = await ResolvePublic(ctx.DnsEndPoint.Host, ct);
                var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await s.ConnectAsync(addrs[0], ctx.DnsEndPoint.Port, ct); return new NetworkStream(s, true); }
                catch { s.Dispose(); throw; }
            };
        return new HttpClient(h) { Timeout = TimeSpan.FromSeconds(30) };
    }

    public sealed record Fetched(string FinalUrl, int Status, string ContentType, byte[] Body, bool Truncated, DateTimeOffset At);

    public static async Task<Fetched> FetchAsync(HttpClient http, string url, int maxBytes, DateTimeOffset now, CancellationToken ct)
    {
        var u = new Uri(url);
        for (var hop = 0; hop < 5; hop++)
        {
            CheckUrl(u);
            await ResolvePublic(u.Host, ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, u);
            req.Headers.UserAgent.ParseAdd("InstitutionPlatform/0.1 (+self-hosted)");
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)resp.StatusCode is >= 300 and < 400 && resp.Headers.Location != null) { u = new Uri(u, resp.Headers.Location); continue; }
            await using var s = await resp.Content.ReadAsStreamAsync(ct);
            var ms = new MemoryStream(); var buf = new byte[16384]; int n; var trunc = false;
            while ((n = await s.ReadAsync(buf, ct)) > 0) { if (ms.Length + n > maxBytes) { ms.Write(buf, 0, (int)(maxBytes - ms.Length)); trunc = true; break; } ms.Write(buf, 0, n); }
            return new Fetched(u.ToString(), (int)resp.StatusCode, resp.Content.Headers.ContentType?.ToString() ?? "application/octet-stream", ms.ToArray(), trunc, now);
        }
        throw new DomainException("egress_denied", "Too many redirects", 403);
    }

    /// <summary>Crude readable-text extraction from HTML for model context.</summary>
    public static string ToText(byte[] body, string contentType)
    {
        var s = Encoding.UTF8.GetString(body);
        if (!contentType.Contains("html")) return s;
        s = System.Text.RegularExpressions.Regex.Replace(s, "<(script|style|noscript)[^>]*>.*?</\\1>", " ", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, "<[^>]+>", " ");
        s = WebUtility.HtmlDecode(s);
        return System.Text.RegularExpressions.Regex.Replace(s, "\\s+", " ").Trim();
    }
}
