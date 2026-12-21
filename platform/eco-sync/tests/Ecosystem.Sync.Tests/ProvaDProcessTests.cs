using System.Diagnostics;

namespace Ecosystem.Sync.Tests;

public sealed class ProvaDProcessTests
{
    [Fact]
    public async Task IndependentProcessResumesItsOwnCheckpointAfterCommitBeforeLocalAck()
    {
        await using var h = await TestHost.StartAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        var peer = new MiniClient.MiniClient(h.Http, "space-a", () => TestHost.TokenA, "peer");
        peer.Set("task-reentry", "original");
        Assert.Equal(1, await peer.PushAsync(ct));
        Assert.Equal(1, await peer.PullAsync(ct));

        async Task Run(string phase)
        {
            var exe = Path.Combine(AppContext.BaseDirectory,
                OperatingSystem.IsWindows() ? "Ecosystem.Sync.MiniClient.exe" : "Ecosystem.Sync.MiniClient");
            using var child = Process.Start(new ProcessStartInfo(exe)
            {
                WorkingDirectory = h.Dir, UseShellExecute = false,
                RedirectStandardInput = true, RedirectStandardOutput = true,
                ArgumentList = { phase, h.BaseAddress.Port.ToString() }
            })!;
            try
            {
                await child.StandardInput.WriteLineAsync(TestHost.TokenA);
                if (phase == "start")
                {
                    Assert.Equal("accepted", await child.StandardOutput.ReadLineAsync(ct));
                    Assert.False(child.HasExited);
                    child.Kill();
                }
                await child.WaitForExitAsync(ct);
                if (phase == "resume") Assert.Equal(0, child.ExitCode);
            }
            finally
            {
                if (!child.HasExited) child.Kill();
                await child.WaitForExitAsync();
            }
        }

        await Run("start");
        var file = Path.Combine(h.Dir, "mini.state.json");
        Assert.DoesNotContain(TestHost.TokenA, await File.ReadAllTextAsync(file, ct));
        Assert.Equal(1, await peer.PullAsync(ct));
        var committed = peer.Replica["task-reentry"];
        Assert.Equal("edited before exit", committed.Text);
        Assert.Equal(MiniClient.MiniClient.RevisionOf(committed.Text), committed.Revision);
        await Run("resume");
        Assert.Equal(0, await peer.PullAsync(ct));
        var recovered = new MiniClient.MiniClient(h.Http, "space-a", () => TestHost.TokenA, "mini-process");
        recovered.ImportState(await File.ReadAllTextAsync(file, ct));
        Assert.Equal(0, recovered.Pending);
        Assert.Equal(committed, Assert.Single(recovered.Replica.Values));
        Assert.Equal(0, await recovered.PullAsync(ct));
    }
}
