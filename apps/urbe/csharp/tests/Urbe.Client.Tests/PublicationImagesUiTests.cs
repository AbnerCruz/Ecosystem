using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    /// <summary>CST-162: the exported HTML carries the vault's images (its policy allows only data: images).</summary>
    [Fact]
    public async Task Publication_HtmlExportEmbedsVaultImages() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
        var dir = Path.Combine(Path.GetTempPath(), "urbe-pubimg-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(Path.Combine(vault, "Imagens"));
        File.WriteAllText(Path.Combine(vault, "Mapa.md"), "# Mapa\n\nVeja:\n\n![[mapa.png]]\n");
        File.WriteAllBytes(Path.Combine(vault, "Imagens", "mapa.png"), Convert.FromBase64String(Png));
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        try
        {
            await view.OpenVaultAsync();
            await Settle(window, view);
            var create = view.CreatePublicationAsync("Mapa.md");
            Dispatcher.UIThread.RunJobs();
            view.Dialogs.GetLogicalDescendants().OfType<TextBox>().First().Text = "Atlas";
            ClickButtonWithText(view.Dialogs, "Criar");
            await create;
            await Settle(window, view);
            string? html = null;
            view.SavePageFile = (_, bytes) => { html = System.Text.Encoding.UTF8.GetString(bytes); return Task.FromResult<bool?>(true); };
            await view.ExportPublicationHtmlAsync();
            Assert.NotNull(html);
            Assert.Contains("<img src=\"data:image/png;base64," + Png + "\" alt=\"mapa\">", html); // found by name in Imagens/
            // the same picture in a Word file
            byte[]? docx = null;
            view.SavePageFile = (_, bytes) => { docx = bytes; return Task.FromResult<bool?>(true); };
            var export = view.ExportPublicationOfficeAsync("docx");
            for (int i = 0; i < 300 && !export.IsCompleted; i++) { if (view.Dialogs.IsOpen) ClickButtonWithText(view.Dialogs, "Ok"); await Task.Delay(5); Dispatcher.UIThread.RunJobs(); }
            await export;
            Assert.NotNull(docx);
            using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(docx!));
            Assert.Contains(archive.Entries, e => e.FullName.StartsWith("word/media/image", StringComparison.Ordinal));
            return true;
        }
        finally { window.Close(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));

    [Theory]
    [InlineData("html")]
    [InlineData("zip")]
    [InlineData("print")]
    public async Task Publication_MissingVaultImageCancelsOutput(string output) => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var previousPrinter = ContentViewers.Printer;
        var dir = Path.Combine(Path.GetTempPath(), "urbe-missingimg-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Fonte.md"), "# Fonte\n\n![[sumiu.png]]\n");
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        try
        {
            await view.OpenVaultAsync();
            await Settle(window, view);
            var create = view.CreatePublicationAsync("Fonte.md");
            Dispatcher.UIThread.RunJobs();
            view.Dialogs.GetLogicalDescendants().OfType<TextBox>().First().Text = "Livro";
            ClickButtonWithText(view.Dialogs, "Criar");
            await create;
            await Settle(window, view);
            bool saved = false;
            view.SavePageFile = (_, _) => { saved = true; return Task.FromResult<bool?>(true); };
            ContentViewers.Printer = (_, _, _) => { saved = true; return Task.CompletedTask; };
            var task = output switch
            {
                "html" => view.ExportPublicationHtmlAsync(),
                "zip" => view.ExportPublicationPackageAsync(),
                _ => view.PrintPublicationAsync()
            };
            for (int i = 0; i < 300 && !task.IsCompleted && !view.Dialogs.IsOpen; i++) { await Task.Delay(5); Dispatcher.UIThread.RunJobs(); }
            var texts = view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            if (view.Dialogs.IsOpen) ClickButtonWithText(view.Dialogs, "Ok");
            await task;
            Assert.False(saved);
            Assert.Contains(texts, t => t.Contains("sumiu.png", StringComparison.Ordinal));
            Assert.Null(view.PublicationsStudio!.Project!.LastExport);
            return true;
        }
        finally { ContentViewers.Printer = previousPrinter; window.Close(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));

    /// <summary>CST-153: saving a note that feeds a publication names it, once per session.</summary>
    [Fact]
    public async Task Publication_SavingASourceNamesTheAffectedPublication() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-pubaffected-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Fonte.md"), "# Fonte\n\nTexto.\n\n## Parte dois\n\nMais.\n");
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        try
        {
            await view.OpenVaultAsync();
            await Settle(window, view);
            var create = view.CreatePublicationAsync("Fonte.md");
            Dispatcher.UIThread.RunJobs();
            view.Dialogs.GetLogicalDescendants().OfType<TextBox>().First().Text = "Livro";
            ClickButtonWithText(view.Dialogs, "Criar");
            await create;
            await Settle(window, view);
            view.OpenNoteByPath("Fonte.md");
            await Settle(window, view);
            view.Editor.SetMode(EditorMode.Fonte);
            view.Editor.Editor.Text = "# Fonte\n\nTexto novo.\n";
            Assert.True(await view.Editor.SaveAsync());
            Assert.Equal("Esta nota alimenta a publicação Livro. A mudança entra na próxima exportação.", view.Editor.NoticeText);
            // a passage the publication takes is removed: a warning, at once
            await view.FlushPendingAsync(); // the notes' ids are on disk before the vault is read again
            File.WriteAllText(Path.Combine(vault, "Publicações", "Trecho.publication.json"),
                Urbe.Core.PublicationProjectCodec.Serialize(Urbe.Core.PublicationProject.Create("Trecho")
                    .AddSource(new Urbe.Core.PublicationSourceReference(view.Documents!.Get("Fonte.md")!.Id, "Parte dois"))));
            await view.OpenVaultAsync();
            await Settle(window, view);
            view.OpenNoteByPath("Fonte.md");
            await Settle(window, view);
            view.Editor.SetMode(EditorMode.Fonte);
            view.Editor.Editor.Text = "# Fonte\n\nSem a parte dois.\n";
            Assert.True(await view.Editor.SaveAsync());
            Assert.Equal("A publicação Trecho usa o trecho “Parte dois”, que não existe mais nesta nota. Restaure o título ou escolha outro trecho na publicação.", view.NoticeText);
            return true;
        }
        finally { window.Close(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));

    /// <summary>CST-153: the export records each source's version; reopening after a change says which source moved on.</summary>
    [Fact]
    public async Task Publication_ReopeningSaysWhatChangedSinceTheExport() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-pubversion-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Fonte.md"), "# Fonte\n\nTexto.\n\n![[som.mp3]]\n");
        Directory.CreateDirectory(Path.Combine(vault, "Áudios"));
        File.WriteAllBytes(Path.Combine(vault, "Áudios", "som.mp3"), [0x49, 0x44, 0x33, 4, 0]);
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        try
        {
            await view.OpenVaultAsync();
            await Settle(window, view);
            var create = view.CreatePublicationAsync("Fonte.md");
            Dispatcher.UIThread.RunJobs();
            view.Dialogs.GetLogicalDescendants().OfType<TextBox>().First().Text = "Livro";
            ClickButtonWithText(view.Dialogs, "Criar");
            await create;
            await Settle(window, view);
            byte[]? package = null;
            view.SavePageFile = (name, bytes) => { if (name.EndsWith(".zip", StringComparison.Ordinal)) package = bytes; return Task.FromResult<bool?>(true); };
            // CST-163: the package holds the publication and its manifest, and the notice says the size
            await view.ExportPublicationPackageAsync();
            using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(package!)))
                Assert.Equal(["index.html", "media/1-som.mp3", "manifest.json"], zip.Entries.Select(e => e.FullName));
            Assert.StartsWith("Pacote salvo (", view.NoticeText);
            await view.ExportPublicationHtmlAsync();
            // the vault writes in place (with a recovery copy beside it): a read during a save waits for the save to end
            string Saved() { try { return File.ReadAllText(Path.Combine(vault, "Publicações", "Livro.publication.json")); } catch (IOException) { return ""; } }
            string last = "";
            bool HtmlRecorded(string json) => System.Text.RegularExpressions.Regex.IsMatch(json, "\"lastExport\":\\s*\\{\\s*\"format\":\\s*\"html\"");
            for (int i = 0; i < 300 && !HtmlRecorded(last = Saved()); i++) { await Task.Delay(10); Dispatcher.UIThread.RunJobs(); }
            Assert.Contains("lastExport", last);   // the HTML export's own record, the last save, not the package's before it
            view.PublicationsStudio.Close();
            view.OpenNoteByPath("Fonte.md");
            await Settle(window, view);
            view.Editor.SetMode(EditorMode.Fonte);
            view.Editor.Editor.Text = "# Fonte\n\nTexto revisto.\n\n![[som.mp3]]\n";
            Assert.True(await view.Editor.SaveAsync());
            await view.OpenPublicationAsync("Publicações/Livro.publication.json");
            await Settle(window, view);
            Assert.StartsWith("Desde a última exportação (HTML, ", view.NoticeText);
            Assert.EndsWith("), mudou Fonte (texto). Exporte de novo para atualizar o arquivo.", view.NoticeText);
            return true;
        }
        finally { window.Close(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));

    /// <summary>CST-175: an e-mail in the publication is shown before it is shared; Voltar saves nothing.</summary>
    [Fact]
    public async Task Publication_PrivateDataIsShownBeforeSharing() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-pubprivacy-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Contato.md"), "# Contato\n\nEscreva para ana@exemplo.com.\n");
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        try
        {
            await view.OpenVaultAsync();
            await Settle(window, view);
            var create = view.CreatePublicationAsync("Contato.md");
            Dispatcher.UIThread.RunJobs();
            view.Dialogs.GetLogicalDescendants().OfType<TextBox>().First().Text = "Folheto";
            ClickButtonWithText(view.Dialogs, "Criar");
            await create;
            await Settle(window, view);
            var saved = false;
            view.SavePageFile = (_, _) => { saved = true; return Task.FromResult<bool?>(true); };
            var export = view.ExportPublicationHtmlAsync();
            for (int i = 0; i < 200 && !view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "Voltar"); i++) { await Task.Delay(5); Dispatcher.UIThread.RunJobs(); }
            Assert.Contains(view.Dialogs.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains("e-mail: ana@exemplo.com") == true);
            ClickButtonWithText(view.Dialogs, "Voltar");
            await export;
            Assert.False(saved);
            return true;
        }
        finally { window.Close(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));
}
