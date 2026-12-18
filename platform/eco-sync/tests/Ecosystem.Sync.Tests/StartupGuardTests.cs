using Ecosystem.Sync.Server;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Ecosystem.Sync.Tests;

public sealed class StartupGuardTests
{
    [Fact]
    public void TheDevelopmentMode_RefusesToStart_OffLoopback_OrMixedWithOperationalSettings()
    {
        static string? None(string _) => null;
        Assert.Null(StartupGuard.DevModeProblem("http://127.0.0.1:5077", None));
        Assert.Null(StartupGuard.DevModeProblem("http://localhost:5077;http://[::1]:5078", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://0.0.0.0:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://*:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://+:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://192.168.0.10:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://127.0.0.1:5077;http://0.0.0.0:5078", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://127.0.0.1.lab.invalid:5077", None));
        Assert.NotNull(StartupGuard.DevModeProblem("", None));
        Assert.NotNull(StartupGuard.DevModeProblem("http://127.0.0.1:5077", k => k == "ECO_SYNC_OIDC_ISSUER" ? "https://id.lab.invalid" : null));
    }

    [Fact]
    public async Task LaboratoryUsesGuardedAddressRatherThanAmbientKestrelEndpoints()
    {
        var directory = Directory.CreateTempSubdirectory("eco-sync-listener-");
        try
        {
            const string guardedHost = "127.0.0.1";
            // Test with a different loopback host so even the pre-fix implementation
            // could not bind an external interface. Port zero avoids hard-coded ports.
            await using var app = EcoSyncServer.CreateLaboratory(
                new EcoSyncOptions { DatabasePath = Path.Combine(directory.FullName, "sync.db"), Url = $"http://{guardedHost}:0" },
                new DevStaticTokenResolver());
            app.Configuration["Kestrel:Endpoints:OtherLoopback:Url"] = "http://127.0.0.2:0";
            var ct = TestContext.Current.CancellationToken;
            await app.StartAsync(ct);
            try
            {
                var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
                var bound = new Uri(Assert.Single(addresses.Addresses));
                Assert.Equal(guardedHost, bound.Host);
                Assert.NotEqual(0, bound.Port);
            }
            finally { await app.StopAsync(CancellationToken.None); }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void EmptyAddressListCannotFallBackToHostDefaults() =>
        Assert.NotNull(StartupGuard.DevModeProblem(" ; ; ", _ => null));
}
