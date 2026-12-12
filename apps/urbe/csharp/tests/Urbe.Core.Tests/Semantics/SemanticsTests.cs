using Urbe.Core.Semantics;

namespace Urbe.Core.Tests;

/// <summary>ADR-0056, first vertical slice: declarations and references in plain Markdown (dossier 09 §9, criteria in SEMANTICS.md).</summary>
public sealed class SemanticsTests
{
    private const string Decl = "# Personagens\n\n@PersonagemA = Claudio ^sym-aaaa1111\n";
    private const string Use = "# Capítulo\n\n@PersonagemA chegou à cidade.\n";

    private static SemanticIndex Vault(params (string Id, string Path, string Text)[] notes) =>
        SemanticIndex.Build(notes.Select(n => new SemanticNote(n.Id, n.Path, n.Text)));

    private static string Read(SemanticIndex i, string id) => SemanticLiteral.Decode(SemanticText.ForReading(i, id, i.Note(id)!.Text));

    [Fact]
    public void ADeclarationIsFoundWithItsStableIdentity()
    {
        var i = Vault(("n1", "Pers.md", Decl));
        var s = Assert.Single(i.Symbols);
        Assert.Equal("PersonagemA", s.Name);
        Assert.Equal("n1/sym-aaaa1111", s.Id);
        Assert.True(s.Anchored);
        Assert.Equal("Claudio", i.ValueOf(s).Text);
    }

    [Fact]
    public void AReferenceInAnotherNoteResolvesAndTheReadingShowsTheValue()
    {
        var i = Vault(("n1", "Pers.md", Decl), ("n2", "Cap.md", Use));
        Assert.Equal("# Capítulo\n\nClaudio chegou à cidade.\n", Read(i, "n2"));
        Assert.Equal("# Personagens\n\n", Read(i, "n1"));   // the declaration is a definition, not text
        Assert.Equal(Use, i.Note("n2")!.Text);              // the source keeps the reference
    }

    [Fact]
    public void ChangingTheValueKeepsIdentityAndReferences()
    {
        var a = Vault(("n1", "Pers.md", Decl), ("n2", "Cap.md", Use));
        var b = a.With(new SemanticNote("n1", "Pers.md", "@PersonagemA = Helena ^sym-aaaa1111\n"));
        Assert.Equal(a.Symbols.Single().Id, b.Symbols.Single().Id);
        Assert.Equal("Helena chegou à cidade.\n", Read(b, "n2")[(Read(b, "n2").IndexOf("Helena", StringComparison.Ordinal))..]);
        Assert.Equal(Use, b.Note("n2")!.Text);
    }

    [Fact]
    public void RenamePropagatesAcrossNotesKeepsIdentityAndUndoes()
    {
        var i = Vault(("n1", "Pers.md", Decl), ("n2", "Cap.md", Use + "E @PersonagemA riu.\n"));
        var plan = SemanticRename.Plan(i, "n1/sym-aaaa1111", "Protagonista");
        Assert.True(plan.Ok);
        Assert.Equal(2, plan.Edits.Count);
        var after = SemanticIndex.Build(plan.Edits.Select(e => new SemanticNote(e.NoteId, e.Path, e.After)));
        Assert.Equal("n1/sym-aaaa1111", after.Symbols.Single().Id);
        Assert.Equal(2, after.UsesOf(after.Symbols.Single()).Count);
        Assert.Empty(after.AllDiagnostics());
        Assert.Contains("Claudio chegou", Read(after, "n2"));
        // undo
        var back = plan.Inverse();
        Assert.True(back.StillApplies(id => plan.Edits.First(e => e.NoteId == id).After));
        Assert.Equal(i.Note("n2")!.Text, back.Edits.First(e => e.NoteId == "n2").After);
    }

    [Fact]
    public void RenameToATakenOrInvalidNameIsRefused()
    {
        var i = Vault(("n1", "A.md", "@Ana = x ^sym-1\n@Bia = y ^sym-2\n"));
        Assert.Equal(SemanticRefusal.NameTaken, SemanticRename.Plan(i, "n1/sym-1", "Bia").Refusal);
        Assert.Equal(SemanticRefusal.InvalidName, SemanticRename.Plan(i, "n1/sym-1", "1x").Refusal);
        Assert.Equal(SemanticRefusal.SameName, SemanticRename.Plan(i, "n1/sym-1", "Ana").Refusal);
    }

