using System.Text.Json.Nodes;
using Urbe.Core.Data;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Tests.Data;

/// <summary>P22 (#1113): a note's ```dados block reads a typed table of the user's database (<c>fonte: tabela:Estoque</c>) and follows its fields.</summary>
public sealed class TypedTableInNoteTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "urbe-p22-" + Guid.NewGuid().ToString("N"));
    readonly List<IDisposable> _open = [];
    public void Dispose() { foreach (var o in _open) o.Dispose(); try { Directory.Delete(_root, true); } catch { } }

    static IReadOnlyDictionary<string, object?> V(params (string, object?)[] kv) => kv.ToDictionary(k => k.Item1, k => k.Item2);

    FileTypedDataStore Stock()
    {
        var s = FileTypedDataStore.Open(Path.Combine(_root, "db")); _open.Add(s);
        s.Commit([DataOp.CreateType(new TypeDef("Estoque", 1, [
            new("Item", FieldKind.Text, Required: true), new("Preco", FieldKind.Number), new("Qtd", FieldKind.Number),
            new("Total", FieldKind.Derived, Expression: "Preco * Qtd")])),
            DataOp.Insert("Estoque", V(("Item", "Parafuso, aço"), ("Preco", 0.5), ("Qtd", 100)), id: "e1"),
            DataOp.Insert("Estoque", V(("Item", "Porca \"M4\""), ("Preco", 0.25), ("Qtd", 40)), id: "e2")]);
        return s;
    }

    static string? Reader(ITypedDataStore s, string path) => TypedTableSource.TryRead(s, path);

    [Fact]
    public void TheTableIsReadAsTheNoteSeesIt_WithDerivedFieldsAndQuotedText()
    {
        using var db = Stock();
        var result = DataBlock.Run("fonte: tabela:Estoque\nordenar Item", p => Reader(db, p));

        Assert.Equal(["Item", "Preco", "Qtd", "Total"], result.Table.Columns);
        Assert.Equal(2, result.Table.Rows.Count);
        Assert.Contains(result.Table.Rows, r => r.Any(c => c.Text == "Parafuso, aço"));
        Assert.Contains(result.Table.Rows, r => r.Any(c => c.Text == "Porca \"M4\""));
    }

    [Fact]
    public void AFieldEditShowsInTheNextRead_AndANoteNeverHoldsACopy()
    {
        using var db = Stock();
        const string block = "fonte: tabela:Estoque\nresumo";
        string Sum() => string.Join("|", DataBlock.Run(block, p => Reader(db, p)).Table.Rows.Select(r => string.Join(",", r.Select(c => c.Text))));
        var before = Sum();

        var e1 = db.Get("Estoque", "e1")!;
        db.Commit([DataOp.Update("Estoque", "e1", e1.Revision, V(("Qtd", 7)))]);

        Assert.NotEqual(before, Sum());
        Assert.Contains("47", Sum());   // 7 + 40
    }

    [Fact]
    public void AMissingTable_IsAClearMessage_NotAnEmptyResult()
    {
        using var db = Stock();
        var error = Assert.Throws<InvalidDataException>(() => DataBlock.Run("fonte: tabela:Nao existe", p => Reader(db, p)));
        Assert.Contains("Nao existe", error.Message);
    }

    [Fact]
    public void OnlyTheTablePrefixIsATableSource_AFileNamedLikeItStillReadsAsAFile()
    {
        using var db = Stock();
        Assert.Null(TypedTableSource.TryRead(db, "Planilhas/gastos.csv"));
        Assert.Null(TypedTableSource.TryRead(db, "Estoque"));
        Assert.NotNull(TypedTableSource.TryRead(db, "tabela:Estoque"));
        Assert.NotNull(TypedTableSource.TryRead(db, "Tabela: Estoque "));
    }
}
