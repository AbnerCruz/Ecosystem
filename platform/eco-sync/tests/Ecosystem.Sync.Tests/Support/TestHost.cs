using System.Net;
using System.Net.Sockets;
using Ecosystem.Sync.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Ecosystem.Sync.Tests;

/// <summary>A real Kestrel server on loopback with a SQLite file. <see cref="RestartAsync"/> stops it and reopens the same file on the same port.</summary>
public sealed class TestHost : IAsyncDisposable
{
    public const string TokenA = "dev-token-a", TokenB = "dev-token-b", TokenReader = "dev-token-reader";
    private readonly string _dir = Directory.CreateTempSubdirectory("eco-sync-test-").FullName;
    private readonly int _port;
    private readonly EcoSyncOptions _options;
    private WebApplication? _app;

    public DevStaticTokenResolver Tokens { get; } = new DevStaticTokenResolver()
        .Add(TokenA, "tenant-a", ("space-a", SpaceAccess.ReadWrite), ("shared-name", SpaceAccess.ReadWrite))
        .Add(TokenB, "tenant-b", ("space-b", SpaceAccess.ReadWrite), ("shared-name", SpaceAccess.ReadWrite))
        .Add(TokenReader, "reader-a", ("space-a", SpaceAccess.Read));

    public string DbPath => Path.Combine(_dir, "eco-sync.db");
    public HttpClient Http { get; private set; } = null!;
    public Uri BaseAddress => new($"http://127.0.0.1:{_port}/");

    private TestHost(long maxBody)
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); _port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        _options = new EcoSyncOptions { DatabasePath = DbPath, Url = $"http://127.0.0.1:{_port}", MaxBodyBytes = maxBody };
    }

    public static async Task<TestHost> StartAsync(long maxBody = 1024 * 1024)
    {
        // the free port is probed and released before Kestrel binds it, so another process can take it in between: pick again
        for (var attempt = 1; ; attempt++)
        {
            var h = new TestHost(maxBody);
            try { await h.BootAsync(); return h; }
            catch (IOException) when (attempt < 8)
            {
                await h.DisposeAsync();
            }
        }
    }

    private async Task BootAsync()
    {
        _app = EcoSyncServer.Create(_options, Tokens);
        await _app.StartAsync();
        Http = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
    }

    public HttpClient NewClient() => new() { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(30) };

    public async Task StopAsync()
    {
        if (_app is null) return;
        Http?.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = null;
    }

    public async Task RestartAsync() { await StopAsync(); await BootAsync(); }

    /// <summary>Stops the server, lets <paramref name="mutate"/> touch the database files (restore, damage), then boots on the same file.</summary>
    public async Task RestartWithAsync(Action<string> mutate) { await StopAsync(); mutate(DbPath); await BootAsync(); }

    public int Port => _port;
    public string Dir => _dir;

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