    [Fact]
    public void RenameAnchorsAProvisionalDeclaration()
    {
        var i = Vault(("n1", "A.md", "@Ana = x\n"), ("n2", "B.md", "oi @Ana"));
        var plan = SemanticRename.Plan(i, "n1/~Ana", "Maria", () => "sym-zzzz");
        Assert.Equal("@Maria = x ^sym-zzzz\n", plan.Edits.Single(e => e.NoteId == "n1").After);
        Assert.Equal("oi @Maria", plan.Edits.Single(e => e.NoteId == "n2").After);
    }

    [Fact]
    public void MissingAmbiguousAndCycleAreDiagnosedNeverSilent()
    {
        var i = Vault(
            ("n1", "A.md", "@X = 1 ^sym-1\n"), ("n2", "B.md", "@X = 2 ^sym-2\n"),
            ("n3", "C.md", "Veja @X e @Nada.\n@P = @Q ^sym-p\n@Q = @P ^sym-q\nuse @P"));
        var d = i.DiagnosticsOf("n3");
        Assert.Contains(d, x => x.Code == SemanticDiagnosticCode.Ambiguous && x.Name == "X");
        Assert.Contains(d, x => x.Code == SemanticDiagnosticCode.Missing && x.Name == "Nada");
        Assert.Contains(d, x => x.Code == SemanticDiagnosticCode.Cycle);
        Assert.Contains(d, x => x.Code == SemanticDiagnosticCode.BrokenValue && x.Name == "P");
        var read = Read(i, "n3");
        Assert.Contains("Veja @X e @Nada.", read);   // left as written, never an empty string
        Assert.EndsWith("use @P", read);
    }

    [Fact]
    public void ANoteShadowsAndCopiesBecomeAmbiguousForOthers()
    {
        var own = Vault(("n1", "A.md", "@C = Valdória ^sym-1\n"), ("n2", "B.md", "@C = Outra ^sym-1\n@C"));
        Assert.Equal("Outra", Read(own, "n2").Trim());        // the note's own declaration wins
        var copy = Vault(("n1", "A.md", "@C = V ^sym-1\n"), ("n2", "Cópia.md", "@C = V ^sym-1\n"), ("n3", "Uso.md", "@C"));
        Assert.Contains(copy.DiagnosticsOf("n3"), x => x.Code == SemanticDiagnosticCode.Ambiguous);
        Assert.NotEqual(copy.Symbols.First().Id, copy.Symbols.Last().Id);   // identity is per note
    }

    [Fact]
    public void MoveDeleteAndRestoreFollowTheNoteId()
    {
        var i = Vault(("n1", "Pers.md", Decl), ("n2", "Cap.md", Use));
        var moved = i.With(new SemanticNote("n1", "Outra/Pasta/Pers.md", Decl));
        Assert.Equal(i.Symbols.Single().Id, moved.Symbols.Single().Id);
        Assert.Contains("Claudio", Read(moved, "n2"));
        var deleted = i.Without("n1");
        Assert.Contains(deleted.DiagnosticsOf("n2"), d => d.Code == SemanticDiagnosticCode.Missing);
        Assert.Contains("@PersonagemA", Read(deleted, "n2"));
        var restored = deleted.With(new SemanticNote("n1", "Pers.md", Decl));
        Assert.Contains("Claudio", Read(restored, "n2"));
    }

    [Fact]
    public void OrdinaryTextEmailsCodeUrlsAndEscapesAreNotReferences()
    {
        var md = "Escreva a ana@exemplo.com ou veja https://medium.com/@autor e `@code`.\n\n```\n@PersonagemA\n```\n\n$@x$ e \\@PersonagemA e [[Nota]] [l](http://a/@PersonagemA)\n";
        var i = Vault(("n1", "Pers.md", Decl), ("n2", "T.md", md));
        Assert.Empty(i.ScanOf("n2").Usages);
        Assert.Equal(md.Replace("\\@PersonagemA", "@PersonagemA"), Read(i, "n2"));
    }

    [Fact]
    public void ReservedMemberAndCallSyntaxIsLeftAsWritten()
    {
        var i = Vault(("n1", "A.md", "@P = x ^sym-1\n@P.Idade e @P(1)\n"));
        Assert.All(i.ScanOf("n1").Usages, u => Assert.NotEqual(SemanticUsageKind.Reference, u.Kind));
        Assert.Contains("@P.Idade e @P(1)", Read(i, "n1"));
    }

