#if NUMA_IDENTITY_PILOT
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Headless;
using Urbe.Client;

internal static class NativeResumeChecks
{
    internal static void Run()
    {
        if (typeof(NumaAccount).Assembly != typeof(MainView).Assembly) throw new Exception("Adapter outside client");
        AppBuilder.Configure<UrbeApp>().WithInterFont().UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        var view = new MainView();
        if (view.Messages != null) throw new Exception("Unprovisioned inbox");
        using var fixture = new SyntheticSession(new JsonObject
        {
            ["url"] = "http://127.0.0.1/", ["token"] = "local", ["subject"] = "person",
            ["instance"] = "test", ["principal"] = "member"
        });
        var expected = fixture.Binding with { Origin = new Uri("https://service.invalid") };
        using var owner = new NumaAccount(fixture.Account);
        if (fixture.Refreshes != 0 || !owner.ResumeAsync(default).GetAwaiter().GetResult() ||
            fixture.Refreshes != 1 || view.Messages != null)
            throw new Exception("Account renewal requires no inbox");
        Task<MessagesBinding?> Verify(string value, CancellationToken _) =>
            Task.FromResult<MessagesBinding?>(value == "local" ? expected : null);
        if (owner.ResumeMessagesAsync(expected with { Audience = "different" }, Verify, default).GetAwaiter().GetResult() != null ||
            view.Messages != null) throw new Exception("Wrong audience");
        if (!owner.ResumeAsync(default).GetAwaiter().GetResult() || view.Messages != null)
            throw new Exception("Denied inbox ended account");
        var delayed = new TaskCompletionSource<MessagesBinding?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale = owner.ResumeMessagesAsync(expected, (_, _) => delayed.Task, default);
        using var current = owner.ResumeMessagesAsync(expected, Verify, default).GetAwaiter().GetResult();
        if (current?.IsActive != true || view.Messages == null || fixture.Refreshes != 1)
            throw new Exception("Verified resume missing");
        delayed.SetResult(expected);
        for (int i = 0; i < 200 && !stale.IsCompleted; i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        if (!stale.IsCompleted) throw new TimeoutException("Late verification");
        if (stale.GetAwaiter().GetResult() != null || !current.IsActive) throw new Exception("Late replacement");
        var logout = owner.SignOutAsync(default);
        if (view.Messages != null || current.IsActive) throw new Exception("Inbox survived logout");
        logout.GetAwaiter().GetResult();
        Console.WriteLine("PASS native NumaAccount in Urbe.Client, verified resume, audience, stale completion and logout");
    }
}
#endif
