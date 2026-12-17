using Ecosystem.Sync.Server;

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
    public void EmptyAddressListCannotFallBackToHostDefaults() =>
        Assert.NotNull(StartupGuard.DevModeProblem(" ; ; ", _ => null));
}
