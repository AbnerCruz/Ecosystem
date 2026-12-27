#if NUMA_IDENTITY_PILOT
using Ecosystem.Identity.Client;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed class NoteCopyGrantTests
{
    [Fact]
    public async Task LocalGrantMatchesTheWholeDeliveryAndCanEndBetweenPreviewAndConsent()
    {
        var recipient = new MessagesBinding(new Uri("https://lab.invalid/"), "https://lab.invalid/realms/eco",
            NumaMessagesProfile.Client, NumaMessagesProfile.Audience, "user", "lab", "participant");
        var request = new NoteCopyRequest(recipient, "chat", "pedido", "msg", 2, "agent", "exec", "org",
            "org", "art_a", 1, 5, new string('a', 64), "vault", "Nota.md");
        using var end = new CancellationTokenSource();
        var limit = DateTimeOffset.UtcNow.AddMinutes(1);
        var profile = new NumaMessagesProfile("lab", new MemoryRefreshTokenStore())
            { MayCopyToNotes = new NumaNoteCopyGrant(request, limit, end.Token).AllowsAsync };
        var ct = TestContext.Current.CancellationToken;
        Assert.True(await profile.MayCopyToNotes(request, ct));
        Assert.False(await profile.MayCopyToNotes(request with { DestinationVault = "other" }, ct));
        Assert.False(await profile.MayCopyToNotes(request with { Recipient = recipient with { Subject = "other" } }, ct));
        Assert.False(await profile.MayCopyToNotes(request with { ExecutionId = "other" }, ct));
        Assert.False(await profile.MayCopyToNotes(request with { Sha256 = new string('b', 64) }, ct));
        Assert.False(await new NumaNoteCopyGrant(request, DateTimeOffset.UtcNow, end.Token).AllowsAsync(request, ct));
        Assert.False(await new NumaNoteCopyGrant(request, limit, default).AllowsAsync(request, ct));
        end.Cancel();
        Assert.False(await profile.MayCopyToNotes(request, ct));
    }
}
#endif
