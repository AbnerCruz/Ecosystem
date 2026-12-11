using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client.Ui;
using Urbe.Core.Data.Typed;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    private static TextBox FieldNamed(Control root, string name) =>
        root.GetLogicalDescendants().OfType<TextBox>().First(t => AutomationProperties.GetName(t) == name);

    private static void Commit(TextBox box)
    {
        box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Dispatcher.UIThread.RunJobs();
    }

    private static Task Pump() => Task.Run(() => { });

    /// <summary>
    /// A minimal typed table (ADR-0055): create a table with typed columns, add and edit rows through the view (typed
    /// operations on the store), refuse a wrong type in words, and see everything again after reopening the store.
    /// URBE_CAPTURE=dir saves phone and desktop pictures.
    /// </summary>
    [Fact]
    public async Task TypedDataTable_CreatesAddsEditsAndSurvivesReopening() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-typeddata-" + Guid.NewGuid().ToString("N"));
        var store = FileTypedDataStore.Open(dir);
        var view = new TypedDataTableView(store);
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        try
        {
            FieldNamed(view, "Nome da tabela").Text = "Compras";
            FieldNamed(view, "Colunas").Text = "Item:texto, Preço:número, Qtd:número, Pago:sim/não, Dia:data, Total=Preço*Qtd";
            ClickButtonWithText(view, "Criar tabela");
            Assert.Null(view.Error);
            var def = store.GetType("Compras")!;
            Assert.Equal([FieldKind.Text, FieldKind.Number, FieldKind.Number, FieldKind.Boolean, FieldKind.Date, FieldKind.Derived], def.Fields.Select(f => f.Kind));

            FieldNamed(view, "Novo Item").Text = "Caneta";
            FieldNamed(view, "Novo Preço").Text = "12,5";
            FieldNamed(view, "Novo Qtd").Text = "4";
            FieldNamed(view, "Novo Pago").Text = "sim";
            FieldNamed(view, "Novo Dia").Text = "10/12/2026";
            ClickButtonWithText(view, "Adicionar linha");
            Assert.Null(view.Error);
            var row = Assert.Single(store.List("Compras"));
            Assert.Equal(12.5, row.Values["Preço"]!.GetValue<double>());
            Assert.True(row.Values["Pago"]!.GetValue<bool>());
            Assert.Equal("2026-12-10", row.Values["Dia"]!.GetValue<string>());
            Assert.Equal(50, row.Values["Total"]!.GetValue<double>());
            Assert.Equal("50", FieldNamed(view, "Total, linha 1").Text);   // derived: shown, never typed

            // a wrong type is refused in words and nothing is written
            FieldNamed(view, "Novo Preço").Text = "abc";
            FieldNamed(view, "Novo Item").Text = "Lápis";
            ClickButtonWithText(view, "Adicionar linha");
            Assert.Contains("Preço", view.Error);
            Assert.Single(store.List("Compras"));

            // edit a cell: Enter commits, as an Update on the row's revision
            var cell = FieldNamed(view, "Preço, linha 1");
            Assert.Equal("12,5", cell.Text);
            cell.Text = "20";
            Commit(cell);
            Assert.Null(view.Error);
            Assert.Equal(20, store.List("Compras").Single().Values["Preço"]!.GetValue<double>());
            Assert.Equal(80, store.List("Compras").Single().Values["Total"]!.GetValue<double>());
            Assert.Equal("80", FieldNamed(view, "Total, linha 1").Text);

            Capture(window, "typeddata-phone.png");
            window.Width = 1100; window.Height = 700;
            for (int i = 0; i < 5; i++) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            Capture(window, "typeddata-desktop.png");
            window.Close();

            // reopening: another store over the same directory shows the same table and rows
            store.Dispose();
            using var again = FileTypedDataStore.Open(dir);
            var view2 = new TypedDataTableView(again);
            var window2 = new Window { Width = 412, Height = 860, Content = view2 };
            window2.Show();
            Assert.Equal("Compras", view2.Selected);
            Assert.Equal("20", FieldNamed(view2, "Preço, linha 1").Text);
            Assert.Equal("Caneta", FieldNamed(view2, "Item, linha 1").Text);
            Assert.Equal("sim", FieldNamed(view2, "Pago, linha 1").Text);
            Assert.Equal("80", FieldNamed(view2, "Total, linha 1").Text);

            // a stale row (changed elsewhere) is a conflict shown in words, then the view reloads
            var stale = FieldNamed(view2, "Preço, linha 1");
            again.Commit([DataOp.Update("Compras", again.List("Compras")[0].Id, again.List("Compras")[0].Revision, new Dictionary<string, object?> { ["Preço"] = 30.0 })]);
            stale.Text = "40";
            Commit(stale);
            Assert.NotNull(view2.Error);
            Assert.Equal("30", FieldNamed(view2, "Preço, linha 1").Text);
            window2.Close();
            await Pump();
            return true;
        }
        finally { store.Dispose(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));

    /// <summary>Required (Nome*), unique (Código!) and Reference (Cliente>Clientes) columns declared from the spec text; violations are said in words and write nothing.</summary>
    [Fact]
    public async Task TypedDataTable_ConstraintsRequiredUniqueReferenceViolateInWordsAndPersist() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-typeddata-" + Guid.NewGuid().ToString("N"));
        var store = FileTypedDataStore.Open(dir);
        var view = new TypedDataTableView(store);
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        try
        {
            // a bad spec writes nothing
            FieldNamed(view, "Nome da tabela").Text = "Pedidos";
            FieldNamed(view, "Colunas").Text = "Item:texto, Cliente>Clientes";
            ClickButtonWithText(view, "Criar tabela");
            Assert.Contains("referenciada", view.Error);
            Assert.Empty(store.Types);

            FieldNamed(view, "Nome da tabela").Text = "Clientes";
            FieldNamed(view, "Colunas").Text = "Nome*:texto, Código!:texto";
            ClickButtonWithText(view, "Criar tabela");
            Assert.Null(view.Error);
            var clientes = store.GetType("Clientes")!;
            Assert.True(clientes.Fields[0].Required && !clientes.Fields[0].Unique);
            Assert.True(clientes.Fields[1].Unique && !clientes.Fields[1].Required);

            // required: an empty row is refused, nothing written
            ClickButtonWithText(view, "Adicionar linha");
            Assert.Contains("obrigatório", view.Error);
            Assert.Empty(store.List("Clientes"));

            FieldNamed(view, "Novo Nome").Text = "Ana";
            FieldNamed(view, "Novo Código").Text = "A1";
            ClickButtonWithText(view, "Adicionar linha");
            Assert.Null(view.Error);
            FieldNamed(view, "Novo Nome").Text = "Bruno";
            FieldNamed(view, "Novo Código").Text = "B2";
            ClickButtonWithText(view, "Adicionar linha");
            Assert.Equal(2, store.List("Clientes").Count);

            // unique: a duplicate is refused in words, on add and on edit
            FieldNamed(view, "Novo Nome").Text = "Carla";
            FieldNamed(view, "Novo Código").Text = "A1";
            ClickButtonWithText(view, "Adicionar linha");
            Assert.Contains("duplicado", view.Error);
            Assert.Equal(2, store.List("Clientes").Count);
            // rows are listed by id, so find each person's line instead of assuming insertion order
            int Line(string who) => store.List("Clientes").ToList().FindIndex(r => r.Values["Nome"]!.GetValue<string>() == who) + 1;
            var dup = FieldNamed(view, $"Código, linha {Line("Bruno")}");
            dup.Text = "A1";
            Commit(dup);
            Assert.Contains("duplicado", view.Error);
            Assert.Equal("B2", FieldNamed(view, $"Código, linha {Line("Bruno")}").Text);   // reloaded with the stored value
            // required on edit: blanking is refused
            var nome = FieldNamed(view, $"Nome, linha {Line("Ana")}");
            nome.Text = "";
            Commit(nome);
            Assert.Contains("obrigatório", view.Error);
            Assert.Equal("Ana", FieldNamed(view, $"Nome, linha {Line("Ana")}").Text);

            // reference column, chosen by the name of the row of the other table
            FieldNamed(view, "Nome da tabela").Text = "Pedidos";
            FieldNamed(view, "Colunas").Text = "Item*:texto, Cliente*>Clientes";
            ClickButtonWithText(view, "Criar tabela");
            Assert.Null(view.Error);
            var cliente = store.GetType("Pedidos")!.Fields[1];
            Assert.Equal((FieldKind.Reference, "Clientes", true), (cliente.Kind, cliente.RefType, cliente.Required));

            FieldNamed(view, "Novo Item").Text = "Caneta";
            FieldNamed(view, "Novo Cliente").Text = "Zé";
            ClickButtonWithText(view, "Adicionar linha");
            Assert.Contains("não achei", view.Error);
            Assert.Empty(store.List("Pedidos"));
            FieldNamed(view, "Novo Cliente").Text = "bruno";
            ClickButtonWithText(view, "Adicionar linha");
            Assert.Null(view.Error);
            var bruno = store.List("Clientes").Single(r => r.Values["Nome"]!.GetValue<string>() == "Bruno");
            Assert.Equal(bruno.Id, store.List("Pedidos").Single().Values["Cliente"]!.GetValue<string>());
            Assert.Equal("Bruno", FieldNamed(view, "Cliente, linha 1").Text);   // the person sees the name, not the id

            Capture(window, "typeddata-constraints-phone.png");
            window.Width = 1100; window.Height = 700;
            for (int i = 0; i < 5; i++) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            Capture(window, "typeddata-constraints-desktop.png");
            window.Width = 412; window.Height = 860;

            // a referenced row cannot be deleted; the refusal is in words
            view.Select("Clientes");
            Assert.False(view.DeleteRow(bruno.Id, bruno.Revision));
            Assert.Contains("ainda é usada", view.Error);
            Assert.Equal(2, store.List("Clientes").Count);

            // a stale revision reloads
            var ana = store.List("Clientes").Single(r => r.Values["Nome"]!.GetValue<string>() == "Ana");
            store.Commit([DataOp.Update("Clientes", ana.Id, ana.Revision, new Dictionary<string, object?> { ["Nome"] = "Ana M." })]);
            Assert.False(view.EditCell(ana.Id, ana.Revision, "Nome", "Outra"));
            Assert.Contains("mudou em outro lugar", view.Error);
            Assert.Equal("Ana M.", FieldNamed(view, $"Nome, linha {Line("Ana M.")}").Text);
            window.Close();

            // persistence: reopening keeps constraints and the reference
            store.Dispose();
            using var again = FileTypedDataStore.Open(dir);
            var view2 = new TypedDataTableView(again);
            var window2 = new Window { Width = 412, Height = 860, Content = view2 };
            window2.Show();
            Assert.True(again.GetType("Clientes")!.Fields[0].Required);
            Assert.True(again.GetType("Clientes")!.Fields[1].Unique);
            view2.Select("Pedidos");
            Assert.Equal("Bruno", FieldNamed(view2, "Cliente, linha 1").Text);
            window2.Close();
            await Pump();
            return true;
        }
        finally { store.Dispose(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("URBE_CAPTURE") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        for (int i = 0; i < 5; i++) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }
        window.CaptureRenderedFrame()!.Save(Path.Combine(dir, name), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
}