    [Fact]
    public void AValueIsTextAndNeverMarkupInTheHtml()
    {
        var i = Vault(("n1", "A.md", "@V = **<b>2*3*4</b>** # x [a](b) $y$ ^sym-1\n"), ("n2", "B.md", "Valor: @V."));
        var html = MarkdownEngine.Render(SemanticText.ForReading(i, "n2", i.Note("n2")!.Text));
        Assert.DoesNotContain("<b>", html);
        Assert.DoesNotContain("<strong>", html);
        Assert.DoesNotContain("<em>", html);
        Assert.Contains("**&lt;b&gt;2*3*4&lt;/b&gt;** # x [a](b) $y$", html);
    }

    [Fact]
    public void ValuesCanMentionOtherReferencesAndQuotesKeepSpaces()
    {
        var i = Vault(("n1", "A.md", "@N = Claudio ^sym-1\n@S = \"  Olá, @N!  \" ^sym-2\n"), ("n2", "B.md", "[@S]"));
        Assert.Equal("[  Olá, Claudio!  ]", Read(i, "n2"));
    }

    [Fact]
    public void ExistingMarkdownIsUntouched()
    {
        var md = "---\ntitulo: x\n---\n# T\n\n- [ ] item\n```calculo\nx = 2\n@y = 3\n```\n==marca== %%c%% {{campo}} $paginas_lidas\n";
        var i = Vault(("n1", "A.md", md));
        Assert.Equal(md, Read(i, "n1"));
        Assert.Empty(i.Symbols);
    }

    [Fact]
    public void AnchorsAreAddedOnlyToDeclarationsAndOnlyOnce()
    {
        var text = "a\n@A = 1\n@B = \"q\" {ia:\"m\"}\n@C = 2 ^sym-x\n";
        var n = 0;
        var once = SemanticAnchors.Ensure(text, () => "sym-n" + n++);
        Assert.Equal("a\n@A = 1 ^sym-n0\n@B = \"q\" ^sym-n1 {ia:\"m\"}\n@C = 2 ^sym-x\n", once);
        Assert.Equal(once, SemanticAnchors.Ensure(once));
        Assert.Equal(["sym-n0", "sym-n1", "sym-x"], EmbedFragments.BlockIds(once));
    }

