using System.Net;
using System.Net.Sockets;
using Ecosystem.Sync.Server;
using Microsoft.AspNetCore.Builder;

namespace EcoVerticalSliceLab;

/// <summary>
/// The real eco-sync server (Kestrel, SQLite file) bound to 127.0.0.1 on an ephemeral port, authenticating with the identity-lab token
/// contract instead of the static development tokens. <see cref="RestartAsync"/> reopens the same file on the same port.
/// </summary>
public sealed class LabHost : IAsyncDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("eco-slice-").FullName;
    private readonly int _port;
    private readonly EcoSyncOptions _options;
    private readonly IPrincipalResolver _resolver;
    private WebApplication? _app;

    public HttpClient Http { get; private set; } = null!;
    public Uri BaseAddress => new($"http://127.0.0.1:{_port}/");
    public string DbPath => Path.Combine(_dir, "eco-sync.db");

    private LabHost(IPrincipalResolver resolver)
    {
        _resolver = resolver;
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); _port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        _options = new EcoSyncOptions { DatabasePath = DbPath, Url = $"http://127.0.0.1:{_port}" };
    }

    public static async Task<LabHost> StartAsync(IPrincipalResolver resolver)
    {
        for (var attempt = 1; ; attempt++)   // the probed port can be taken before Kestrel binds it: pick again
        {
            var h = new LabHost(resolver);
            try { await h.BootAsync(); return h; }
            catch (IOException) when (attempt < 8) { await h.DisposeAsync(); }
        }
    }

    private async Task BootAsync()
    {
        _app = EcoSyncServer.Create(_options, _resolver);
        await _app.StartAsync();
        Http = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
    }

    public async Task StopAsync()
    {
        if (_app is null) return;
        Http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = null;
    }

    public async Task RestartAsync() { await StopAsync(); await BootAsync(); }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
