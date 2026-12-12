using Urbe.Core.Data;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Tests.Data;

/// <summary>P21/P22 (#1113): a real export (HTML and .docx) of a note whose ```dados block uses a variable in its steps and a typed table as its source.</summary>
public sealed class PublicationWithVariablesAndTablesTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "urbe-pubvt-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task TheExportShowsTheRowsTheVariableLetsThrough_FromATypedTable()
    {
        using var db = FileTypedDataStore.Open(_dir);
        db.Commit([DataOp.CreateType(new TypeDef("Gastos", 1, [new("Item", FieldKind.Text), new("Valor", FieldKind.Number)])),
            DataOp.Insert("Gastos", new Dictionary<string, object?> { ["Item"] = "Cafe", ["Valor"] = 5 }, id: "g1"),
            DataOp.Insert("Gastos", new Dictionary<string, object?> { ["Item"] = "Aluguel", ["Valor"] = 900 }, id: "g2")]);

        var store = new DocumentStore();
        store.Upsert(new DocumentInput { Path = "Regras.md", Content = "# Regras\n\n@Corte = 100 ^sym-aaaa1111\n" });
        var note = store.Upsert(new DocumentInput { Path = "Rel.md", Content = "# Relatório\n\n```dados\nfonte: tabela:Gastos\nfiltrar Valor > @Corte\n```\n" });
        using var catalog = new PublicationSourceCatalog(store);
        var project = PublicationProject.Create("Rel", note.Id);
        Func<string, string?> data = p => TypedTableSource.TryRead(db, p);
        Assert.Equal(["tabela:Gastos"], DataBlock.Sources(note.Content));

        var html = PublicationHtml.Export(project, catalog, data).Html;
        Assert.Contains("Aluguel", html);
        Assert.DoesNotContain("Cafe", html);

        var docx = await PublicationDocx.ExportAsync(project, catalog, cancellationToken: TestContext.Current.CancellationToken, data: data);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docx.Bytes));
        using var r = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
        var xml = r.ReadToEnd();
        Assert.Contains("Aluguel", xml);
        Assert.DoesNotContain("Cafe", xml);
        Assert.Equal("# Relatório\n\n```dados\nfonte: tabela:Gastos\nfiltrar Valor > @Corte\n```\n", store.Get(note.Id)!.Content);   // the note keeps source, steps and variable
    }
}
