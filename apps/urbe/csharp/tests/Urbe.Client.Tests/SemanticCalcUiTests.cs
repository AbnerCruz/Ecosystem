using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;
using Urbe.Core.Semantics;

namespace Urbe.Client.Tests;

/// <summary>
/// Numa Dynamic: a ```calculo block reads <c>@Nome</c> numbers, the reading shows the result, the Inspector lists the blocks that
/// read a value and the diagnostics of the ones that cannot. Headless over the real vault session; not DEVICE.
/// </summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task SemanticCalc_ReadingShowsTheResultAndTheInspectorListsTheBlocksAndTheProblems() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-semcalc-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            const string decl = "# Dados\n\n@Preco = 12,5 ^sym-pppp1111\n@Qtd = 4 ^sym-qqqq2222\n@Texto = abc ^sym-tttt3333\n";
            const string conta = "# Conta\n\n```calculo\ntotal = @Preco * @Qtd\ntotal + 1\n@Texto + 1\n@Fantasma * 2\n```\n";
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                foreach (var (w, h, tag) in new[] { (412.0, 860.0, "phone"), (1100.0, 760.0, "desktop") })
                {
                    File.WriteAllText(Path.Combine(vault, "Dados.md"), decl);
                    File.WriteAllText(Path.Combine(vault, "Conta.md"), conta);
                    var (view, window) = await OpenSemanticVaultAsync(dir, vault, w, h);
                    var contaBytes = File.ReadAllBytes(Path.Combine(vault, "Conta.md"));
                    view.OpenNoteByPath("Conta.md");
                    view.Editor.ReadOnly = true;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();

                    // reading: each line with its computed result; the bad ones say so, nothing crashes
                    var block = view.Editor.Surface.GetVisualDescendants().OfType<Urbe.Client.Ui.CalcBlockView>().Single();
                    Assert.Equal("total = 50", block.Lines[0].Result);
                    Assert.Equal("51", block.Lines[1].Result);
                    Assert.False(block.Lines[2].Ok);
                    Assert.Contains("@Texto", block.Lines[2].Error);
                    Assert.False(block.Lines[3].Ok);
                    Assert.Contains("@Fantasma", block.Lines[3].Error);
                    await Pump(30);
                    Snapshot(window, $"native-semantic-calc-reading-{tag}.png");

                    // the Inspector of a name read by the block: the block is listed, read-only
                    view.ShowSemanticInspector("Preco");
                    var panel = view.Editor.SemanticInspector;
                    var calc = Assert.Single(panel.Inspection!.CalcConsumers);
                    Assert.Equal(1, calc.Block);
                    Assert.Contains(panel.Lines, l => l.StartsWith("BLOCOS DE CÁLCULO · 1"));
                    Assert.Contains(panel.Lines, l => l.Contains("total = @Preco * @Qtd"));
                    await Pump(30);
                    Snapshot(window, $"native-semantic-calc-inspector-{tag}.png");

                    // and of the ones the block cannot use: a diagnostic, never a crash
                    view.ShowSemanticInspector("Texto");
                    Assert.Contains(panel.Inspection!.Diagnostics, d => d.Code == SemanticDiagnosticCode.CalcNotNumeric);
                    Assert.Contains(panel.Lines, l => l.Contains("não é um número"));
                    await Pump(30);
                    Snapshot(window, $"native-semantic-calc-diagnostic-{tag}.png");
                    view.ShowSemanticInspector("Fantasma");
                    Assert.Contains(panel.Inspection!.Diagnostics, d => d.Code == SemanticDiagnosticCode.Missing);

                    // changing @Preco refreshes the reading of the block that reads it
                    var start = view.SemanticRefreshes;
                    await view.Mutations.ApplyAsync(new Urbe.Core.Mutation.NoteMutation("Dados.md", decl.Replace("12,5", "20"), Urbe.Core.Mutation.MutationActor.Person));
                    await UntilNotesSaved(view);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Assert.True(view.SemanticRefreshes.Reading > start.Reading);
                    block = view.Editor.Surface.GetVisualDescendants().OfType<Urbe.Client.Ui.CalcBlockView>().Single();
                    Assert.Equal("total = 80", block.Lines[0].Result);

                    // reading never wrote the note that holds the block
                    Assert.Equal(contaBytes, File.ReadAllBytes(Path.Combine(vault, "Conta.md")));
                    window.Close();
                }
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
