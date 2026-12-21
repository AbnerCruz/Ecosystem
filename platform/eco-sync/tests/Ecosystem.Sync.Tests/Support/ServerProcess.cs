using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Ecosystem.Sync.Tests;

/// <summary>The real server executable as a child process, so a test can kill -9 it in the middle of a write. Lab loopback only, dev token.</summary>
public sealed class ServerProcess : IDisposable
{
    public const string Token = "proc-token";
    private Process? _p;
    public string Db { get; }
    public int Port { get; }
    public Uri Base => new($"http://127.0.0.1:{Port}/");

    public ServerProcess(string db)
    {
        Db = db;
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); Port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
    }

    public async Task StartAsync()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Ecosystem.Sync.Server.exe" : "Ecosystem.Sync.Server");
        var psi = new ProcessStartInfo(exe) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        psi.Environment["ECO_SYNC_DB"] = Db;
        psi.Environment["ECO_SYNC_URL"] = $"http://127.0.0.1:{Port}";
        psi.Environment["ECO_SYNC_DEV_TOKENS"] = "[{\"token\":\"" + Token + "\",\"principal\":\"p\",\"spaces\":{\"space-a\":\"rw\",\"space-b\":\"rw\"}}]";
        _p = Process.Start(psi)!;
        _p.OutputDataReceived += (_, _) => { }; _p.ErrorDataReceived += (_, _) => { };
        _p.BeginOutputReadLine(); _p.BeginErrorReadLine();
        using var http = new HttpClient { BaseAddress = Base, Timeout = TimeSpan.FromSeconds(2) };
        for (var i = 0; i < 200; i++)
        {
            if (_p.HasExited) throw new InvalidOperationException("servidor terminou: " + _p.ExitCode);
            try { if ((await http.GetAsync("eco-sync/v1/info", TestContext.Current.CancellationToken)).IsSuccessStatusCode) return; } catch (HttpRequestException) { } catch (TaskCanceledException) { }
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("servidor não subiu");
    }

    /// <summary>SIGKILL: no shutdown hooks, no flush, no WAL checkpoint.</summary>
    public void Kill9() { if (_p is { HasExited: false }) { _p.Kill(entireProcessTree: true); _p.WaitForExit(); } _p = null; }

    public void Dispose() => Kill9();
}
