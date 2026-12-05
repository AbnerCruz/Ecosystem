using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Lunet;
using Lunet.Core;
using Lunet.Input;
using Lunet.Runtime;
using Lunet.Server;

// Verificador neutro de QA (adendo #1093). Contrato: entrada = ZIP de jogo Lunet; saída = relatório JSON; código de saída 0 só se passou.
// Uso: dotnet run --project tests/integration/lunet-zip-verifier -- <jogo.zip> <saida.json>
// Contrato do corredor dado na ordem: segurar a metade direita (passa pela saída com 2 cristais → deve continuar bloqueada; pega o
// cristal 3), depois segurar a metade esquerda de volta à saída (3 cristais → vitória).
// Limites (declarados no relatório): roda com HeadlessGraphicsBackend, sem GPU (não prova Vulkan nem aparelho); o resultado é
// observado pelo log do jogo. Para não confiar só nas palavras do log, exige ordem causal (bloqueio com < 3 cristais, vitória
// depois do 3º) e uma rodada-base SEM toque, que não pode coletar cristal nem vencer.
if (args.Length != 2) { Console.Error.WriteLine("uso: <jogo.zip> <saida.json>"); return 2; }
var zipPath = Path.GetFullPath(args[0]); var outPath = args[1];
var report = new Dictionary<string, object?>
{
    ["zip"] = Path.GetFileName(zipPath),
    ["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zipPath))).ToLowerInvariant(),
    ["lunet_version"] = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LUNET_VERSION")).Trim(),
    ["backend"] = "HeadlessGraphicsBackend (sem GPU; não prova Vulkan nem aparelho)",
    ["observacao"] = "log do jogo + ordem causal + rodada-base sem toque",
};
var ok = false;
try
{
    using (var z = ZipFile.OpenRead(zipPath))
    {
        var names = z.Entries.Select(e => e.FullName).ToList();
        report["zip_entries"] = names;
        if (!names.Contains("lunet.json")) throw new Exception("lunet.json não está na raiz do ZIP");
    }
    var withInput = Play(zipPath, true, report);
    var baseline = Play(zipPath, false, null);
    report["log"] = withInput.Logs.Take(400).ToList();
    report["log_sem_toque"] = baseline.Logs.Take(100).ToList();

    var l = withInput.Logs.Select(s => s.ToLowerInvariant()).ToList();
    int CrystalsBefore(int idx) => l.Take(idx).Count(s => s.Contains("cristal"));
    var firstBlock = l.FindIndex(s => s.Contains("bloquead"));
    var firstWin = l.FindIndex(s => s.Contains("vit"));
    var blockedWithTwo = firstBlock >= 0 && firstBlock < withInput.PhaseBoundary && CrystalsBefore(firstBlock) < 3;
    var wonAfterThree = firstWin >= withInput.PhaseBoundary && CrystalsBefore(firstWin) >= 3;
    var wonEarly = firstWin >= 0 && firstWin < withInput.PhaseBoundary;
    var b = baseline.Logs.Select(s => s.ToLowerInvariant()).ToList();
    var baselineClean = !b.Any(s => s.Contains("cristal") || s.Contains("vit"));

    report["exit_blocked_with_two"] = blockedWithTwo;
    report["victory_after_third_crystal"] = wonAfterThree;
    report["victory_before_three"] = wonEarly;
    report["baseline_without_touch_clean"] = baselineClean;
    ok = blockedWithTwo && wonAfterThree && !wonEarly && baselineClean;
}
catch (Exception ex) { report["error"] = ex.Message; }
report["passed"] = ok;
File.WriteAllText(outPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine((ok ? "PASSOU" : "FALHOU") + " " + outPath);
return ok ? 0 : 1;

static Run Play(string zipPath, bool touch, Dictionary<string, object?>? report)
{
    var root = Directory.CreateTempSubdirectory("lunet-verif-").FullName;
    try
    {
        string importedName;
        using (var s = File.OpenRead(zipPath))
        {
            var project = new ProjectStore(root).ImportZip(s);
            importedName = project.Manifest.Name;
            if (report != null) { report["imported_as"] = importedName; report["entry_point"] = project.Manifest.EntryPoint; }
        }
        var dir = Path.Combine(root, importedName);
        var result = ServerHost.Compile(dir, out _);
        if (report != null) { report["compiled"] = result.Success; report["diagnostics"] = result.Diagnostics.Select(d => d.ToString()).Take(20).ToList(); }
        if (!result.Success) throw new Exception("compilation failed");
        var logs = new List<string>();
        using var runner = HeadlessGameRunner.Load(result.Assembly!, result.Symbols, Path.Combine(dir, "Content"), Path.Combine(root, "saves"));
        runner.Game.Log.Written += (level, m) => logs.Add($"[{level}] {m}");
        if (!runner.Start()) throw new Exception("start failed: " + runner.Host.Fault);
        var w = runner.Game.Configuration.VirtualWidth; var h = runner.Game.Configuration.VirtualHeight;
        if (report != null) report["virtual_size"] = $"{w}x{h}";
        runner.Advance(1.0);
        void Hold(float x, double seconds)
        {
            var p = new Vector2(x, h * 0.5f);
            if (touch) { runner.Host.SetSurfaceTouches([new TouchPoint(1, TouchPhase.Pressed, p)]); }
            runner.Advance(1 / 60.0);
            for (var t = 0.0; t < seconds && !runner.Host.IsFaulted; t += 1 / 60.0)
            {
                if (touch) runner.Host.SetSurfaceTouches([new TouchPoint(1, TouchPhase.Moved, p)]);
                runner.Advance(1 / 60.0);
            }
            if (touch) runner.Host.SetSurfaceTouches([new TouchPoint(1, TouchPhase.Released, p)]);
            runner.Advance(1 / 60.0);
            runner.Host.SetSurfaceTouches([]); runner.Advance(0.5);
        }
        Hold(w * 0.9f, 40);
        var boundary = logs.Count;
        Hold(w * 0.1f, 40);
        if (runner.Host.IsFaulted) throw new Exception("game faulted: " + runner.Host.Fault);
        return new Run(logs, boundary);
    }
    finally { try { Directory.Delete(root, true); } catch { } }
}

sealed record Run(List<string> Logs, int PhaseBoundary);
