using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Urbe.Client;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Laboratório da Prova C pelo aplicativo (opt-in, só com <c>ECO_PROVAC_DIR</c>): sobe um eco-sync descartável (Kestrel + SQLite, loopback,
/// token de desenvolvimento) e atende arquivos de controle para o operador do laboratório: <c>backup</c> (API de backup online do SQLite),
/// <c>restore</c> (runbook: parar, copiar o backup sobre o banco, apagar -wal/-shm, subir), <c>server-down</c>/<c>server-up</c> (queda e
/// volta do MESMO banco, o controle de reconexão normal) e <c>other-profile</c> (um outro perfil, com motor e diário próprios do Numa, grava 3 notas
/// sintéticas no espaço). Este código NÃO toca o vault nem o cliente do app e NÃO muda o contrato ou o servidor; o app é dirigido por X11.
/// </summary>
[Collection("mai-process")]
public sealed class ProvaCHarness
{
    private sealed class MemoryVault : ISyncVault
    {
        private readonly Dictionary<string, SyncLocalNote> _notes = [];
        public SyncLocalNote? Find(string noteId) => _notes.GetValueOrDefault(noteId);
        public void Put(SyncLocalNote note) => _notes[note.NoteId] = note;
        public void Remove(string noteId) => _notes.Remove(noteId);
    }

    [Fact]
    public async Task Lab_DisposableEcoSync_UntilStopFile()
    {
        var dir = Environment.GetEnvironmentVariable("ECO_PROVAC_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestHost.StartAsync();
        var backup = Path.Combine(dir, "backup.db");
        File.WriteAllText(Path.Combine(dir, "info.json"), new JsonObject { ["sync_url"] = host.BaseAddress.ToString(), ["sync_space"] = "space-a", ["sync_token"] = TestHost.TokenA }.ToJsonString());
        File.WriteAllText(Path.Combine(dir, "ready"), "1");
        string F(string n) => Path.Combine(dir, n);
        bool Take(string n) { if (!File.Exists(F(n))) return false; File.Delete(F(n)); return true; }
        void Done(string n) => File.WriteAllText(F(n), "1");
        var until = DateTime.UtcNow.AddMinutes(90);
        while (!File.Exists(F("stop")) && DateTime.UtcNow < until && !ct.IsCancellationRequested)
        {
            if (Take("backup"))
            {
                using var src = new SqliteConnection($"Data Source={host.DbPath};Mode=ReadOnly;Pooling=False");
                using var dst = new SqliteConnection($"Data Source={backup};Pooling=False");
                src.Open(); dst.Open(); src.BackupDatabase(dst);
                Done("backup-done");
            }
            if (Take("restore"))
            {
                await host.RestartWithAsync(db =>
                {
                    File.Copy(backup, db, overwrite: true);
                    foreach (var ext in new[] { "-wal", "-shm" }) if (File.Exists(db + ext)) File.Delete(db + ext);   // runbook step
                });
                Done("restore-done");
            }
            if (Take("server-down")) { await host.StopAsync(); Done("server-down-done"); }
            if (Take("server-up")) { await host.RestartAsync(); Done("server-up-done"); }
            if (Take("other-profile"))
            {
                // another profile (own replica, own journal) writes 3 synthetic notes into the same space, with the real Numa sync engine
                var bStorage = new FolderAssistantStorage(Directory.CreateDirectory(F("journal-b")).FullName);
                var bVault = new MemoryVault();
                using var bHttp = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
                var b = new SyncEngine(bStorage, bVault, new HttpSyncAuthority(bHttp, "space-a", () => TestHost.TokenA));
                foreach (var (id, path, text) in new[] { ("doc_b1", "DeB1.md", "b um"), ("doc_b2", "DeB2.md", "b dois"), ("doc_b3", "DeB3.md", "b tres") })
                { bVault.Put(new SyncLocalNote(id, path, text)); b.RecordEdit(id, path, text); }
                var pushed = b.PushPending();
                File.WriteAllText(F("other-profile-done"), pushed.Accepted.ToString());
            }
            await Task.Delay(300, CancellationToken.None);
        }
    }
}
