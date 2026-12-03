using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace Institution.Core.Execution;

public sealed record SandboxLimits(int TimeoutSeconds = 60, long MemoryBytes = 512L << 20, int MaxProcesses = 64, long MaxFileBytes = 64L << 20, int MaxOutputBytes = 64 << 10, int CpuSeconds = 120);

public sealed record SandboxResult(int? ExitCode, string Stdout, string Stderr, bool TimedOut, bool Cancelled, bool OutputTruncated, long DurationMs)
{
    public JsonObject ToJson() => new()
    {
        ["exit_code"] = ExitCode, ["stdout"] = Stdout, ["stderr"] = Stderr, ["timed_out"] = TimedOut, ["cancelled"] = Cancelled,
        ["output_truncated"] = OutputTruncated, ["duration_ms"] = DurationMs,
    };
}

/// <summary>
/// Linux executor. "bwrap" mode: bubblewrap with every namespace unshared (no network, private PID/IPC/UTS),
/// read-only /usr, no host /etc, /home, /root, data dir or Docker socket, capabilities dropped,
/// no-new-privileges, unprivileged uid, rlimits via prlimit, killed as a whole on timeout/cancel.
/// Without bubblewrap the executor reports itself unavailable instead of degrading silently.
/// </summary>
public sealed class Sandbox
{
    public string Mode { get; }
    public string? Reason { get; }
    private Sandbox(string mode, string? reason) { Mode = mode; Reason = reason; }

    public static Sandbox Unavailable(string reason) => new("unavailable", reason);

    public static Sandbox Detect()
    {
        var forced = Environment.GetEnvironmentVariable("INSTITUTION_EXECUTOR");
        if (forced == "disabled") return new("unavailable", "executor disabled by configuration");
        if (!OperatingSystem.IsLinux()) return new("unavailable", "the isolated executor requires Linux");
        if (Environment.GetEnvironmentVariable("ANDROID_ROOT") != null || Environment.GetEnvironmentVariable("TERMUX_VERSION") != null)
            return new("unavailable", "Android host: proot is not a security sandbox; delegate execution to a Linux node");
        var bwrap = Which("bwrap");
        if (bwrap == null) return new("unavailable", "bubblewrap (bwrap) not installed");
        var probe = new Sandbox("bwrap", null);
        try
        {
            var tmp = Directory.CreateTempSubdirectory("inst-probe");
            var r = probe.RunAsync(tmp.FullName, ["/bin/true"], ".", new SandboxLimits(TimeoutSeconds: 10), null, CancellationToken.None).GetAwaiter().GetResult();
            tmp.Delete(true);
            return r.ExitCode == 0 ? probe : new("unavailable", "bubblewrap probe failed: " + r.Stderr.Trim());
        }
        catch (Exception ex) { return new("unavailable", "bubblewrap probe failed: " + ex.Message); }
    }

    public JsonObject Describe() => new() { ["mode"] = Mode, ["reason"] = Reason, ["network"] = "denied", ["isolation"] = Mode == "bwrap" ? "namespaces+rlimits" : "none" };

