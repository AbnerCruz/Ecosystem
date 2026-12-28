using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task MobileHome_OneTreeScopedActionsAndStableDestinations() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "numa-home-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "Numa");
            foreach (var path in new[] { "Estudos/Álgebra/Equações", "Estudos/Leituras", "Estudos/Plano de estudos",
                "Viagens/Serra", "Ideias/Jardim", "Receitas/Pão", "Viagens/Roteiro de férias", "Ideias/Caderno de desenhos" })
            {
                var file = Path.Combine(vault, path + ".md");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, path == "Estudos/Leituras"
                    ? "# Clube de leitura\n\nQuinta, às 19h · Biblioteca Central\n\n## Para o encontro\n\n- [x] Escolher o livro do mês\n- [ ] Separar dois trechos\n- [ ] Anotar uma pergunta\n\n## Conversa\n\nO que muda quando outra pessoa conta a mesma história?\n"
                    : "# " + Path.GetFileName(path) + "\n\nAnotações para a próxima semana.");
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-Directory.GetFiles(vault, "*.md", SearchOption.AllDirectories).Length));
            }
            var previousLog = CrashLog.FilePath;
            CrashLog.FilePath = Path.Combine(dir, "errors.log");
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "state.json");
            var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "sel.json")));
            view.Customization.Device = new MemoryDeviceStore();
            var window = new Window { Width = 384, Height = 800, Content = view };
            var home = view.Workspace;
            IEnumerable<Button> Buttons(Control root) => root.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible);
            Button Find(Control root, string label) => Assert.Single(Buttons(root), b => AutomationProperties.GetName(b) == label);
            async Task Tap(Control control)
            {
                var at = Centre(control, window);
                Assert.True(new Rect(window.ClientSize).Contains(at));
                var finger = window.TouchBegin(at, RawInputModifiers.None);
                window.TouchEnd(finger, at, RawInputModifiers.None);
                await Settle(window, view);
            }
            async Task Back()
            {
                Assert.True(view.HandleSystemBack());
                await Settle(window, view);
            }
            try
            {
                window.Show();
                await view.OpenVaultAsync();
                await view.Customization.SetAsync(new System.Text.Json.Nodes.JsonObject { ["tema"] = "escuro" });
                await Settle(window, view);
                Assert.True(home.Search.IsEffectivelyVisible);
                Assert.Equal(["Início", "Novo", "Conta"], Buttons(home).Where(b => Centre(b, window).Y > 740)
                    .OrderBy(b => Centre(b, window).X).Select(b => AutomationProperties.GetName(b)));
                if (view.TipShown is not null)
                {
                    await Tap(Buttons(view).Single(b => b.Content as string == "Entendi"));
                    Assert.Null(view.TipShown);
                }
                var launcher = Find(home, "Ferramentas");
                Assert.IsType<Viewbox>(launcher.Content);
                Assert.True(launcher.Bounds.Width >= 48 && launcher.Bounds.Height >= 48);
                Snapshot(window, "01-inicio.png");
                await Tap(Find(home, "Arquivos"));
                Assert.True(view.NotesOverEditor);
                Assert.False(view.Navigation.IsEffectivelyVisible);
                Assert.DoesNotContain(Buttons(view.Explorer), b => AutomationProperties.GetName(b) is "Nova nota" or "Configurações");
                if (!view.Explorer.IsExpanded("Estudos"))
                    await Tap(view.Explorer.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text == "Estudos"));
                Assert.True(view.Explorer.IsExpanded("Estudos"));
                Snapshot(window, "02-arquivos.png");
                await Tap(Find(view.Explorer, "Opções de Estudos"));
                await UntilDialogSays(view, "Nova nota");
                Assert.Empty(view.Dialogs.GetVisualDescendants().OfType<TextBox>());
                Assert.True(Centre(Find(view.Dialogs, "Mover para a lixeira"), window).Y < 800);
                Snapshot(window, "03-pasta.png");
                await Back();
                await Tap(Find(view.Explorer, "Mais opções"));
                await UntilDialogSays(view, "Ordenar notas");
                Snapshot(window, "10-mais.png");
                await Back();
                await Tap(Find(view.Explorer, "Fechar"));
                Assert.False(view.NotesOverEditor);
                foreach (var (label, title, shot) in new[] { ("Novo", "Criar", "04-criar.png"),
                    ("Ferramentas", "Mapas livres", "05-ferramentas.png"), ("Conta", "Conta e arquivos", "06-conta.png") })
                {
                    await Tap(Find(home, label));
                    await UntilDialogSays(view, title);
                    if (label == "Ferramentas")
                    {
                        Assert.DoesNotContain(Buttons(view.Dialogs), b => AutomationProperties.GetName(b) is "Estudo" or "Mensagens");
                        foreach (var tool in new[] { "Assistente", "Tabelas", "Mapas livres", "Conexões", "Publicações", "Flashcards" })
                        {
                            var tile = Find(view.Dialogs, tool);
                            Assert.Single(tile.GetVisualDescendants().OfType<Viewbox>());
                            Assert.Equal(tool, Assert.Single(tile.GetVisualDescendants().OfType<TextBlock>()).Text);
                            Assert.True(tile.Bounds.Height >= 48);
                        }
                    }
                    if (label == "Conta")
                        Assert.DoesNotContain(view.Dialogs.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains(dir) == true);
                    Snapshot(window, shot);
                    if (label == "Conta")
                    {
                        await Tap(Find(view.Dialogs, "Configurações"));
                        await UntilDialogSays(view, "Personalização");
                        Assert.DoesNotContain(Buttons(view.Dialogs), b => AutomationProperties.GetName(b) is "Importar arquivos" or "Exportar tudo (.zip)" or "Assistente");
                        Assert.DoesNotContain(Buttons(view.Dialogs), b => Name(b).Contains("Diagnóstico de teclado"));
                        Assert.False(view.TouchDebugOn);
                        Snapshot(window, "12-configuracoes.png");
                    }
                    await Back();
                }
                await Tap(Find(home, "Filtros e ordem"));
                await Tap(Find(home, "Ordem"));
                Assert.Equal(Urbe.Core.WorkspaceOrder.Name, home.Order);
                Snapshot(window, "07-filtros.png");
                await Back();
                await Tap(home.Search);
                window.KeyTextInput("Leituras");
                await UiWait.UntilAsync(() => Buttons(home).Any(b => AutomationProperties.GetName(b) == "Buscar no texto das notas"),
                    "busca geral", 3000, () => Avalonia.Threading.Dispatcher.UIThread.RunJobs());
                await Settle(window, view);
                await Tap(Find(home, "Buscar no texto das notas"));
                Assert.Equal("Leituras", view.Search.QuickOpen.Input.Text);
                await Back();
                Assert.False(view.Search.QuickOpen.IsVisible);
                await Tap(Find(home, "Início"));
                Assert.True(string.IsNullOrEmpty(home.Search.Text));
                await Tap(Find(home, "Estudos"));
                Assert.Equal("Estudos", home.Folder);
                Snapshot(window, "08-projeto.png");
                // Back renders the unfiltered folder immediately. A tap spanning the old search
                // debounce must keep its target, even if the dispatcher runs before finger-up.
                home.Search.Text = "Leituras";
                Assert.True(home.Back());
                window.UpdateLayout();
                var note = Find(home, "Leituras");
                var at = Centre(note, window);
                Assert.True(new Rect(window.ClientSize).Contains(at));
                var finger = window.TouchBegin(at, RawInputModifiers.None);
                await Task.Delay(160);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.TouchEnd(finger, at, RawInputModifiers.None);
                await Settle(window, view);
                Assert.Equal("Estudos/Leituras.md", view.Editor.Current?.Path);
                var editor = view.Editor;
                var text = editor.Editor.Text!;
                await Tap(Find(editor, "Leitura"));
                Assert.True(editor.ReadOnly);
                Assert.Equal("Selecionado", AutomationProperties.GetItemStatus(Find(editor, "Leitura")));
                Snapshot(window, "09-nota.png");
                await Tap(view.Navigation.Trigger);
                Assert.True(view.Navigation.IsOpen);
                Snapshot(window, "14-radial.png");
                await Tap(Find(view.Navigation, "Buscar"));
                var bar = editor.FindBar;
                Assert.True(bar.IsVisible);
                Assert.False(bar.Replacement.IsEffectivelyVisible);
                bar.Query.Text = "livro";
                bar.Replacement.Text = "troca";
                bar.Next();
                bar.Replace(true);
                editor.InsertText("bloqueado");
                Assert.Equal(text, editor.Editor.Text);
                await Settle(window, view);
                Snapshot(window, "15-busca.png");
                await Back();
                Assert.True(editor.ReadOnly);
                Assert.Equal(EditorMode.Visual, editor.Mode);
                await Tap(Find(editor, "Edição"));
                Assert.False(editor.ReadOnly);
                var block = text.IndexOf("O que muda", StringComparison.Ordinal);
                await Tap(editor.Surface.BlockView(block)!);
                var field = Assert.IsAssignableFrom<TextBox>(editor.Surface.EditBox);
                field.CaretIndex = field.Text!.TrimEnd().Length;
                window.KeyTextInput(" Anotar uma ideia.");
                await Settle(window, view);
                var draft = editor.Editor.Text!;
                Assert.Contains("Anotar uma ideia.", draft);
                field.CaretIndex = 10;
                field.SelectionStart = 2;
                field.SelectionEnd = 10;
                await Settle(window, view);
                Snapshot(window, "13-edicao.png");
                await Tap(Find(editor, "Fonte"));
                Assert.Equal(EditorMode.Fonte, editor.Mode);
                Assert.Equal(draft, editor.Editor.Text);
                Assert.Equal((block+2,block+10), (editor.Editor.SelectionStart,editor.Editor.SelectionEnd));
                Snapshot(window, "16-fonte.png");
                editor.Editor.CaretIndex = block + 6;
                editor.Editor.SelectionStart = block + 2;
                editor.Editor.SelectionEnd = block + 6;
                await Tap(Find(editor, "Leitura"));
                Assert.True(editor.ReadOnly);
                await Tap(Find(editor, "Edição"));
                Assert.Equal(draft, editor.Editor.Text);
                Assert.Equal((2,6), (editor.Surface.EditBox!.SelectionStart,editor.Surface.EditBox.SelectionEnd));
                editor.FinishWriting();
                await Settle(window, view);
                await Tap(Find(view.Editor, "Mais ações"));
                await UntilDialogSays(view, "Fixar referência");
                Assert.Contains(view.Dialogs.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == editor.Statistics);
                Snapshot(window, "11-acoes.png");
                await Back();
                await view.Editor.BackAsync();
                await Settle(window, view);
                Assert.Equal("Estudos", home.Folder);
                await Tap(Find(home, "Início"));
                Assert.Equal("", home.Folder);
                return true;
            }
            finally
            {
                window.Close();
                ResetTheme(view);
                UrbeApp.LocalStatePath = previous;
                CrashLog.FilePath = previousLog;
                Directory.Delete(dir, true);
            }
        }, CancellationToken.None));
}
