using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Lunet;
using Lunet.Core;
using Lunet.Input;
using Lunet.Runtime;
using Lunet.Server;

// Usage: Verificador <jogo.zip> <saida.json>
// Plays the corridor contract stated in the order: hold the right half (passes the exit with 2 crystals → must stay blocked;
// takes crystal 3), then hold the left half back to the exit (3 crystals → victory). Pass/fail comes only from the game's log.
var zipPath = Path.GetFullPath(args[0]); var outPath = args[1];
var report = new Dictionary<string, object?>
{
    ["zip"] = zipPath, ["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zipPath))).ToLowerInvariant(),
    ["lunet_version"] = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LUNET_VERSION")).Trim(),
    ["backend"] = "HeadlessGraphicsBackend (sem GPU; não prova Vulkan nem aparelho)",
};
var logs = new List<string>(); var ok = false;
try
{
    var root = Directory.CreateTempSubdirectory("lunet-verif-").FullName;
    string importedName;
    using (var s = File.OpenRead(zipPath)) { var project = new ProjectStore(root).ImportZip(s); importedName = project.Manifest.Name; report["imported_as"] = importedName; report["entry_point"] = project.Manifest.EntryPoint; }
    var dir = Path.Combine(root, importedName);
    var result = ServerHost.Compile(dir, out var proj);
    report["compiled"] = result.Success; report["diagnostics"] = result.Diagnostics.Select(d => d.ToString()).Take(20).ToList();
    if (!result.Success) throw new Exception("compilation failed");
    using var runner = HeadlessGameRunner.Load(result.Assembly!, result.Symbols, Path.Combine(dir, "Content"), Path.Combine(root, "saves"));
    runner.Game.Log.Written += (level, m) => logs.Add($"[{level}] {m}");
    if (!runner.Start()) throw new Exception("start failed: " + runner.Host.Fault);
    var w = runner.Game.Configuration.VirtualWidth; var h = runner.Game.Configuration.VirtualHeight;
    report["virtual_size"] = $"{w}x{h}";
    runner.Advance(1.0);
    void Hold(float x, double seconds, string phase)
    {
        logs.Add($"--- verificador: {phase} ({seconds:0}s) ---");
        var p = new Vector2(x, h * 0.5f);
        runner.Host.SetSurfaceTouches([new TouchPoint(1, TouchPhase.Pressed, p)]); runner.Advance(1 / 60.0);
        for (var t = 0.0; t < seconds && !runner.Host.IsFaulted; t += 1 / 60.0) { runner.Host.SetSurfaceTouches([new TouchPoint(1, TouchPhase.Moved, p)]); runner.Advance(1 / 60.0); }
        runner.Host.SetSurfaceTouches([new TouchPoint(1, TouchPhase.Released, p)]); runner.Advance(1 / 60.0);
        runner.Host.SetSurfaceTouches([]); runner.Advance(0.5);
    }
    Hold(w * 0.9f, 40, "segurando à direita");
    var beforeBack = logs.Count;
    Hold(w * 0.1f, 40, "segurando à esquerda");
    if (runner.Host.IsFaulted) throw new Exception("game faulted: " + runner.Host.Fault);
    var text = logs.Select(l => l.ToLowerInvariant()).ToList();
    bool Has(int from, int to, string s) => text.Skip(from).Take(to - from).Any(l => l.Contains(s));
    var blocked = Has(0, beforeBack, "bloquead"); var won = Has(beforeBack, text.Count, "vit");
    var wonEarly = Has(0, beforeBack, "vit");
    report["exit_blocked_with_two"] = blocked; report["victory_with_three"] = won; report["victory_before_three"] = wonEarly;
    ok = blocked && won && !wonEarly;
}
catch (Exception ex) { report["error"] = ex.Message; }
report["log"] = logs.Take(400).ToList(); report["passed"] = ok;
File.WriteAllText(outPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine((ok ? "PASSOU" : "FALHOU") + " " + outPath);
return ok ? 0 : 1;