    public static string? Which(string name)
        => (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin").Split(':').Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);

    public async Task<SandboxResult> RunAsync(string workspace, IReadOnlyList<string> argv, string cwd, SandboxLimits limits, string? stdin, CancellationToken ct)
    {
        if (Mode != "bwrap") throw new DomainException("executor_unavailable", "Isolated executor unavailable: " + Reason, 503);
        if (argv.Count == 0) throw new DomainException("invalid_argument", "argv is empty");
        var rel = PathGuard.Relative(cwd);
        Directory.CreateDirectory(PathGuard.Resolve(workspace, rel));
        var args = new List<string>
        {
            "--unshare-all", "--die-with-parent", "--new-session", "--cap-drop", "ALL", "--uid", "1000", "--gid", "1000",
            "--ro-bind", "/usr", "/usr", "--proc", "/proc", "--dev", "/dev", "--tmpfs", "/tmp",
            "--bind", workspace, "/work", "--chdir", "/work/" + rel, "--clearenv",
            "--setenv", "HOME", "/work", "--setenv", "PATH", "/usr/local/bin:/usr/bin:/bin", "--setenv", "LANG", "C.UTF-8", "--setenv", "TMPDIR", "/tmp",
        };
        foreach (var l in new[] { "bin", "lib", "lib64", "sbin" })
            if (Directory.Exists("/" + l)) { var target = new DirectoryInfo("/" + l).LinkTarget; if (target != null) args.AddRange(["--symlink", target.TrimStart('/'), "/" + l]); else args.AddRange(["--ro-bind", "/" + l, "/" + l]); }
        foreach (var d in new[] { "/etc/alternatives", "/etc/ssl/certs", "/etc/ld.so.cache", "/etc/localtime" }) args.AddRange(["--ro-bind-try", d, d]);
        args.AddRange(["--", "/usr/bin/prlimit", $"--as={limits.MemoryBytes}", $"--nproc={limits.MaxProcesses}", $"--fsize={limits.MaxFileBytes}", $"--cpu={limits.CpuSeconds}", "--nofile=256", "--core=0", "--"]);
        args.AddRange(argv);

        var psi = new ProcessStartInfo("bwrap") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment.Clear();
        psi.Environment["PATH"] = "/usr/bin:/bin";
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(psi) ?? throw new DomainException("executor_failed", "Could not start sandbox", 500);
        var outBuf = new Capped(limits.MaxOutputBytes); var errBuf = new Capped(limits.MaxOutputBytes);
        var t1 = Pump(p.StandardOutput.BaseStream, outBuf); var t2 = Pump(p.StandardError.BaseStream, errBuf);
        try { if (stdin != null) await p.StandardInput.WriteAsync(stdin); p.StandardInput.Close(); } catch (IOException) { }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(limits.TimeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        bool timedOut = false, cancelled = false;
        try { await p.WaitForExitAsync(linked.Token); }
        catch (OperationCanceledException)
        {
            timedOut = timeout.IsCancellationRequested; cancelled = !timedOut;
            try { p.Kill(entireProcessTree: true); } catch { }
            await p.WaitForExitAsync(CancellationToken.None);
        }
        await Task.WhenAll(t1, t2);
        return new SandboxResult(timedOut || cancelled ? null : p.ExitCode, outBuf.Text, errBuf.Text, timedOut, cancelled, outBuf.Truncated || errBuf.Truncated, sw.ElapsedMilliseconds);
    }

    private static async Task Pump(Stream s, Capped buf)
    {
        var b = new byte[8192]; int n;
        while ((n = await s.ReadAsync(b)) > 0) buf.Add(b, n);
    }

    private sealed class Capped(int max)
    {
        private readonly MemoryStream _ms = new();
        public bool Truncated { get; private set; }
        public void Add(byte[] b, int n) { var room = max - (int)_ms.Length; if (room <= 0) { Truncated = true; return; } if (n > room) { Truncated = true; n = room; } _ms.Write(b, 0, n); }
        public string Text => Encoding.UTF8.GetString(_ms.ToArray());
    }
}

/// <summary>Canonical path resolution inside a workspace; rejects traversal, absolute paths and any symlink component.</summary>
public static class PathGuard
{
    public static string Relative(string rel)
    {
        rel = (rel ?? ".").Replace('\\', '/').Trim();
        if (rel.StartsWith('/') || rel.Contains('\0')) throw new DomainException("path_escape", "Absolute paths are not allowed", 403);
        var parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToList();
        if (parts.Any(p => p == "..")) throw new DomainException("path_escape", "Parent traversal is not allowed", 403);
        return parts.Count == 0 ? "." : string.Join('/', parts);
    }

    public static string Resolve(string root, string rel)
    {
        var r = Relative(rel);
        var rootFull = Path.GetFullPath(root);
        var full = Path.GetFullPath(Path.Combine(rootFull, r));
        if (full != rootFull && !full.StartsWith(rootFull + Path.DirectorySeparatorChar)) throw new DomainException("path_escape", "Path escapes the workspace", 403);
        // No component may be a symlink (a sandboxed process could plant one pointing outside).
        var cur = rootFull;
        foreach (var part in r == "." ? [] : r.Split('/'))
        {
            cur = Path.Combine(cur, part);
            var fi = new FileInfo(cur);
            if ((fi.Exists || Directory.Exists(cur)) && fi.LinkTarget != null) throw new DomainException("path_escape", "Symlinks are not followed", 403);
        }
        return full;
    }
}
