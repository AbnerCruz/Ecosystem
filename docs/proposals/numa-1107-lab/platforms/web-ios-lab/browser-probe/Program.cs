// Sonda descartavel (lab web-ios-lab, DEC-0075 pendente): nao e cabeca de produto.
// Sem ?seed=1: sobe o Urbe.Client sem armazenamento (baseline).
// Com ?seed=1: planta um vault minimo no sistema de arquivos VIRTUAL do Emscripten (memoria, some no reload)
// e usa o FolderVaultStorage existente, para medir o que o Core/Client fazem sobre System.IO em WASM.
using Avalonia;
using Avalonia.Browser;
using Urbe.Client;

internal static class P
{
    private static async Task Main(string[] args)
    {
        if (args.Any(a => a.Contains("seed=1", StringComparison.Ordinal)))
        {
            // Semeia apenas se a camada de persistencia (?persist=1, main.js) nao restaurou nada.
            if (!File.Exists("/vault/Bem-vindo.md"))
            {
            Directory.CreateDirectory("/vault/Estudo");
            File.WriteAllText("/vault/Bem-vindo.md", "# Bem-vindo\n\nTexto com [[Calculo]] e uma lista:\n\n- item um\n- item dois\n");
            File.WriteAllText("/vault/Estudo/Calculo.md", "# Calculo\n\nA derivada de $x^2$ e $2x$.\n");
            }
            Console.WriteLine("PROBE-SEEDED-OR-RESTORED");
            if (args.Any(a => a.Contains("dump=1", StringComparison.Ordinal)))
                foreach (var f in Directory.GetFiles("/vault", "*.md", SearchOption.AllDirectories).OrderBy(x => x))
                    Console.WriteLine("PROBE-DUMP " + f + " :: " + File.ReadAllText(f).Replace("\n", "\\n"));
            Directory.CreateDirectory("/home/sel");
            File.WriteAllText("/home/sel/native-vault.json", "{\"Folder\":\"/vault\"}");
            UrbeApp.VaultStorageFactory = () => new FolderVaultStorage(_ => Task.FromResult<string?>("/vault"), "/home/sel/native-vault.json");
            try
            {
                var probe = new FolderVaultStorage(_ => Task.FromResult<string?>("/vault"), "/home/sel/native-vault.json");
                var snap = await probe.RestoreAsync();
                Console.WriteLine("PROBE-RESTORE: snapshot=" + (snap is null ? "null" : "ok docs=" + snap.Documents.Count));
            }
            catch (Exception ex) { Console.WriteLine("PROBE-RESTORE-FAIL: " + ex.GetType().FullName + ": " + ex.Message); }
        }
        CrashLog.Reported += e => Console.WriteLine("PROBE-CRASH: " + e.GetType().FullName + ": " + e.Message + " @ " + (e.StackTrace ?? "").Split('\n').FirstOrDefault());
        await BuildAvaloniaApp().StartBrowserAppAsync("out");
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<UrbeApp>();
}
