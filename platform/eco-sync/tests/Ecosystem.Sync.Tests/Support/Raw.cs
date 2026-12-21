using System.Net.Sockets;
using System.Text;

namespace Ecosystem.Sync.Tests;

/// <summary>Hand-written HTTP/1.1 over a plain socket, to model clients that misbehave (drop, truncate, trickle) which HttpClient will not.</summary>
public sealed class RawConn : IDisposable
{
    private readonly TcpClient _tcp = new();
    private NetworkStream _s = null!;

    public static async Task<RawConn> ConnectAsync(int port)
    {
        var c = new RawConn();
        await c._tcp.ConnectAsync("127.0.0.1", port, TestContext.Current.CancellationToken);
        c._s = c._tcp.GetStream();
        return c;
    }

    public Task SendAsync(string text) => SendAsync(Encoding.UTF8.GetBytes(text));
    public async Task SendAsync(byte[] bytes) { await _s.WriteAsync(bytes, TestContext.Current.CancellationToken); await _s.FlushAsync(TestContext.Current.CancellationToken); }

    /// <summary>Reads until the peer closes or the timeout passes; returns what arrived.</summary>
    public async Task<string> ReadAllAsync(TimeSpan timeout)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(timeout);
        var buf = new byte[8192]; var sb = new StringBuilder();
        try
        {
            while (true)
            {
                var n = await _s.ReadAsync(buf, cts.Token);
                if (n == 0) break;
                sb.Append(Encoding.UTF8.GetString(buf, 0, n));
                if (HasCompleteResponse(sb.ToString())) break;
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        return sb.ToString();
    }

    private static bool HasCompleteResponse(string text)
    {
        var split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (split < 0) return false;
        foreach (var line in text[..split].Split("\r\n"))
            if (line.StartsWith("content-length:", StringComparison.OrdinalIgnoreCase))
                return text.Length - split - 4 >= int.Parse(line[15..].Trim());
        return text.EndsWith("0\r\n\r\n", StringComparison.Ordinal);
    }

    public static int StatusOf(string response) => response.Length >= 12 && response.StartsWith("HTTP/1.1 ") ? int.Parse(response.AsSpan(9, 3)) : 0;

    public void Dispose() => _tcp.Dispose();

    public static string PushRequest(int port, string token, string space, string body, int? declaredLength = null) =>
        $"POST /eco-sync/v1/spaces/{space}/push HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nAuthorization: Bearer {token}\r\nContent-Type: application/json\r\nContent-Length: {declaredLength ?? Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";
}
