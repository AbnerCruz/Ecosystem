using System.Diagnostics;
using System.Reflection;
using Ecosystem.Sync.Server;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
if (args is ["--child", var set, var sync, var authz, var marker])
{
    var core = typeof(BackupSet).GetMethod("RestoreCore", BindingFlags.Static | BindingFlags.NonPublic)!;
    Action<string, string> publish = (staged, target) =>
    {
        if (target == sync)
        {
            File.WriteAllText(marker, "before second rename");
            Thread.Sleep(Timeout.Infinite);
        }
        File.Move(staged, target, overwrite: false);
    };
    core.Invoke(null, [set, sync, authz, null, publish]);
    return;
}
var root = Directory.CreateTempSubdirectory("eco-p13-crash-").FullName;
var sourceSync = Path.Combine(root, "source-sync.db");
using (var source = new SyncStore(sourceSync, 1024)) {}
var sourceAuthz = Path.Combine(root, "source-authz.db");
new SqliteAuthorization(sourceAuthz).RevokeSession("synthetic-session");
var backup = Path.Combine(root, "backup");
BackupSet.Create(sourceSync, sourceAuthz, backup);
var targetDir = Directory.CreateDirectory(Path.Combine(root, "target")).FullName;
var targetSync = Path.Combine(targetDir, "sync.db");
var targetAuthz = Path.Combine(targetDir, "authz.db");
var checkpoint = Path.Combine(root, "checkpoint");
var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
if (string.Equals(Path.GetFileNameWithoutExtension(start.FileName), "dotnet", StringComparison.OrdinalIgnoreCase))
    start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
foreach (var arg in new[] { "--child", backup, targetSync, targetAuthz, checkpoint }) start.ArgumentList.Add(arg);
using var child = Process.Start(start)!;
try
{
    var deadline = Stopwatch.StartNew();
    while (!File.Exists(checkpoint) && !child.HasExited && deadline.Elapsed < TimeSpan.FromSeconds(10))
        Thread.Sleep(10);
    Check(File.Exists(checkpoint) && !child.HasExited, "child did not reach checkpoint");
    Check(File.Exists(targetAuthz) && !File.Exists(targetSync), "expected partial publication");
}
finally
{
    if (!child.HasExited) child.Kill(entireProcessTree: true);
    child.WaitForExit();
}
Check(child.ExitCode != 0, "child exited normally");
Check(File.Exists(targetAuthz) && !File.Exists(targetSync), "partial authorization did not survive kill");
var partial = Directory.GetFiles(targetDir);
Check(partial.Length == 2, "expected authz and staged sync");
var before = File.ReadAllBytes(targetAuthz);
var code = BackupCommand.Run(targetSync, targetAuthz, ["restore", backup], TextWriter.Null, TextWriter.Null);
Check(code == 1 && before.SequenceEqual(File.ReadAllBytes(targetAuthz)) && !File.Exists(targetSync), "retry should fail closed");
var quarantine = Directory.CreateDirectory(Path.Combine(root, "quarantine")).FullName;
foreach (var path in partial) File.Move(path, Path.Combine(quarantine, Path.GetFileName(path)));
Check(BackupSet.Verify(backup).Count == 0, "backup changed");
Check(BackupCommand.Run(targetSync, targetAuthz, ["restore", backup], TextWriter.Null, TextWriter.Null) == 0, "quarantine retry failed");
Check(File.Exists(targetSync) && new SqliteAuthorization(targetAuthz).IsRevoked("subject", "synthetic-session", null), "recovery lost authz");
Console.WriteLine("PASS: interrupted worker, partial state, closed retry, offline quarantine, restored pair and revocation.");
