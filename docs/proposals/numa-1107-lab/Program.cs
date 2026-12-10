// Isolated proofs NUM-R21 / NUM-R23 / NUM-R24 against the REAL Urbe.Core / Urbe.Client code.
// No product code is modified. A temp vault per scenario. "Session" replays what MainView does (open / rename / delete /
// persist) using only the public Core/Client APIs; the replay is documented in README.md (limit L-REPLAY).
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Urbe.Client;
using Urbe.Core;

var root = Path.Combine(args.Length > 0 ? args[0] : Path.GetTempPath(), "numa-1107-lab-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(root);
int pass = 0, fail = 0, probe = 0;
void Check(string id, string name, bool ok, string detail = "")
{
    if (ok) pass++; else fail++;
    Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {id} {name}" + (detail.Length > 0 ? "\n       " + detail.Replace("\n", "\n       ") : ""));
}
void Probe(string id, string name, string observed) { probe++; Console.WriteLine($"[PROBE] {id} {name}\n       " + observed.Replace("\n", "\n       ")); }

Console.WriteLine($"root={root} os={Environment.OSVersion} runtime={Environment.Version}");
Console.WriteLine($"filesystem case-sensitive probe: {CaseSensitive(root)}");

static bool CaseSensitive(string dir)
{
    var a = Path.Combine(dir, "CaseProbe"); var b = Path.Combine(dir, "caseprobe");
    File.WriteAllText(a, "x"); var sensitive = !File.Exists(b); File.Delete(a); return sensitive;
}
static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
static string ShaFile(string p) => Sha(File.ReadAllBytes(p));
static byte[] Utf8(string s) => new UTF8Encoding(false).GetBytes(s);
static string[] RelFiles(string dir, bool includeBackup = false) => Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
    .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/'))
    .Where(f => includeBackup || !f.StartsWith(".urbe/backup/", StringComparison.Ordinal)).OrderBy(f => f, StringComparer.Ordinal).ToArray();
static Dictionary<string, string> Hashes(string dir, IEnumerable<string>? skip = null)
{
    var s = new HashSet<string>(skip ?? [], StringComparer.Ordinal);
    return RelFiles(dir).Where(f => !s.Contains(f)).ToDictionary(f => f, f => ShaFile(Path.Combine(dir, f)), StringComparer.Ordinal);
}
static string Fold(string s) => new string(s.Normalize(NormalizationForm.FormD).Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();

// Legacy 1.8.4 city files that must never be rewritten (ADD-0028).
const string MapaJson = "{\"versao\":1,\"notas\":{\"Alpha.md\":{\"id\":\"id-alpha-0001\",\"criado\":\"2026-01-01\",\"modificado\":\"2026-01-02\"},\"Ref.md\":{\"id\":\"id-ref-0002\",\"criado\":\"2026-01-01\",\"modificado\":\"2026-01-02\"}},\"regioes\":[{\"caminho\":\"Pasta\"}]}\n";
const string MundoJson = "{\"seed\":42,\"moradores\":[],\"nota\":\"congelado\"}\n";

string NewVault(string name, bool legacy = true)
{
    var dir = Path.Combine(root, name, "vault"); Directory.CreateDirectory(dir);
    File.WriteAllBytes(Path.Combine(dir, "Alpha.md"), Utf8("# Alpha\n\nTexto da nota Alpha. áéí ñ ç — 日本語\n"));
    File.WriteAllBytes(Path.Combine(dir, "Ref.md"), Utf8("# Ref\n\nWiki: [[Alpha]] e [[Alpha|apelido]] e [[Alpha#seção]].\nMarkdown: [ver](Alpha.md).\nInexistente: [[Fantasma]].\n"));
    if (legacy)
    {
        Directory.CreateDirectory(Path.Combine(dir, ".urbe"));
        File.WriteAllBytes(Path.Combine(dir, ".urbe/mapa.json"), Utf8(MapaJson));
        File.WriteAllBytes(Path.Combine(dir, ".urbe/mundo.json"), Utf8(MundoJson));
    }
    return dir;
}
string LegacyHash(string dir) => dir is null ? "" : string.Join("|", new[] { ".urbe/mapa.json", ".urbe/mundo.json" }.Select(f => f + "=" + (File.Exists(Path.Combine(dir, f)) ? ShaFile(Path.Combine(dir, f)) : "ABSENT")));
var expectedLegacy = Sha(Utf8(MapaJson)) + "/" + Sha(Utf8(MundoJson));
bool LegacyIntact(string dir) => File.Exists(Path.Combine(dir, ".urbe/mapa.json")) && File.Exists(Path.Combine(dir, ".urbe/mundo.json"))
    && ShaFile(Path.Combine(dir, ".urbe/mapa.json")) + "/" + ShaFile(Path.Combine(dir, ".urbe/mundo.json")) == expectedLegacy;

int selN = 0;
async Task<Session> Open(string dir) => await Session.OpenAsync(dir, Path.Combine(root, "sel", (selN++) + ".json"));

try
{
    // ======================================================================== NUM-R21
    Console.WriteLine("\n=== NUM-R21: rename vs edit, delete vs edit, case-only rename ===");

    // ---- R21.1 in-app rename: id stable, bytes identical, links rewritten, notas.json moved, legacy files untouched
    {
        var dir = NewVault("r21-1");
        var s = await Open(dir);
        var idAlpha = s.Lib.Store.Get("Alpha.md")!.Id;
        Check("R21.1a", "first open takes the id from the 1.8.4 map (id-alpha-0001)", idAlpha == "id-alpha-0001", $"id={idAlpha}");
        await s.PersistAsync();
        var alphaHash = ShaFile(Path.Combine(dir, "Alpha.md"));
        await s.RenameAsync("Alpha.md", "Gamma.md");
        Check("R21.1b", "rename: Gamma.md has the exact bytes of Alpha.md, Alpha.md gone",
            File.Exists(Path.Combine(dir, "Gamma.md")) && !File.Exists(Path.Combine(dir, "Alpha.md")) && ShaFile(Path.Combine(dir, "Gamma.md")) == alphaHash);
        Check("R21.1c", "rename: in-memory id unchanged", s.Lib.Store.Get("Gamma.md")?.Id == idAlpha);
        var refText = File.ReadAllText(Path.Combine(dir, "Ref.md"));
        Console.WriteLine("       Ref.md after rename:\n       " + refText.Replace("\n", "\n       "));
        Check("R21.1d", "wiki links [[Alpha]], alias and #section rewritten; Markdown link rewritten",
            refText.Contains("[[Gamma]]") && refText.Contains("[[Gamma|apelido]]") && refText.Contains("[[Gamma#seção]]") && refText.Contains("](Gamma.md)") && !refText.Contains("Alpha"));
        Check("R21.1e", "the unresolved pre-existing [[Fantasma]] link untouched", refText.Contains("[[Fantasma]]"));
        var s2 = await Open(dir);
        Check("R21.1f", "after reopen id of Gamma.md is the same (notas.json)", s2.Lib.Store.Get("Gamma.md")?.Id == idAlpha, "id=" + s2.Lib.Store.Get("Gamma.md")?.Id);
        var notas = File.ReadAllText(Path.Combine(dir, ".urbe/notas.json"));
        Check("R21.1g", "notas.json has no stale Alpha.md key", !notas.Contains("\"Alpha.md\""), notas);
        Check("R21.1h", ".urbe/mapa.json and mundo.json byte-identical after rename+reopen", LegacyIntact(dir));
    }

    // ---- R21.2 external rename while closed: identity reconcile
    {
        var dir = NewVault("r21-2");
        var s = await Open(dir); var id = s.Lib.Store.Get("Alpha.md")!.Id; await s.PersistAsync();
        File.Move(Path.Combine(dir, "Alpha.md"), Path.Combine(dir, "Delta.md"));       // renamed outside the app, same bytes
        var s2 = await Open(dir);
        Check("R21.2a", "external rename (same bytes): id kept via identity.json", s2.Lib.Store.Get("Delta.md")?.Id == id, $"before={id} after={s2.Lib.Store.Get("Delta.md")?.Id}");
        Check("R21.2b", "external rename is announced (identity notice)", s2.Notice is { Length: > 0 } && s2.Notice.Contains("renomead"), "notice=" + s2.Notice);
        var broken = s2.Unresolved("Ref.md");
        Check("R21.2c", "links in Ref.md that now point to nothing are diagnosable (not silent)", broken.Contains("Alpha") , "unresolved=" + string.Join(",", broken));
        var refText = File.ReadAllText(Path.Combine(dir, "Ref.md"));
        Probe("R21.2d", "external rename does not rewrite referrers", "Ref.md still contains [[Alpha]]: " + refText.Contains("[[Alpha]]") + " (referrers are only rewritten by in-app renames)");
        Check("R21.2e", "legacy files intact", LegacyIntact(dir));
    }

    // ---- R21.3 external rename AND edit while closed
    {
        var dir = NewVault("r21-3");
        var s = await Open(dir); var id = s.Lib.Store.Get("Alpha.md")!.Id; await s.PersistAsync();
        File.Move(Path.Combine(dir, "Alpha.md"), Path.Combine(dir, "Epsilon.md"));
        File.AppendAllText(Path.Combine(dir, "Epsilon.md"), "\nLinha nova editada fora do app.\n");
        var s2 = await Open(dir);
        var newId = s2.Lib.Store.Get("Epsilon.md")?.Id;
        // Not asserted either way: this documents behaviour. A new id for an edited+renamed note is an identity loss.
        Probe("R21.3", "rename + edit outside the app while closed", $"id before={id}, id after={newId}, identity-kept={newId == id}, notice={s2.Notice ?? "(none)"}");
        Check("R21.3b", "no text lost: Epsilon.md bytes still contain the original and the external edit",
            File.ReadAllText(Path.Combine(dir, "Epsilon.md")).Contains("Texto da nota Alpha") && File.ReadAllText(Path.Combine(dir, "Epsilon.md")).Contains("Linha nova"));
        // Alpha is a 3-line note: too little text to tell notes apart, so by design no identity is guessed (fix of F1) but it is never silent.
        Check("R21.3c", "tiny note (3 lines) renamed+edited: no id is guessed, and the new id is announced (never silent)", newId != id && s2.Notice is { Length: > 0 } && s2.Notice.Contains("Epsilon.md"), $"before={id} after={newId} notice={s2.Notice ?? "(none)"}");
    }

    // ---- R21.3d/e (fix of F1): realistic notes, rename + edit while closed
    {
        string Body(string tag) => string.Join("\n", Enumerable.Range(1, 12).Select(i => $"{tag} linha {i} com texto suficiente para ser única")) + "\n";
        var dir = NewVault("r21-3d");
        File.WriteAllText(Path.Combine(dir, "Longa.md"), Body("longa"));
        var s = await Open(dir); var id = s.Lib.Store.Get("Longa.md")!.Id; await s.PersistAsync();
        File.Move(Path.Combine(dir, "Longa.md"), Path.Combine(dir, "Longa2.md"));
        File.AppendAllText(Path.Combine(dir, "Longa2.md"), "uma linha acrescentada fora do app\n");
        var s2 = await Open(dir);
        var newId = s2.Lib.Store.Get("Longa2.md")?.Id;
        Check("R21.3d", "rename + small edit of a 12-line note, unambiguous: id kept and announced", newId == id && s2.Notice is { Length: > 0 } && s2.Notice.Contains("texto parecido"), $"before={id} after={newId} notice={s2.Notice ?? "(none)"}");
        Check("R21.3d2", "legacy files intact", LegacyIntact(dir));

        var dir2 = NewVault("r21-3e");
        File.WriteAllText(Path.Combine(dir2, "Um.md"), Body("mesmo"));
        File.WriteAllText(Path.Combine(dir2, "Dois.md"), Body("mesmo") + "diferença do dois\n");
        var t = await Open(dir2); var idUm = t.Lib.Store.Get("Um.md")!.Id; var idDois = t.Lib.Store.Get("Dois.md")!.Id; await t.PersistAsync();
        File.Move(Path.Combine(dir2, "Um.md"), Path.Combine(dir2, "X.md")); File.AppendAllText(Path.Combine(dir2, "X.md"), "edição x\n");
        File.Move(Path.Combine(dir2, "Dois.md"), Path.Combine(dir2, "Y.md")); File.AppendAllText(Path.Combine(dir2, "Y.md"), "edição y\n");
        var t2 = await Open(dir2);
        var ix = t2.Lib.Store.Get("X.md")?.Id; var iy = t2.Lib.Store.Get("Y.md")?.Id;
        Check("R21.3e", "two similar candidates are ambiguous: neither inherits an id (no wrong merge), notice shown",
            ix != idUm && ix != idDois && iy != idUm && iy != idDois && ix != iy && t2.Notice is { Length: > 0 } && t2.Notice.Contains("outro id"), $"X={ix} Y={iy} notice={t2.Notice ?? "(none)"}");
    }

    // ---- R21.4 edit vs rename: external edit while the app is open, then app renames
    {
        var dir = NewVault("r21-4");
        var s = await Open(dir);
        var path = Path.Combine(dir, "Alpha.md");
        File.AppendAllText(path, "\nEDIT-EXTERNO\n");
        var onDisk = ShaFile(path);
        Exception? ex = null;
        try { await s.RenameAsync("Alpha.md", "Zeta.md"); } catch (Exception e) { ex = e; }
        Check("R21.4a", "rename after an external edit is refused (VaultChangedOutsideException)", ex is VaultChangedOutsideException, "ex=" + ex?.GetType().Name + ": " + ex?.Message);
        Check("R21.4b", "refused rename leaves the externally edited bytes intact, no Zeta.md created",
            File.Exists(path) && ShaFile(path) == onDisk && !File.Exists(Path.Combine(dir, "Zeta.md")));
        // app save after external edit
        Exception? ex2 = null;
        try { await s.Vault.SaveExistingNoteAsync("Alpha.md", "# Alpha\n\nstale app text\n"); } catch (Exception e) { ex2 = e; }
        Check("R21.4c", "stale in-app save over an external edit refused, disk untouched", ex2 is VaultChangedOutsideException && ShaFile(path) == onDisk, "ex=" + ex2?.GetType().Name + ": " + ex2?.Message);
    }

    // ---- R21.5 delete vs edit
    {
        var dir = NewVault("r21-5");
        var s = await Open(dir); await s.PersistAsync();
        // (a) external delete, then in-app save
        File.Delete(Path.Combine(dir, "Alpha.md"));
        Exception? ex = null;
        try { await s.Vault.SaveExistingNoteAsync("Alpha.md", "# Alpha\n\ntexto editado no app\n"); } catch (Exception e) { ex = e; }
        Check("R21.5a", "in-app save of a note deleted outside is refused and does NOT silently recreate the file",
            ex is not null && !File.Exists(Path.Combine(dir, "Alpha.md")), "ex=" + ex?.GetType().Name + ": " + ex?.Message);
        var unsaved = s.Contents["Alpha.md"];
        Check("R21.5b", "the unsaved text is still in the app's memory (nothing lost by the refusal)", unsaved.Contains("Texto da nota Alpha"));
        // (b) external edit then in-app delete (trash)
        var dir2 = NewVault("r21-5b");
        var s2 = await Open(dir2);
        File.AppendAllText(Path.Combine(dir2, "Alpha.md"), "\nEDIT-EXTERNO-ANTES-DE-EXCLUIR\n");
        var edited = ShaFile(Path.Combine(dir2, "Alpha.md"));
        Exception? ex2 = null;
        try { await s2.DeleteAsync("Alpha.md"); } catch (Exception e) { ex2 = e; }
        Check("R21.5c", "in-app delete after an external edit is refused; edited file and trash intact",
            ex2 is VaultChangedOutsideException && File.Exists(Path.Combine(dir2, "Alpha.md")) && ShaFile(Path.Combine(dir2, "Alpha.md")) == edited && !File.Exists(Path.Combine(dir2, ".urbe/trash.v2.json")),
            "ex=" + ex2?.GetType().Name);
        // (c) clean delete -> trash holds the bytes; restore gives same id and bytes
        var dir3 = NewVault("r21-5c");
        var s3 = await Open(dir3); await s3.PersistAsync();
        var id = s3.Lib.Store.Get("Alpha.md")!.Id; var h = ShaFile(Path.Combine(dir3, "Alpha.md"));
        await s3.DeleteAsync("Alpha.md");
        Check("R21.5d", "delete moves Alpha.md to trash.v2.json, file gone, record without the note",
            !File.Exists(Path.Combine(dir3, "Alpha.md")) && File.ReadAllText(Path.Combine(dir3, ".urbe/trash.v2.json")).Contains("Texto da nota Alpha") && !File.ReadAllText(Path.Combine(dir3, ".urbe/notas.json")).Contains("Alpha.md"));
        var s3b = await Open(dir3);
        await s3b.RestoreFromTrashAsync(id);
        Check("R21.5e", "restore from trash after reopen: same id, same bytes", File.Exists(Path.Combine(dir3, "Alpha.md")) && ShaFile(Path.Combine(dir3, "Alpha.md")) == h && s3b.Lib.Store.Get("Alpha.md")?.Id == id,
            "id=" + s3b.Lib.Store.Get("Alpha.md")?.Id);
        Check("R21.5f", "legacy files intact after delete/restore", LegacyIntact(dir3));
    }

    // ---- R21.6 case-only rename
    {
        var dir = NewVault("r21-6");
        File.WriteAllBytes(Path.Combine(dir, "Nota.md"), Utf8("# Nota\n\ncorpo\n"));
        File.WriteAllBytes(Path.Combine(dir, "Liga.md"), Utf8("Veja [[Nota]] e [x](Nota.md).\n"));
        var s = await Open(dir); await s.PersistAsync();
        var id = s.Lib.Store.Get("Nota.md")!.Id; var h = ShaFile(Path.Combine(dir, "Nota.md"));
        var plan = s.Lib.PlanRename("Nota.md", "nota.md");
        Check("R21.6a", "PlanRename(Nota.md -> nota.md) yields exactly nota.md (not 'nota (2).md')", plan.Path == "nota.md", "plan=" + plan.Path);
        Exception? ex = null;
        try { await s.RenameAsync("Nota.md", "nota.md"); } catch (Exception e) { ex = e; }
        Check("R21.6b", "case-only rename executes", ex is null, ex?.ToString() ?? "");
        var names = Directory.GetFiles(dir, "*.md").Select(Path.GetFileName).OrderBy(x => x).ToArray();
        Check("R21.6c", "exactly one of Nota.md/nota.md on disk, now lower-case, bytes identical", names.Count(n => string.Equals(n, "nota.md", StringComparison.OrdinalIgnoreCase)) == 1 && names.Contains("nota.md") && ShaFile(Path.Combine(dir, "nota.md")) == h, "files=" + string.Join(",", names));
        Check("R21.6d", "id stable across case-only rename (memory and after reopen)", s.Lib.Store.Get("nota.md")?.Id == id && (await Open(dir)).Lib.Store.Get("nota.md")?.Id == id);
        Probe("R21.6e", "Liga.md after case-only rename", File.ReadAllText(Path.Combine(dir, "Liga.md")));
        // collision-by-case: a different note whose name differs only by case
        var plan2 = s.Lib.PlanNewNote("", "NOTA");
        Check("R21.6f", "creating a new note 'NOTA' when nota.md exists gets a unique, case-insensitive-safe name", !string.Equals(plan2.Path, "NOTA.md", StringComparison.Ordinal), "plan=" + plan2.Path);
    }

    // ---- R21.7 vault with two files that differ only by case (possible on case-sensitive disks / Linux, via sync tools)
    {
        var dir = NewVault("r21-7");
        if (CaseSensitive(dir))
        {
            File.WriteAllBytes(Path.Combine(dir, "Dup.md"), Utf8("# Dup upper\n"));
            File.WriteAllBytes(Path.Combine(dir, "dup.md"), Utf8("# dup lower\n"));
            string outcome; bool opened = false;
            try { var s = await Open(dir); opened = true; outcome = "opened; notes=" + string.Join(",", s.Lib.Store.List().Select(d => d.Path).OrderBy(x => x)); }
            catch (Exception e) { outcome = e.GetType().Name + ": " + e.Message; }
            Probe("R21.7", "two files differing only by case (Dup.md / dup.md) on a case-sensitive disk", outcome);
            Check("R21.7b", "such a vault opens with both notes visible, or is refused with a clear message (no silent drop)", opened ? outcome.Contains("Dup.md") && outcome.Contains("dup.md") : outcome.Length > 0, outcome);
            var d1 = File.ReadAllText(Path.Combine(dir, "Dup.md")); var d2 = File.ReadAllText(Path.Combine(dir, "dup.md"));
            Check("R21.7c", "neither file was modified by the open attempt", d1 == "# Dup upper\n" && d2 == "# dup lower\n");
        }
        else Probe("R21.7", "skipped", "filesystem is case-insensitive");
    }

    // ======================================================================== NUM-R24
    Console.WriteLine("\n=== NUM-R24: broken link target after delete ===");
    {
        var dir = NewVault("r24");
        var s = await Open(dir); await s.PersistAsync();
        var before = s.Unresolved("Ref.md");
        var alphaId = s.Lib.Store.Get("Alpha.md")!.Id;
        await s.DeleteAsync("Alpha.md");
        var after = s.Unresolved("Ref.md");
        Check("R24.1", "after deleting Alpha.md the referrer's links to it are listed as unresolved (diagnosed)", after.Contains("Alpha") && !before.Contains("Alpha"), $"before=[{string.Join(",", before)}] after=[{string.Join(",", after)}]");
        var refText = File.ReadAllText(Path.Combine(dir, "Ref.md"));
        Check("R24.2", "referrer text not silently rewritten or stripped on delete", refText.Contains("[[Alpha]]") && refText.Contains("(Alpha.md)"));
        Check("R24.3", "backlinks of the deleted note no longer resolve (index returns none, no exception)", s.Index.Backlinks("Alpha.md").Count == 0);
        // the Markdown link [ver](Alpha.md) is NOT in doc.Links; is it diagnosed?
        var md = s.Unresolved("Ref.md", markdown: true);
        Probe("R24.4", "broken Markdown link [ver](Alpha.md)", $"no Urbe.Core/Client API found that diagnoses it (UrbeDocument.Links holds wiki links only; KnowledgeIndex.Links drops unresolved ones). The lab's own regex finds it: [{string.Join(",", md)}] -- this is the LAB's check, not an app capability.");
        await s.RestoreFromTrashAsync(alphaId);
        Check("R24.5", "restoring the note makes the links resolve again", !s.Unresolved("Ref.md").Contains("Alpha"), "unresolved=" + string.Join(",", s.Unresolved("Ref.md")));
        Probe("R24.6", "states of E/17:39 (broken / revoked / transitive cascade)", "Numa has a single state: a wiki link either resolves in the store or is absent from KnowledgeIndex.Links; there is no revoked/transitive state model (see README FINDINGS).");
    }

    // ======================================================================== NUM-R23
    Console.WriteLine("\n=== NUM-R23: snapshot / backup and restore to a fresh directory ===");
    {
        var dir = NewVault("r23");
        Directory.CreateDirectory(Path.Combine(dir, "Pasta/Sub"));
        Directory.CreateDirectory(Path.Combine(dir, "PastaVazia"));
        File.WriteAllBytes(Path.Combine(dir, "Pasta/Sub/Aninhada.md"), Utf8("# Aninhada\r\nlinha CRLF\r\n[[Alpha]]\r\n"));
        File.WriteAllBytes(Path.Combine(dir, "Pasta/Bom.md"), [0xEF, 0xBB, 0xBF, .. Utf8("# Com BOM\n")]);
        var png = new byte[2048]; new Random(7).NextBytes(png); png[0] = 0x89; png[1] = 0x50; png[2] = 0x4E; png[3] = 0x47;
        File.WriteAllBytes(Path.Combine(dir, "Pasta/foto.png"), png);
        File.WriteAllBytes(Path.Combine(dir, "sem-fim-de-linha.md"), Utf8("sem newline final"));
        var s = await Open(dir);
        await s.RenameAsync("Ref.md", "Referencia.md");        // generates trash-free history; exercise notas.json
        await s.PersistAsync();
        await s.DeleteAsync("Pasta/Bom.md");                    // populate trash
        var ids = s.Lib.Store.List().ToDictionary(d => d.Path, d => d.Id, StringComparer.Ordinal);
        var srcFolders = s.Lib.Folders.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var srcHashes = Hashes(dir);
        Console.WriteLine("       source files:\n       " + string.Join("\n       ", srcHashes.Select(kv => kv.Value[..12] + "  " + kv.Key)));

        // snapshot = the app's export (ExportAsync): ReadAllFilesAsync -> VaultArchive.Export
        var files = await s.Vault.ReadAllFilesAsync();
        var zip = VaultArchive.Export(files, new VaultArchiveExportOptions { AppVersion = "lab", VaultName = "vault", VaultFormatVersion = s.Snap.VaultFormatVersion, State = VaultExportStatePolicy.Collect(new Dictionary<string, string> { ["urbe.explorer.v2"] = "{}", ["urbe.plugins.v1"] = "{\"vault::demo-plugin\":{\"version\":\"1.0\",\"approved\":true}}", ["urbe.ai.key"] = "SECRET" }, "vault") });
        Check("R23.1", "snapshot taken without touching the source vault (hashes before == after export)", Hashes(dir).SequenceEqual(srcHashes));
        Check("R23.2", "export manifest lists every file with SHA-256 and verifies against the entries",
            zip.Manifest.Files.Count == zip.Files.Count && zip.Manifest.Files.All(f => srcHashes.TryGetValue(f.Path, out var hh) && hh == f.Sha256.ToLowerInvariant()),
            $"manifest={zip.Manifest.Files.Count} files={zip.Files.Count} source={srcHashes.Count}; missing from zip: [{string.Join(",", srcHashes.Keys.Except(zip.Manifest.Files.Select(f => f.Path)))}]");
        Check("R23.3", "secrets (AI key) are not exported in the state", !zip.Manifest.State.LocalStorage.ContainsKey("urbe.ai.key"));

        // restore into a FRESH directory with the app's own restore path: ImportPipeline + ImportTransaction
        var fresh = Path.Combine(root, "r23", "restored"); Directory.CreateDirectory(fresh);
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(fresh), Path.Combine(root, "sel", "restore.json"));
        var emptySnap = await storage.PickAsync();
        var zipBytes = zip.Bytes.ToArray();
        var inspection = await ImportPipeline.InspectAsync(new ImportSelection([new ImportSource("Urbe-vault.zip", _ => ValueTask.FromResult<Stream>(new MemoryStream(zipBytes, false)))]));
        Check("R23.4", "inspection recognises the zip as an Urbe export with the manifest", inspection.Manifest is not null && inspection.Kind != ImportKind.Documents, $"kind={inspection.Kind} files={inspection.Files.Count}");
        var imp = storage.ImportStorage!;
        var cur = new List<VaultFile>();
        foreach (var p in await imp.ListAsync(CancellationToken.None)) if (await imp.ReadAsync(p, CancellationToken.None) is { } b) cur.Add(new VaultFile(p, b.ToArray()));
        var plan = ImportPipeline.Plan(inspection, VaultReader.Read(cur), ImportTransaction.Revision(cur));
        var result = await ImportPipeline.ExecuteAsync(plan, new ImportTransaction(imp));
        Console.WriteLine($"       restore result: written={result.Written} removed={result.Removed} unchanged={result.Unchanged}");
        var dstHashes = Hashes(fresh, skip: [ImportTransaction.JournalPath]);
        var missing = srcHashes.Keys.Except(dstHashes.Keys).ToArray();
        var extra = dstHashes.Keys.Except(srcHashes.Keys).ToArray();
        var diff = srcHashes.Where(kv => dstHashes.TryGetValue(kv.Key, out var v) && v != kv.Value).Select(kv => kv.Key).ToArray();
        Check("R23.5", "every source file restored byte-for-byte (SHA-256), none missing/extra", missing.Length == 0 && extra.Length == 0 && diff.Length == 0,
            $"missing=[{string.Join(",", missing)}] extra=[{string.Join(",", extra)}] different=[{string.Join(",", diff)}]");
        Check("R23.6", ".urbe/notas.json identical (ids/dates/folders preserved byte-for-byte)", dstHashes.GetValueOrDefault(".urbe/notas.json") == srcHashes.GetValueOrDefault(".urbe/notas.json") && srcHashes.ContainsKey(".urbe/notas.json"));
        Check("R23.7", ".urbe/mapa.json and mundo.json identical in source (never rewritten) and in the restored copy", LegacyIntact(dir) && LegacyIntact(fresh));
        var r = await Open(fresh);
        var rids = r.Lib.Store.List().ToDictionary(d => d.Path, d => d.Id, StringComparer.Ordinal);
        Check("R23.8", "opening the restored vault gives the same ids for every note", ids.Count == rids.Count && ids.All(kv => rids.GetValueOrDefault(kv.Key) == kv.Value), $"src={ids.Count} restored={rids.Count}");
        Check("R23.9", "trash survived the restore (deleted Bom.md recoverable with its id)", r.Trash.Items.Count == 1 && r.Trash.Items[0].ToJsonString().Contains("Com BOM"));
        Check("R23.10", "restored vault's legacy files still intact after the app opened it", LegacyIntact(fresh) && Hashes(fresh, skip: [ImportTransaction.JournalPath]).Where(kv => !kv.Key.StartsWith(".urbe/")).All(kv => srcHashes[kv.Key] == kv.Value));
        var dstFolders = r.Lib.Folders.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Check("R23.11", "empty folder 'PastaVazia' survives the backup/restore (Explorer folders equal)", dstFolders.SequenceEqual(srcFolders), $"source=[{string.Join(",", srcFolders)}] restored=[{string.Join(",", dstFolders)}]");
        await r.PersistAsync();
        var notasAfter = File.ReadAllText(Path.Combine(fresh, ".urbe/notas.json"));
        Probe("R23.11b", "recorded empty folder after opening + saving the restored vault", "notas.json of the restored vault mentions PastaVazia: " + notasAfter.Contains("PastaVazia") + " (it did before the open: " + File.ReadAllText(Path.Combine(dir, ".urbe/notas.json")).Contains("PastaVazia") + ")");
        Probe("R23.12", "zip fidelity of the manifest state / dependencies", $"state.LocalStorage keys=[{string.Join(",", zip.Manifest.State.LocalStorage.Keys)}], plugins=[{string.Join(",", zip.Manifest.State.Plugins?.Keys ?? [])}]; VaultExportStatePolicy.Apply writes plugin approvals back without checking plugin presence/version (no 'missing dependency' diagnosis exists in Urbe.Core).");
        // corrupted backup detection
        var tampered = zipBytes.ToArray();
        using (var ms = new MemoryStream())
        {
            using (var za = new System.IO.Compression.ZipArchive(new MemoryStream(zipBytes), System.IO.Compression.ZipArchiveMode.Read))
            using (var zo = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                foreach (var e in za.Entries)
                {
                    var ne = zo.CreateEntry(e.FullName); using var o = ne.Open(); using var i = e.Open();
                    if (e.FullName == "Alpha.md" || e.FullName == "Gamma.md" || e.FullName == "Referencia.md") { var b = new MemoryStream(); i.CopyTo(b); var arr = b.ToArray(); arr[^2] ^= 1; o.Write(arr); }
                    else i.CopyTo(o);
                }
            tampered = ms.ToArray();
        }
        string tamperOutcome; bool detected = false;
        try { await ImportPipeline.InspectAsync(new ImportSelection([new ImportSource("Urbe-vault.zip", _ => ValueTask.FromResult<Stream>(new MemoryStream(tampered, false)))])); tamperOutcome = "ACCEPTED (not detected)"; }
        catch (InvalidDataException e) { detected = true; tamperOutcome = e.Message; }
        Check("R23.13", "a tampered backup (one byte flipped in a note) is refused at inspection, before any write", detected, tamperOutcome);
        Check("R23.14", "the fresh restore target was not written by the refused tampered backup attempt", Hashes(fresh, skip: [ImportTransaction.JournalPath]).Where(kv => !kv.Key.StartsWith(".urbe/")).All(kv => srcHashes[kv.Key] == kv.Value));
    }
}
catch (Exception e) { fail++; Console.WriteLine("[FAIL] UNEXPECTED " + e); }

Console.WriteLine($"\nSUMMARY pass={pass} fail={fail} probes={probe}");
try { Directory.Delete(root, true); } catch { }
return fail == 0 ? 0 : 1;

static bool Verify(ImportInspection i) => i.Manifest is { } m && VaultExportManifestCodec.Verify(m, i.Files.Values.Where(f => f.Path != VaultExportManifest.FileName)).Ok;
static string VerifyText(ImportInspection i) { if (i.Manifest is not { } m) return "no manifest"; var v = VaultExportManifestCodec.Verify(m, i.Files.Values.Where(f => f.Path != VaultExportManifest.FileName)); return $"Ok={v.Ok} mismatched=[{string.Join(",", v.Mismatched)}] missing=[{string.Join(",", v.Missing)}] extra=[{string.Join(",", v.Extra)}]"; }

/// <summary>Replays MainView's open / rename / delete / persist flow with the public Core and Client APIs.</summary>
sealed class Session
{
    public FolderVaultStorage Vault = null!;
    public VaultSnapshot Snap = null!;
    public NoteLibrary Lib = null!;
    public KnowledgeIndex Index = null!;
    public LegacyTrash Trash = null!;
    public Dictionary<string, string> Contents = new(StringComparer.Ordinal);
    public string? Notice;
    VaultIdentityState? _identity;
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static async Task<Session> OpenAsync(string dir, string selection)
    {
        var s = new Session();
        s.Vault = new FolderVaultStorage(_ => Task.FromResult<string?>(dir), selection);
        s.Snap = (await s.Vault.PickAsync())!;
        string? Text(string p) => s.Snap.Files.FirstOrDefault(f => string.Equals(f.Key, p, StringComparison.OrdinalIgnoreCase)).Value is { } f ? Encoding.UTF8.GetString(f.Bytes.Span) : null;
        var notes = s.Snap.Documents.Where(d => d.Text is not null && !GraphDocument.IsGraphPath(d.Path)).Select(d => (d.Path, Content: d.Text!)).ToArray();
        var record = Text(NoteLibrary.Path);
        // OpeningIds (MainView.cs:497)
        var idFile = s.Snap.Files.FirstOrDefault(f => string.Equals(f.Key, VaultIdentity.Path, StringComparison.OrdinalIgnoreCase)).Value;
        if (idFile is not null) s._identity = VaultIdentity.Parse(idFile.Bytes, out _);
        var known = NoteLibrary.Ids(notes.Select(n => n.Path), record, s.Snap.MapJson);
        var items = notes.Select(n => new LegacyIdentity.Item(n.Path, n.Content, known.GetValueOrDefault(n.Path))).ToList();
        if (s._identity is not null)
        {
            var res = LegacyIdentity.Reconcile(items, s._identity);
            var notices = new List<string>();
            if (res.Ambiguous.Count > 0) notices.Add("Notas idênticas apareceram fora do app: entraram como notas novas.");
            else if (res.Renames.Count == 1) notices.Add("Uma nota renomeada fora do app foi reconhecida: " + res.Renames[0].To + ".");
            else if (res.Renames.Count > 1) notices.Add(res.Renames.Count + " notas renomeadas ou movidas fora do app foram reconhecidas.");
            // fix of F1 (MainView.OpeningIds): rename+edit recognized only when unambiguous; otherwise said out loud
            if (res.SimilarRenames.Count > 0) notices.Add("Renomeada e editada fora do app, reconhecida pelo texto parecido: " + string.Join(", ", res.SimilarRenames.Select(r => r.To)) + ".");
            if (res.Unpaired.Count > 0) notices.Add("Notas sumiram fora do app sem correspondência segura; estas entraram como notas novas, com outro id: " + string.Join(", ", res.Unpaired) + ".");
            if (notices.Count > 0) s.Notice = string.Join(" ", notices);
        }
        var ids = new Dictionary<string, string>(StringComparer.Ordinal); var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in items) if (i.Id is { } id && used.Add(id)) ids[i.Path] = id;
        foreach (var d in s.Snap.Documents) if (d.Text is not null && !GraphDocument.IsGraphPath(d.Path) && !ids.ContainsKey(d.Path)) ids[d.Path] = used.Add(d.Id) ? d.Id : DocumentModel.CreateDocumentId();
        var diskFolders = await s.Vault.ListFolderPathsAsync();
        var other = (await s.Vault.ListFilePathsAsync()).Except(notes.Select(n => n.Path)).ToList();
        s.Lib = NoteLibrary.Open(notes.Select(n => (n.Path, n.Content, ids[n.Path])).ToList(), record, s.Snap.MapJson, other, diskFolders);
        foreach (var n in notes) s.Contents[n.Path] = n.Content;
        s.Trash = LegacyTrash.Read(Text(LegacyTrash.Path), Text(LegacyTrash.PathV1), out _);
        s.Index = new KnowledgeIndex(s.Lib.Store);
        return s;
    }

    /// <summary>StartNotesSaves + SaveIdentityAsync: the record and the derived identity.</summary>
    public async Task PersistAsync()
    {
        await Vault.SaveNotesRecordAsync(Lib.Serialize());
        var built = VaultIdentity.Build(Lib.Store.List().Select(d => new VaultWriteDocument(d.Id, d.Path, d.Content)), _identity, DateTimeOffset.UtcNow);
        await Vault.SaveIdentityAsync(VaultIdentity.Serialize(built));
        _identity = built;
    }

    /// <summary>MainView.RenameNoteAsync + RelinkAsync.</summary>
    public async Task RenameAsync(string path, string typed)
    {
        var plan = Lib.PlanRename(path, typed);
        if (plan.Path == path) return;
        await Vault.MoveTextFileAsync(path, plan.Path);
        if (Contents.Remove(path, out var c)) Contents[plan.Path] = c;
        var doc = Lib.Store.Get(path)!;
        var moved = NoteLibrary.MoveDocument(Lib.Store, doc, plan.Path);
        Lib.Edited(moved.Path, moved.Content, Now);
        var moves = new List<(string From, string To)> { (path, plan.Path) };
        var all = Lib.Store.List().Select(d => d.Path).Concat(await Vault.ListFilePathsAsync()).Distinct(StringComparer.Ordinal).ToList();
        var retarget = LinkRename.Retarget(moves, all);
        foreach (var d in Lib.Store.List().Where(d => d.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var text = Contents.GetValueOrDefault(d.Path, d.Content);
            var next = LinkRename.RewriteMarkdownLinks(DocumentModel.RewriteLinks(text, retarget), d.Path == plan.Path ? path : d.Path, d.Path, moves, all);
            if (next == text) continue;
            await Vault.SaveExistingNoteAsync(d.Path, next);
            Contents[d.Path] = next; Lib.Edited(d.Path, next, Now);
        }
        await PersistAsync();
    }

    /// <summary>MainView.DeleteNoteAsync (to the trash).</summary>
    public async Task DeleteAsync(string path)
    {
        var doc = Lib.Store.Get(path) ?? throw new InvalidOperationException("unknown note");
        long now = Now;
        await Vault.TrashTextFileAsync(path, Trash.ExportWith(doc, now));
        Trash.Trash(Lib.Store, doc.Id, now, "explorer.delete");
        Contents.Remove(path);
        await PersistAsync();
    }

    /// <summary>Restore from the trash: the document back in the store, its file written, record saved.</summary>
    public async Task RestoreFromTrashAsync(string id)
    {
        var doc = Trash.Restore(Lib.Store, id) ?? throw new InvalidOperationException("not in trash");
        await Vault.CreateTextFileAsync(doc.Path, doc.Content);
        Contents[doc.Path] = doc.Content;
        await Vault.SaveTrashAsync(Trash.Export());
        await PersistAsync();
    }

    /// <summary>The link diagnosis the Assistente's get_links tool does (AssistantTools.cs get_links): links of the note
    /// with no resolved target; markdown=true also checks [text](target.md) against the vault's files.</summary>
    public List<string> Unresolved(string path, bool markdown = false)
    {
        var d = Lib.Store.Get(path)!;
        if (!markdown)
        {
            var resolved = Index.Links(d.Id).Select(x => Fold(x.Title)).ToHashSet(StringComparer.Ordinal);
            return d.Links.Where(l => !resolved.Contains(Fold(l.Split('/')[^1]))).ToList();
        }
        var text = d.Content;
        var have = Lib.Store.List().Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Regex.Matches(text, @"\]\(([^)#\s]+\.md)\)").Select(m => m.Groups[1].Value).Where(t => !have.Contains(t)).ToList();
    }

    static string Fold(string s) => new string(s.Normalize(NormalizationForm.FormD).Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
}
