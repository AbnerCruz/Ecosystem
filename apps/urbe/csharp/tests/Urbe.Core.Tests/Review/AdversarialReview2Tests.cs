using System.Diagnostics;
using System.IO.Compression;
using Urbe.Core.Data.Typed;
using Urbe.Core.Mutation;
using Urbe.Core.Semantics;

namespace Urbe.Core.Tests.Review;

/// <summary>
/// Adversarial review 2 (NOT the independent review of protocol 10.5): each test reproduces one suspected defect.
/// A failing test here is a reproduced defect; see docs/proposals/numa-1107-lab/review/REVISAO-ADVERSARIAL-2.md.
/// </summary>
public sealed class AdversarialReview2Tests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "urbe-adv2-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    // ---- ADV2-01: anchoring an empty declaration destroys it
    [Fact]
    public void AnchoringAnEmptyDeclarationKeepsItADeclaration()
    {
        var text = "@a =\n";
        var anchored = SemanticAnchors.Ensure(text, () => "sym-aaaaaaaa");
        var scan = SemanticSyntax.Scan(anchored);
        Assert.Single(scan.Declarations);
        Assert.Equal("a", scan.Declarations[0].Name);   // stays provisional rather than being destroyed
    }

    [Fact]
    public void AnchoringKeepsCrlfAndAddsOnlyTheMarker()
    {
        var text = "@a = 1\r\n@b = \"x\"\r\ntexto\r\n";
        var n = 0;
        var anchored = SemanticAnchors.Ensure(text, () => "sym-0000000" + n++);
        Assert.Equal("@a = 1 ^sym-00000000\r\n@b = \"x\" ^sym-00000001\r\ntexto\r\n", anchored);
    }

    // ---- ADV2-02: private-use look-alikes leak into office exports
    [Fact]
    public async Task ValuesWithPunctuationDoNotLeakPrivateUseCharactersIntoOfficeExports()
    {
        var store = new DocumentStore();
        var decl = store.Upsert(new DocumentInput { Path = "Def.md", Content = "@fator = 2*3*4\n" });
        var use = store.Upsert(new DocumentInput { Path = "Uso.md", Content = "# Uso\n\nO fator vale @fator.\n" });
        using var catalog = new PublicationSourceCatalog(store);
        var project = PublicationProject.Create("P", use.Id);
        var ct = TestContext.Current.CancellationToken;
        static string Zip(byte[] b, Func<string, bool> part)
        {
            using var z = new ZipArchive(new MemoryStream(b));
            return string.Concat(z.Entries.Where(e => part(e.FullName)).Select(e => new StreamReader(e.Open()).ReadToEnd()));
        }
        var docx = Zip((await PublicationDocx.ExportAsync(project, catalog, cancellationToken: ct)).Bytes, n => n == "word/document.xml");
        var epub = Zip(await PublicationEpub.ExportAsync(project, catalog, cancellationToken: ct), n => n.EndsWith(".xhtml", StringComparison.Ordinal));
        var odt = Zip((await PublicationOdt.ExportAsync(project, catalog, cancellationToken: ct)).Bytes, n => n == "content.xml");
        foreach (var (name, xml) in new[] { ("docx", docx), ("epub", epub), ("odt", odt) })
            Assert.False(xml.Any(c => c >= 0xE221 && c <= 0xE27E), name + " leaked private-use characters");
        Assert.Contains("2*3*4", docx);
    }

    // ---- ADV2-03: a note that really contains U+E2xx (icon fonts) is rewritten by the engine
    [Fact]
    public void RealPrivateUseCharactersInANoteAreNotRewrittenByTheEngine()
    {
        var html = MarkdownEngine.Render("icone  fim");
        Assert.Contains("", html);
    }

    [Fact]
    public void EveryRealCodePointInTheEncodedRangeSurvivesTheEngineAndDecode()
    {
        for (int cp = 0xE200 + 0x21; cp <= 0xE200 + 0x7E; cp++)
        {
            var c = ((char)cp).ToString();
            Assert.Contains(c, MarkdownEngine.Render("a " + c + " b"));
            Assert.Equal("a " + c + " b", Urbe.Core.Semantics.SemanticLiteral.Decode("a " + c + " b"));
        }
    }

    [Fact]
    public void RealRangeCharactersBesideSubstitutedValuesStayRealAndTheValueStaysText()
    {
        var index = Urbe.Core.Semantics.SemanticIndex.Build([
            new Urbe.Core.Semantics.SemanticNote("n1", "D.md", "@V = 2*3 # x\n"),
            new Urbe.Core.Semantics.SemanticNote("n2", "U.md", "ico \uE22A @V \uE22A fim\n")]);
        var text = Urbe.Core.Semantics.SemanticText.ForReading(index, "n2", index.Note("n2")!.Text);
        var html = MarkdownEngine.Render(text);
        Assert.Contains("\uE22A", html);
        Assert.Contains("2*3 # x", html);
        Assert.DoesNotContain("<em>", html);
        Assert.DoesNotContain("<h1", html);
        Assert.Equal(2, html.Split('\uE22A').Length - 1);
        var plain = Urbe.Core.Semantics.SemanticLiteral.Decode(text);
        Assert.Contains("\uE22A @".Replace("@", "2*3 # x"), plain.Replace("\n", ""));
    }

    [Fact]
    public void EncodeThenDecodeIsTheIdentityForAnyValueAndLeavesRealCharactersAlone()
    {
        var value = "a*b_c# [x](y) <t> & 1. " + string.Concat(Enumerable.Range(0xE221, 0x5E).Select(i => (char)i));
        Assert.Equal(value, Urbe.Core.Semantics.SemanticLiteral.Decode(Urbe.Core.Semantics.SemanticLiteral.Encode(value)));
    }

    // ---- ADV2-04: scan time on hostile big notes
    [Theory]
    [InlineData("<!--")]
    [InlineData("%%")]
    [InlineData("$$ a\n\n")]
    [InlineData("`` `")]
    public void ScanOfAHugeHostileNoteStaysFast(string piece)
    {
        // big enough that a quadratic scan (about 10 s on a 4-core box for the unterminated "<!--" case) cannot hide inside the limit,
        // while the linear one takes well under a second even on a slow shared runner
        var text = "@a = 1\n" + string.Concat(Enumerable.Repeat(piece + " x ", 200_000));
        var sw = Stopwatch.StartNew();
        SemanticSyntax.Scan(text);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), piece + " took " + sw.Elapsed);
    }

    [Fact]
    public void ScanOfManyDeclarationsAndUsesIsNotQuadratic()
    {
        Scaling.AssertNearLinear(n =>
        {
            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < n; i++) sb.Append("@v").Append(i).Append(" = ").Append(i).Append('\n');
            for (var i = 0; i < n; i++) sb.Append("uso @v").Append(i).Append(" aqui\n");
            var text = sb.ToString();
            return () => SemanticSyntax.Scan(text);
        }, small: 2_500, big: 20_000);
    }

    // ---- ADV2-05: rename partial failure
    sealed class Host : INoteMutationHost
    {
        public Dictionary<string, string> Disk { get; } = new(StringComparer.Ordinal);
        public LegacyHistory HistoryStore { get; } = new();
        public Func<string, Exception?> WriteFault = _ => null;
        public Func<string, Exception?> PersistFault = _ => null;
        string? _last;
        public bool Writable => true;
        public long NowMs => 1_800_000_000_000;
        public LegacyHistory? History => HistoryStore;
        public string? PersistedContent(string path) => Disk.GetValueOrDefault(path);
        public string? DocumentId(string path) => "id:" + path;
        public void MarkHistoryDirty() { }
        public Task PersistHistoryAsync() => PersistFault(_last ?? "") is { } e ? throw e : Task.CompletedTask;
        public Task WriteExistingAsync(string path, string content)
        {
            if (WriteFault(path) is { } e) throw e;
            Disk[path] = content; _last = path; return Task.CompletedTask;
        }
        public Task CreateAsync(string path, string content) { Disk[path] = content; return Task.CompletedTask; }
        public Task TrashAsync(string path) => Task.CompletedTask;
        public void Applied(MutationRecord record, string content) { }
    }

    const string Decl = "# P\n\n@PersonagemA = Claudio ^sym-aaaa1111\n";
    const string Use = "# C\n\n@PersonagemA chegou.\n";

    static SemanticIndex Index(Host h) => SemanticIndex.Build(h.Disk.Select(d => new SemanticNote("id:" + d.Key, d.Key, d.Value)));

    [Fact]
    public async Task AnUnauthorizedAccessFailureMidwayStillPutsWrittenNotesBack()
    {
        var host = new Host(); host.Disk["Pers.md"] = Decl; host.Disk["Cap.md"] = Use;
        host.WriteFault = p => p == "Pers.md" ? new UnauthorizedAccessException("somente leitura") : null;
        var svc = new NoteMutationService(host);
        SemanticApplyResult? result = null;
        try { (result, _) = await SemanticMutations.RenameAsync(svc, Index(host), "id:Pers.md/sym-aaaa1111", "Outro", MutationActor.Person, host.Disk.GetValueOrDefault); }
        catch (UnauthorizedAccessException) { }
        Assert.Equal(Use, host.Disk["Cap.md"]);   // not left half renamed
        Assert.Equal(Decl, host.Disk["Pers.md"]);
    }

    [Fact]
    public async Task AHistoryPersistFailureAfterTheWriteIsRolledBackToo()
    {
        var host = new Host(); host.Disk["Pers.md"] = Decl; host.Disk["Cap.md"] = Use;
        // Cap.md writes fine; for Pers.md the disk is written but persisting the history fails
        host.PersistFault = p => p == "Pers.md" ? new IOException("historico") : null;
        var svc = new NoteMutationService(host);
        var (result, _) = await SemanticMutations.RenameAsync(svc, Index(host), "id:Pers.md/sym-aaaa1111", "Outro", MutationActor.Person, host.Disk.GetValueOrDefault);
        Assert.False(result.Ok);
        Assert.Equal(Use, host.Disk["Cap.md"]);
        Assert.Equal(Decl, host.Disk["Pers.md"]);   // the failed note was written on disk and is not in the rollback list
    }

    // ---- ADV2-06: compaction failure after a durable commit is reported as a failed commit
    [Fact]
    public void ACompactionFailureAfterADurableCommitDoesNotFailTheCommit()
    {
        using var s = FileTypedDataStore.Open(Path.Combine(_root, "db"), compactEvery: 2);
        s.Commit([DataOp.CreateType(new TypeDef("T", 1, [new("N", FieldKind.Text)]))]);
        s.Fault = p => { if (p == "write:half") throw new IOException("disk"); };
        CommitResult? r = null;
        Exception? thrown = null;
        try { r = s.Commit([DataOp.Insert("T", new Dictionary<string, object?> { ["N"] = "x" }, id: "i1")]); } catch (Exception e) { thrown = e; }
        s.Fault = null;
        var durable = s.Get("T", "i1") is not null;
        Assert.True(thrown is null || !durable, "Commit threw " + thrown?.GetType().Name + " but the entity is committed (state and log hold it): caller would retry or report loss");
    }
}