    [Fact]
    public void ReopeningRebuildsTheSameIdentityFromTheBytes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-sem-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "Pers.md"), Decl);
            File.WriteAllText(Path.Combine(dir, "Cap.md"), Use);
            SemanticIndex Open() => SemanticIndex.Build(Directory.GetFiles(dir, "*.md").Select(f => new SemanticNote(Path.GetFileName(f), f, File.ReadAllText(f))));
            var first = Open();
            var second = Open();   // "closed and reopened"
            Assert.Equal(first.Symbols.Select(s => s.Id), second.Symbols.Select(s => s.Id));
            Assert.Equal(Read(first, "Cap.md"), Read(second, "Cap.md"));
            Assert.Contains("Claudio", Read(second, "Cap.md"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void PublicationsReadTheValuesFromTheStoreAndKeepTheSource()
    {
        var store = new DocumentStore();
        var decl = store.Upsert(new DocumentInput { Path = "Pers.md", Content = Decl });
        var use = store.Upsert(new DocumentInput { Path = "Cap.md", Content = Use });
        using var catalog = new PublicationSourceCatalog(store);
        Assert.Equal("# Capítulo\n\nClaudio chegou à cidade.\n", catalog.Read(new PublicationSourceReference(use.Id))!.Markdown);
        store.Upsert(new DocumentInput { Id = decl.Id, Path = "Pers.md", Content = "@PersonagemA = Helena ^sym-aaaa1111\n" });
        Assert.Contains("Helena chegou", catalog.Read(new PublicationSourceReference(use.Id))!.Markdown);
        Assert.Equal(Use, store.Get(use.Id)!.Content);
    }

    [Fact]
    public void TheHtmlExportShowsTheValue()
    {
        var store = new DocumentStore();
        store.Upsert(new DocumentInput { Path = "Pers.md", Content = Decl });
        var use = store.Upsert(new DocumentInput { Path = "Cap.md", Content = Use });
        using var catalog = new PublicationSourceCatalog(store);
        var html = MarkdownEngine.Render(catalog.Read(new PublicationSourceReference(use.Id))!.Markdown);
        Assert.Contains("Claudio chegou à cidade.", html);
        Assert.DoesNotContain("@PersonagemA", html);
    }

    private static (PublicationSourceCatalog Catalog, PublicationProject Project) Book()
    {
        var store = new DocumentStore();
        store.Upsert(new DocumentInput { Path = "Pers.md", Content = Decl + "@Perigo = <b>*x*</b> & 2*3 ^sym-p\n" });
        var use = store.Upsert(new DocumentInput { Path = "Cap.md", Content = Use + "\n@Perigo e @Fantasma.\n" });
        return (new PublicationSourceCatalog(store), PublicationProject.Create("Livro", use.Id));
    }

    [Fact]
    public void ThePublicationHtmlShowsValuesAsTextAndKeepsWhatIsUnresolved()
    {
        var (catalog, project) = Book();
        using var _ = catalog;
        var html = PublicationHtml.Export(project, catalog).Html;
        Assert.Contains("Claudio chegou à cidade.", html);
        Assert.Contains("&lt;b&gt;*x*&lt;/b&gt; &amp; 2*3 e @Fantasma.", html);
        Assert.DoesNotContain("<em>", html);
        Assert.DoesNotContain("@PersonagemA", html);
    }

    [Fact]
    public async Task TheEpubShowsTheValue()
    {
        var (catalog, project) = Book();
        using var _ = catalog;
        var bytes = await PublicationEpub.ExportAsync(project, catalog, cancellationToken: TestContext.Current.CancellationToken);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes), System.IO.Compression.ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("EPUB/chapter-1.xhtml")!.Open());
        var chapter = reader.ReadToEnd();
        Assert.Contains("Claudio chegou", chapter);
        Assert.DoesNotContain("@PersonagemA", chapter);
        Assert.DoesNotContain("<em>", chapter);
    }

    [Fact]
    public async Task TheDocxShowsTheValue()
    {
        var (catalog, project) = Book();
        using var _ = catalog;
        var result = await PublicationDocx.ExportAsync(project, catalog, null, TestContext.Current.CancellationToken);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(result.Bytes), System.IO.Compression.ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
        var xml = reader.ReadToEnd();
        Assert.Contains("Claudio chegou", xml);
        Assert.DoesNotContain("@PersonagemA", xml);
    }

    private static string AllXml(byte[] bytes)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes), System.IO.Compression.ZipArchiveMode.Read);
        return string.Join("\n", zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal)).Select(e =>
        {
            using var r = new StreamReader(e.Open());
            return r.ReadToEnd();
        }));
    }

    [Fact]
    public async Task TheOdtShowsTheValue()
    {
        var (catalog, project) = Book();
        using var _ = catalog;
        var result = await PublicationOdt.ExportAsync(project, catalog, null, TestContext.Current.CancellationToken);
        var xml = AllXml(result.Bytes);
        Assert.Contains("Claudio chegou", xml);
        Assert.Contains("@Fantasma", xml);
        Assert.DoesNotContain("@PersonagemA", xml);
        Assert.DoesNotContain("@Perigo", xml);
    }

    [Fact]
    public async Task ThePptxShowsTheValue()
    {
        var (catalog, project) = Book();
        using var _ = catalog;
        var result = await PublicationPptx.ExportAsync(project, catalog, null, TestContext.Current.CancellationToken);
        var xml = AllXml(result.Bytes);
        Assert.Contains("Claudio chegou", xml);
        Assert.Contains("@Fantasma", xml);
        Assert.DoesNotContain("@PersonagemA", xml);
    }

    [Fact]
    public void TheSourceViewMarksOnlyDeclarationsAndReferencesWholeNoteAware()
    {
        var i = Vault(("n1", "Pers.md", Decl), ("n2", "Cap.md", "---\ntitulo: @x\n---\n@PersonagemA e @Fantasma e `@PersonagemA` e a@b.com\n\n```\n@PersonagemA\n```\n"));
        var text = i.Note("n2")!.Text;
        var spans = MarkdownSyntax.SemanticSpans(text, i.LookupFor("n2"));
        var marked = spans.Select(s => (text.Substring(s.Start, s.Length), s.Style)).ToList();
        Assert.Equal(2, marked.Count);
        Assert.Contains(marked, m => m.Item1 == "@PersonagemA" && m.Style == MarkdownSyntax.Style.Reference);
        Assert.Contains(marked, m => m.Item1 == "@Fantasma" && m.Style == MarkdownSyntax.Style.Unresolved);
        var decl = MarkdownSyntax.SemanticSpans(Decl, i.LookupFor("n1"));
        Assert.Equal("@PersonagemA", Decl.Substring(decl.Single().Start, decl.Single().Length));
        Assert.Equal(MarkdownSyntax.Style.Declaration, decl.Single().Style);
        Assert.Empty(MarkdownSyntax.SemanticSpans("**negrito** [[link]]", i.LookupFor("n1")));
    }
}
