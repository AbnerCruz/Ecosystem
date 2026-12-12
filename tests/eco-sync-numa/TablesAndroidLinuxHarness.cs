using System.Text.Json.Nodes;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Laboratório das tabelas Android → Linux (#1107/#1109; opt-in, só com <c>ECO_TABLES_LAB_DIR</c>): sobe um eco-sync descartável real
/// (Kestrel + SQLite, loopback, token de desenvolvimento) e um cliente Linux do Numa (motor de tabelas do Numa, diário e réplica próprios) que
/// cria a tabela sintética com referência e números. Atende arquivos de controle do roteiro do emulador: <c>server-down</c>/<c>server-up</c>
/// (queda e volta do MESMO banco) e <c>check</c> (o cliente Linux puxa e escreve <c>check.json</c>: linhas, referências, total de horas e
/// quantas transações no servidor trazem a linha procurada). Não toca o app; o app é dirigido pela tela do emulador.
/// </summary>
public sealed class TablesAndroidLinuxHarness
{
    public const string Space = "space-a";

    [Fact]
    public async Task Lab_TablesServerAndLinuxClient_UntilStopFile()
    {
        var dir = Environment.GetEnvironmentVariable("ECO_TABLES_LAB_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestHost.StartAsync();
        string F(string n) => Path.Combine(dir, n);
        bool Take(string n) { if (!File.Exists(F(n))) return false; File.Delete(F(n)); return true; }
        void Done(string n, string text = "1") => File.WriteAllText(F(n), text);

        using var http = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
        var net = new HttpSyncAuthority(http, Space, () => TestHost.TokenA);
        using var linux = SyncedTypedDataStore.Open(Directory.CreateDirectory(F("linux")).FullName);
        linux.Commit([DataOp.CreateType(new TypeDef("Equipe", 1, [new FieldDef("Nome", FieldKind.Text, Required: true)]))]);
        linux.Commit([DataOp.CreateType(new TypeDef("Pessoa", 1, [new FieldDef("Nome", FieldKind.Text, Required: true),
            new FieldDef("Equipe", FieldKind.Reference, RefType: "Equipe"), new FieldDef("Horas", FieldKind.Number)]))]);
        linux.Commit([DataOp.Insert("Equipe", new Dictionary<string, object?> { ["Nome"] = "Azul" }, id: "eq-azul"),
                      DataOp.Insert("Equipe", new Dictionary<string, object?> { ["Nome"] = "Verde" }, id: "eq-verde")]);
        var seed = new[] { ("Ana", "eq-azul", 3.0), ("Bruno", "eq-verde", 5.0), ("Carla", "eq-azul", 2.5), ("Davi", "eq-verde", 4.0) };
        foreach (var (nome, eq, horas) in seed)
            linux.Commit([DataOp.Insert("Pessoa", new Dictionary<string, object?> { ["Nome"] = nome, ["Equipe"] = eq, ["Horas"] = horas }, id: "p-" + nome.ToLowerInvariant())]);
        var first = linux.Sync(net, Space);
        File.WriteAllText(F("info.json"), new JsonObject
        {
            ["sync_url"] = host.BaseAddress.ToString(), ["port"] = host.Port, ["sync_space"] = Space, ["sync_token"] = TestHost.TokenA,
            ["seed_pushed"] = first.Pushed, ["seed_error"] = first.Error, ["seed_rows"] = seed.Length, ["seed_hours"] = seed.Sum(s => s.Item3)
        }.ToJsonString());
        Done("ready");

        var until = DateTime.UtcNow.AddMinutes(30);
        while (!File.Exists(F("stop")) && DateTime.UtcNow < until && !ct.IsCancellationRequested)
        {
            if (Take("server-down")) { await host.StopAsync(); Done("server-down-done"); }
            if (Take("server-up")) { await host.RestartAsync(); Done("server-up-done"); }
            if (Take("check"))
            {
                var wanted = File.Exists(F("wanted.txt")) ? File.ReadAllText(F("wanted.txt")).Trim() : "";
                // while the server is down the sync says so in its error and the raw read fails: the check still answers
                string? syncError = null; int? pulled = null, rejected = null;
                try { var r = linux.Sync(net, Space); syncError = r.Error; pulled = r.Pulled; rejected = r.Rejected; }
                catch (Exception e) { syncError = e.GetType().Name; }
                var pessoas = linux.List("Pessoa");
                var equipes = linux.List("Equipe").Select(e => e.Id).ToHashSet();
                int broken = pessoas.Count(p => p.Values.GetValueOrDefault("Equipe") is JsonValue v && v.TryGetValue<string>(out var id) && !equipes.Contains(id));
                double hours = pessoas.Sum(p => p.Values.GetValueOrDefault("Horas") is JsonValue v && v.TryGetValue<double>(out var h) ? h : 0);
                var row = pessoas.FirstOrDefault(p => p.Values.GetValueOrDefault("Nome")?.GetValue<string>() == wanted);
                string? rowTeam = row?.Values.GetValueOrDefault("Equipe") is JsonValue tv && tv.TryGetValue<string>(out var t) ? t : null;
                // every transaction on the server, read raw: how many carry the wanted row
                int? txs = 0, withRow = 0; string? cursor = null, serverError = null;
                try
                {
                    while (true)
                    {
                        var page = net.PullRecords(SyncedTypedDataStore.RecordType, cursor, 200);
                        foreach (var d in page.Deltas.Where(d => !d.Deleted)) { txs++; if (wanted.Length > 0 && d.Body is { } b && b.Contains(wanted)) withRow++; }
                        cursor = page.NextCursor;
                        if (!page.HasMore) break;
                    }
                }
                catch (Exception e) { txs = null; withRow = null; serverError = e.GetType().Name; }
                Done("check.json", new JsonObject
                {
                    ["error"] = syncError, ["pulled"] = pulled, ["rejected"] = rejected, ["notices"] = linux.Notices.Count,
                    ["pessoas"] = pessoas.Count, ["equipes"] = equipes.Count, ["broken_refs"] = broken, ["hours"] = hours,
                    ["wanted"] = wanted, ["wanted_found"] = row is not null, ["wanted_team"] = rowTeam,
                    ["wanted_hours"] = row?.Values.GetValueOrDefault("Horas")?.DeepClone(), ["server_txs"] = txs, ["server_txs_with_wanted"] = withRow, ["server_error"] = serverError
                }.ToJsonString());
            }
            await Task.Delay(300, CancellationToken.None);
        }
    }
}
