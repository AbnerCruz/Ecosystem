using System.Diagnostics;
using Avalonia.Threading;

namespace Urbe.Client.Tests;

/// <summary>
/// The one polling helper of the Client tests. Pumps the UI dispatcher until the condition holds and returns at once
/// when it does (no added delay). If the ceiling is reached it FAILS with the description, instead of falling through
/// silently and letting a later, unrelated assertion (or a stale read from disk) report the problem.
/// </summary>
internal static class UiWait
{
    public const int DefaultTimeoutMs = 30000;

    /// <param name="each">Optional extra work per iteration (render tick, layout pass) for waits that depend on it.</param>
    public static async Task UntilAsync(Func<bool> condition, string what, int timeoutMs = DefaultTimeoutMs, Action? each = null)
    {
        var clock = Stopwatch.StartNew();
        each?.Invoke();
        Dispatcher.UIThread.RunJobs();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds >= timeoutMs)
                throw new Xunit.Sdk.XunitException($"Timed out after {timeoutMs} ms waiting for: {what}");
            await Task.Delay(5);
            each?.Invoke();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
