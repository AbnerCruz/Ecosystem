using Avalonia.Controls;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>
/// NUM-R11 through the real app: the synthetic beta 70 vault is opened by MainView over FolderVaultStorage (not replicated
/// from Core types), the notes' record is flushed by the real SaveNotesRecordAsync path, and the guards of that path
/// (protected vault, interrupted operation, record of a newer version) are asserted on a real folder. Automated
/// headless evidence only: nothing here is a validation on the device (NN-017).
/// </summary>
public sealed partial class HeadlessUiTests
{
    private static readonly string[] Beta70Notes = ["Alfa.md", "Antiga.md", "Beta.md", "ComBom.md", "Pasta/Gama.md", "Sem registro no mapa.md"];

    private sealed record Beta70Run(MainView View, Window Window, FolderVaultStorage Storage);

    private static Beta70Run OpenBeta70(string dir, string vault, string app)
    {
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, app, "sel.json"));
        var view = new MainView(storage);
        var window = new Window { Width = 1280, Height = 760, Content = view };
        window.Show();
        return new Beta70Run(view, window, storage);
    }

    /// <summary>Until the scheduler of the notes' record has nothing pending nor running (it may never have had to write).</summary>
    private static async Task UntilNotesRecordQuiet(MainView v)
    {
        for (int i = 0; i < 300 && (v.NotesSave!.HasPending || v.NotesSave.IsBusy); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.False(v.NotesSave!.HasPending);
        Assert.NotEqual("error", v.NotesSave.State);
    }

    private static string Beta70Projection(MainView v) => string.Join("\n",
        v.Library!.Store.List().OrderBy(d => d.Path, StringComparer.Ordinal).Select(d => $"{d.Path}|{d.Id}|{d.Created}|{d.Modified}|{d.Content.GetHashCode()}")
            .Concat(v.Library.Folders.Select(f => "folder:" + f)));

    private static async Task<T> WithBeta70Vault<T>(Func<string, string, Task<T>> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-beta70-ui-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        Beta70VaultFixture.Build(vault);
        var previous = UrbeApp.LocalStatePath;
        UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
        try { return await body(dir, vault); }
        finally
        {
            UrbeApp.LocalStatePath = previous;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task Beta70Vault_OpensThroughMainViewWritesOnlyItsRecordAndReopensIdentically() =>
        Assert.True(await Session.Dispatch<bool>(async () => await WithBeta70Vault(async (dir, vault) =>
        {
            var before = Beta70VaultFixture.HashAll(vault);

            var first = OpenBeta70(dir, vault, "app1");
            await first.View.OpenVaultAsync();
            await Settle(first.Window, first.View);
            Assert.Equal(Beta70Notes, first.View.Library!.Store.List().Select(d => d.Path).Order(StringComparer.Ordinal).ToArray());
            Assert.Equal(["Anexos", "Pasta", "Vazia"], first.View.Library.Folders.Order(StringComparer.Ordinal).ToArray());
            var docs = first.View.Documents!;
            Assert.Equal((Beta70VaultFixture.IdAlfa, "2026-09-01", "2026-09-02"), (docs.Get("Alfa.md")!.Id, docs.Get("Alfa.md")!.Created, docs.Get("Alfa.md")!.Modified));
            Assert.Equal((Beta70VaultFixture.IdBeta, "2026-09-03", "2026-09-04"), (docs.Get("Beta.md")!.Id, docs.Get("Beta.md")!.Created, docs.Get("Beta.md")!.Modified));
            Assert.Equal((Beta70VaultFixture.IdGama, "2026-09-05", "2026-09-06"), (docs.Get("Pasta/Gama.md")!.Id, docs.Get("Pasta/Gama.md")!.Created, docs.Get("Pasta/Gama.md")!.Modified));
            var ids = docs.List().Select(d => d.Id).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());

            // the first save of a vault with no notas.json writes the record, through the real SaveNotesRecordAsync
            Assert.NotNull(first.View.NotesSave);
            await UntilNotesSaved(first.View);
            Assert.True(File.Exists(Path.Combine(vault, ".urbe", "notas.json")));
            var projection = Beta70Projection(first.View);
            first.Window.Close();

            // a new app on the same folder: the same ids, dates and folders now from the record
            var second = OpenBeta70(dir, vault, "app2");
            await second.View.OpenVaultAsync();
            await Settle(second.Window, second.View);
            Assert.Equal(projection, Beta70Projection(second.View));
            Assert.Equal(Beta70VaultFixture.IdAlfa, second.View.Documents!.Get("Alfa.md")!.Id);
            await UntilNotesRecordQuiet(second.View);
            var recordBytes = File.ReadAllBytes(Path.Combine(vault, ".urbe", "notas.json"));
            second.Window.Close();

            var third = OpenBeta70(dir, vault, "app3");
            await third.View.OpenVaultAsync();
            await Settle(third.Window, third.View);
            Assert.Equal(projection, Beta70Projection(third.View));
            await UntilNotesRecordQuiet(third.View);
            Assert.Equal(recordBytes, File.ReadAllBytes(Path.Combine(vault, ".urbe", "notas.json")));
            third.Window.Close();

            // the city files and every other file of the beta are byte for byte what it left; only the record (and the
            // identity derived from it) may differ, and nothing the beta did not have appears outside .urbe/
            var after = Beta70VaultFixture.HashAll(vault);
            Assert.Equal(before[".urbe/mapa.json"], after[".urbe/mapa.json"]);
            Assert.Equal(before[".urbe/mundo.json"], after[".urbe/mundo.json"]);
            Assert.Equal(Beta70VaultFixture.Mapa, File.ReadAllText(Path.Combine(vault, ".urbe", "mapa.json")));
            foreach (var (path, hash) in before)
            {
                if (path is ".urbe/notas.json" or ".urbe/identity.json") continue;
                Assert.True(after.TryGetValue(path, out var now), "sumiu: " + path);
                Assert.True(hash == now, "mudou: " + path);
            }
            Assert.All(after.Keys.Except(before.Keys), p => Assert.StartsWith(".urbe/", p, StringComparison.Ordinal));
            return true;
        }), CancellationToken.None));

    [Fact]
    public async Task Beta70Vault_ARecordOfANewerVersionIsNeverOverwritten() =>
        Assert.True(await Session.Dispatch<bool>(async () => await WithBeta70Vault(async (dir, vault) =>
        {
            const string future = "{\"versao\":99,\"notas\":{\"Alfa.md\":{\"id\":\"doc_futuro\",\"criado\":\"2030-01-01\",\"modificado\":\"2030-01-02\"}},\"campoNovo\":[1,2,3]}";
            File.WriteAllText(Path.Combine(vault, ".urbe", "notas.json"), future);
            var before = Beta70VaultFixture.HashAll(vault);

            var run = OpenBeta70(dir, vault, "app");
            await run.View.OpenVaultAsync();
            await Settle(run.Window, run.View);
            Assert.Equal(Beta70Notes.Length, run.View.Library!.Store.List().Count);
            Assert.Null(run.View.NotesSave);   // _notesReadOnly: no scheduler is started
            // the app keeps working on the notes (a new one), and the record is still not written
            var create = run.View.CreateNoteAsync("", "Nova");
            Dispatcher.UIThread.RunJobs();
            await create;
            await Task.Delay(300);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(future, File.ReadAllText(Path.Combine(vault, ".urbe", "notas.json")));
            // and the storage itself refuses it, even asked directly
            await Assert.ThrowsAsync<InvalidOperationException>(() => run.Storage.SaveNotesRecordAsync(run.View.Library.Serialize(), CancellationToken.None));
            run.Window.Close();

            var after = Beta70VaultFixture.HashAll(vault);
            foreach (var (path, hash) in before) Assert.True(after.TryGetValue(path, out var now) && hash == now, "mudou: " + path);
            return true;
        }), CancellationToken.None));

    [Fact]
    public async Task Beta70Vault_AProtectedReadOnlyVaultWritesNothing() =>
        Assert.True(await Session.Dispatch<bool>(async () => await WithBeta70Vault(async (dir, vault) =>
        {
            File.WriteAllText(Path.Combine(vault, ".urbe", "vault.json"), "{\"formatVersion\":99}");
            var before = Beta70VaultFixture.HashAll(vault);
            var probe = new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "probe", "sel.json"));
            Assert.True((await probe.PickAsync(CancellationToken.None))!.IsReadOnly);

            var run = OpenBeta70(dir, vault, "app");
            await run.View.OpenVaultAsync();
            await Settle(run.Window, run.View);
            Assert.NotEmpty(run.View.Library!.Store.List());   // still readable
            Assert.Null(run.View.NotesSave);
            await Task.Delay(300);
            Dispatcher.UIThread.RunJobs();
            await Assert.ThrowsAsync<InvalidOperationException>(() => run.Storage.SaveNotesRecordAsync(run.View.Library.Serialize(), CancellationToken.None));
            run.Window.Close();

            Assert.Equal(before, Beta70VaultFixture.HashAll(vault));
            return true;
        }), CancellationToken.None));

    [Fact]
    public async Task Beta70Vault_AVaultRecoveredFromTheJournalWritesNoNotesRecord() =>
        Assert.True(await Session.Dispatch<bool>(async () => await WithBeta70Vault(async (dir, vault) =>
        {
            File.WriteAllText(Path.Combine(vault, ".urbe", "journal.v2.json"),
                "{\"version\":2,\"documents\":[{\"id\":\"" + Beta70VaultFixture.IdAlfa + "\",\"path\":\"Alfa.md\",\"content\":\"# Alfa do diário\\n\"}]}");
            var before = Beta70VaultFixture.HashAll(vault);
            var probe = new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "probe", "sel.json"));
            Assert.True((await probe.PickAsync(CancellationToken.None))!.RecoveredFromJournal);

            var run = OpenBeta70(dir, vault, "app");
            await run.View.OpenVaultAsync();
            await Settle(run.Window, run.View);
            Assert.Null(run.View.NotesSave);
            await Task.Delay(300);
            Dispatcher.UIThread.RunJobs();
            await Assert.ThrowsAsync<InvalidOperationException>(() => run.Storage.SaveNotesRecordAsync(run.View.Library!.Serialize(), CancellationToken.None));
            run.Window.Close();

            Assert.Equal(before, Beta70VaultFixture.HashAll(vault));
            return true;
        }), CancellationToken.None));
}
