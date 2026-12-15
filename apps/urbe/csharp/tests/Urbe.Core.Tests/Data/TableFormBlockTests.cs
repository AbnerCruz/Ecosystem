using Urbe.Core.Data;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Tests.Data;

/// <summary>P23-a (#1113): a ```formulario block of a note adds ONE row to the typed table it names, validated by the table's own schema.</summary>
public sealed class TableFormBlockTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "urbe-form-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    FileTypedDataStore Stock()
    {
        var s = FileTypedDataStore.Open(_dir);
        s.Commit([DataOp.CreateType(new TypeDef("Estoque", 1, [
            new("Item", FieldKind.Text, Required: true), new("Qtd", FieldKind.Number), new("Recebido", FieldKind.Date),
            new("Ativo", FieldKind.Boolean), new("Total", FieldKind.Derived, Expression: "Qtd * 2")]))]);
        return s;
    }

    [Theory]
    [InlineData("destino: tabela:Estoque", "Estoque")]
    [InlineData("  Destino : Tabela: Estoque \n// comentario", "Estoque")]
    public void TheBlockNamesItsTable(string code, string table) => Assert.Equal(table, TableFormBlock.Parse(code)!.Table);

    [Theory]
    [InlineData("")]
    [InlineData("fonte: tabela:Estoque")]
    [InlineData("destino: Planilhas/gastos.csv")]
    public void ABlockWithoutATableDestination_IsNotAForm(string code) => Assert.Null(TableFormBlock.Parse(code));

    [Fact]
    public void TheFieldsAreTheTablesStoredFields_DerivedOnesAreLeftOut()
    {
        using var db = Stock();
        Assert.Equal(["Item", "Qtd", "Recebido", "Ativo"], TableFormBlock.Fields(db, "Estoque")!.Select(f => f.Name));
        Assert.Null(TableFormBlock.Fields(db, "Nao existe"));
    }

    [Fact]
    public void SavingAddsExactlyOneRow_WithTypedValues_AndTheDerivedFieldFollows()
    {
        using var db = Stock();
        var result = TableFormBlock.Submit(db, "Estoque", new Dictionary<string, string> { ["Item"] = "Parafuso", ["Qtd"] = "12,5", ["Recebido"] = "05/11/2026", ["Ativo"] = "sim" });

        Assert.True(result.Saved, result.Message);
        var row = Assert.Single(db.List("Estoque"));
        Assert.Equal(result.RowId, row.Id);
        Assert.Equal("Parafuso", row.Values["Item"]!.GetValue<string>());
        Assert.Equal(12.5, row.Values["Qtd"]!.GetValue<double>());
        Assert.Equal("2026-11-05", row.Values["Recebido"]!.GetValue<string>());
        Assert.True(row.Values["Ativo"]!.GetValue<bool>());
        Assert.Equal(25.0, row.Values["Total"]!.GetValue<double>());
    }

    [Fact]
    public void ABadValueIsSaidPerField_AndNothingIsWritten()
    {
        using var db = Stock();
        var result = TableFormBlock.Submit(db, "Estoque", new Dictionary<string, string> { ["Item"] = "Parafuso", ["Qtd"] = "doze", ["Recebido"] = "ontem" });

        Assert.False(result.Saved);
        Assert.Contains("Qtd", result.Errors.Keys);
        Assert.Contains("Recebido", result.Errors.Keys);
        Assert.Empty(db.List("Estoque"));
    }

    [Fact]
    public void ARequiredFieldLeftEmpty_IsRefused_AndNothingIsWritten()
    {
        using var db = Stock();
        var result = TableFormBlock.Submit(db, "Estoque", new Dictionary<string, string> { ["Item"] = "  ", ["Qtd"] = "3" });

        Assert.False(result.Saved);
        Assert.Contains("Item", result.Errors.Keys);
        Assert.Empty(db.List("Estoque"));
    }

    [Fact]
    public void AMissingTable_IsUnavailable_NotInvented()
    {
        using var db = Stock();
        var result = TableFormBlock.Submit(db, "Nao existe", new Dictionary<string, string> { ["x"] = "1" });
        Assert.False(result.Saved);
        Assert.Contains("Nao existe", result.Message);
    }

    [Fact]
    public void OnlyTheNamedTableIsWritten_AFieldThatIsNotInItIsRefused()
    {
        using var db = Stock();
        var result = TableFormBlock.Submit(db, "Estoque", new Dictionary<string, string> { ["Item"] = "A", ["Total"] = "999", ["Fantasma"] = "1" });
        Assert.False(result.Saved);
        Assert.Contains("Fantasma", result.Errors.Keys);
        Assert.Empty(db.List("Estoque"));
    }

    [Fact]
    public void AllFieldsEmpty_IsNotARow_EvenWhenNothingIsRequired()
    {
        using var db = FileTypedDataStore.Open(_dir);
        db.Commit([DataOp.CreateType(new TypeDef("Livre", 1, [new("A", FieldKind.Text), new("N", FieldKind.Number)]))]);

        var result = TableFormBlock.Submit(db, "Livre", new Dictionary<string, string> { ["A"] = "", ["N"] = "   " });

        Assert.False(result.Saved);
        Assert.Contains("Preencha", result.Message);
        Assert.Empty(db.List("Livre"));
    }

    FileTypedDataStore WithClients()
    {
        var s = FileTypedDataStore.Open(_dir);
        s.Commit([DataOp.CreateType(new TypeDef("Clientes", 1, [new("Nome", FieldKind.Text, Required: true)])),
            DataOp.CreateType(new TypeDef("Pedidos", 1, [new("Cliente", FieldKind.Reference, Required: true, RefType: "Clientes"), new("Valor", FieldKind.Number)])),
            DataOp.Insert("Clientes", new Dictionary<string, object?> { ["Nome"] = "Ana" }, id: "c1"),
            DataOp.Insert("Clientes", new Dictionary<string, object?> { ["Nome"] = "Bia" }, id: "c2"),
            DataOp.Insert("Clientes", new Dictionary<string, object?> { ["Nome"] = "Bia" }, id: "c3")]);
        return s;
    }

    [Fact]
    public void AReferenceFieldIsFilledWithTheNameOfTheRowItPointsTo()
    {
        using var db = WithClients();
        var result = TableFormBlock.Submit(db, "Pedidos", new Dictionary<string, string> { ["Cliente"] = " ana ", ["Valor"] = "10" });

        Assert.True(result.Saved, result.Message);
        Assert.Equal("c1", Assert.Single(db.List("Pedidos")).Values["Cliente"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Zeca", "Zeca")]       // none
    [InlineData("Bia", "mais de uma")]  // two rows with that name: the person must say which
    public void ANameThatPointsToNoRowOrToTwo_IsSaidOnTheField_AndNothingIsWritten(string name, string said)
    {
        using var db = WithClients();
        var result = TableFormBlock.Submit(db, "Pedidos", new Dictionary<string, string> { ["Cliente"] = name });

        Assert.False(result.Saved);
        Assert.Contains(said, result.Errors["Cliente"]);
        Assert.Empty(db.List("Pedidos"));
    }

    [Fact]
    public void TheIdOfARowIsAlsoAccepted_ForTheTwoWithTheSameName()
    {
        using var db = WithClients();
        Assert.True(TableFormBlock.Submit(db, "Pedidos", new Dictionary<string, string> { ["Cliente"] = "c3" }).Saved);
    }

    [Fact]
    public void TheOptionsOfAReference_LabelByName_TellTwoEqualNamesApart_AndKeepTheStableId()
    {
        var db = WithClients();
        var field = TableFormBlock.Fields(db, "Pedidos")!.Single(f => f.Name == "Cliente");
        var options = TableFormBlock.Options(db, field);
        Assert.Equal(3, options.Count);
        Assert.Contains(options, o => o.Id == "c1" && o.Label == "Ana");
        var bias = options.Where(o => o.Id is "c2" or "c3").ToList();
        Assert.Equal(2, bias.Select(o => o.Label).Distinct().Count());
        Assert.All(bias, o => Assert.StartsWith("Bia · código ", o.Label));
        Assert.Empty(TableFormBlock.Options(db, TableFormBlock.Fields(db, "Pedidos")!.Single(f => f.Name == "Valor")));
    }
}
