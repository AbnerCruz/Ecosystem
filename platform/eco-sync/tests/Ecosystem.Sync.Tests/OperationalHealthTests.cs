using System.Net;
using Ecosystem.Sync.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Ecosystem.Sync.Tests;

public sealed class OperationalHealthTests
{
    private static Uri Address(WebApplication app) => new(Assert.Single(
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses));

    private sealed class Resolver : IPrincipalResolver, IReadinessProbe
    {
        public bool Ready { get; set; } = true;

        public bool IsReady() => Ready;

        public ValueTask<Principal?> ResolveAsync(string bearerToken, CancellationToken ct) =>
            ValueTask.FromResult<Principal?>(null);
    }

    [Fact]
    public async Task Liveness_stays_up_but_readiness_fails_closed_when_an_authority_is_unavailable()
    {
        var dir = Directory.CreateTempSubdirectory("eco-sync-health-").FullName;
        var resolver = new Resolver();
        var options = new EcoSyncOptions
        {
            DatabasePath = Path.Combine(dir, "history.db"),
            Url = "http://127.0.0.1:0"
        };
        var app = EcoSyncServer.Create(options, resolver);
        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            using var http = new HttpClient { BaseAddress = Address(app) };

            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("health/live", TestContext.Current.CancellationToken)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("health/ready", TestContext.Current.CancellationToken)).StatusCode);

            resolver.Ready = false;
            var unavailable = await http.GetAsync("health/ready", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.Equal("no-store", unavailable.Headers.CacheControl?.ToString());
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("health/live", TestContext.Current.CancellationToken)).StatusCode);

            resolver.Ready = true;
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("health/ready", TestContext.Current.CancellationToken)).StatusCode);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
            await app.DisposeAsync();
            Directory.Delete(dir, true);
        }
    }
}

