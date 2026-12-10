using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Assistant;

namespace Urbe.Client.Tests;

/// <summary>CST-150/151/158: real vault creation, live editorial sources and real file export.</summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task LongPublicationDoesNotBuildEveryMarkdownPreviewOnOpening() =>
        Assert.True(await Session.Dispatch<bool>(() =>
        {
            var store = new DocumentStore();
            var project = PublicationProject.Create("Publicação extensa");
            for (var i = 0; i < 8; i++)
            {
                var note = store.Upsert(new DocumentInput
                {
                    Path = "Capítulo " + i + ".md",
                    Content = "# Capítulo " + i + "\n\n" + new string('x', 5000)
                });
                project = project.AddSource(note.Id);
            }
            using var catalog = new PublicationSourceCatalog(store);
            var studio = new PublicationStudioView();
            studio.Open("Publicações/Extensa.publication.json", project, catalog);
            var previews = studio.GetLogicalDescendants().OfType<Ui.Deferred>().ToList();
            Assert.Equal(8, previews.Count);
            Assert.All(previews, p => Assert.False(p.IsMade));
            studio.Close();
            return Task.FromResult(true);
        }, CancellationToken.None));

    [Fact]
    public async Task PublicationsCanCreateAndReopenAPodcast() =>
        Assert.True(await Session.Dispatch(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "numa-publication-podcast-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
            var window = new Window { Width = 412, Height = 860, Content = view };
            window.Show();
            try
            {
                await view.OpenVaultAsync();
                await Settle(window, view);
                var create = view.ShowPublicationsAsync();
                Assert.DoesNotContain(view.Dialogs.GetLogicalDescendants().OfType<Button>(),
                    button => Equals(button.Content, "Novo podcast"));
                ClickButtonWithText(view.Dialogs, "Nova publicação");
                ClickButtonWithText(view.Dialogs, "Podcast");
                view.Dialogs.GetLogicalDescendants().OfType<TextBox>().Single().Text = "Ciência";
                ClickButtonWithText(view.Dialogs, "Criar");
                await create;
                var studio = view.PublicationsStudio;
                var path = Assert.IsType<string>(studio.ProjectPath);
                Assert.EndsWith(".publication.json", path);
                Assert.Equal("podcast", studio.Project!.Design.Layout);
                var script = view.Documents!.Get(Assert.Single(studio.Project!.Sources).DocumentId)!;
                Assert.EndsWith(".podcast.md", script.Path);
                Assert.Contains(studio.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Content, "Editar roteiro"));
                Assert.Contains(studio.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Content, "Gerar áudio do podcast"));

                IAssistantApp app = view;
                await app.SaveNoteAsync(script, "# Ciência\n\n**Ana:** Bem-vindos ao podcast.\n");
                var speech = ConfigureSpeechProvider(view);
                var audio = await view.SpeakPodcastAsync(script.Path);
                Assert.NotNull(audio);
                Assert.Equal("Bem-vindos ao podcast.", Assert.Single(speech.Requests).Text);
                studio.Close();
                await view.OpenPublicationAsync(path);
                ClickButtonWithText(studio, "Ouvir podcast");
                Assert.True(view.FilePreview.IsVisible);
                Assert.Equal(audio, view.FilePreview.Current);
                return true;
            }
            finally { window.Close(); Directory.Delete(dir, true); }
        }, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Publications_FolderCreationSelectsRealNotesAndLegacyNewActionRoutesToPublications() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (view, window, vault, dir) = await OpenCreateVault();
        try
        {
            var app = (IAssistantApp)view;
            await app.CreateNoteAsync("Bairro/Sub/Dois.md", "# Dois\n\nFonte aninhada");
            await app.CreateNoteAsync("BairroVizinho/Fora.md", "# Fora\n");
            var creating = view.CreatePublicationAsync(sourceFolder: "Bairro");
            Dispatcher.UIThread.RunJobs();
            view.Dialogs.GetLogicalDescendants().OfType<TextBox>().First().Text = "Do bairro";
            ClickButtonWithText(view.Dialogs, "Criar");
            await creating;
            var project = view.PublicationsStudio.Project!;
            Assert.Equal(new[] { "Bairro/Sub/Dois.md", "Bairro/Um.md" },
                project.Sources.Select(s => view.Documents!.Get(s.DocumentId)!.Path));
            Assert.DoesNotContain("Fonte aninhada", (await ReadSavedAsync(Path.Combine(vault, "Publicações", "Do bairro.publication.json"))));
            view.PublicationsStudio.Close();

            // Existing shortcut ID stays valid but cannot resurrect the retired editor.
            Assert.True(view.Search.Has("publications.new"));
            Assert.True(view.Search.Execute("pages.new"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(view.Dialogs.IsOpen);
            Assert.Contains(view.Dialogs.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Nova publicação");
            view.Dialogs.Cancel();

            view.ShowPages();
            var create = view.Pages.GetLogicalDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Nova publicação");
            create.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(view.Dialogs.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Formato da publicação");
            Assert.Contains(view.Dialogs.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Podcast");
            view.Dialogs.Cancel();
            return true;
        }
        finally { window.Close(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));

    [Fact]
    public async Task Publications_CreateFromNoteComposeAndExportUsingActualVaultDocuments() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-publication-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Capitulo.md"), "# Capítulo\n\nTexto ORIGINAL\n");
        File.WriteAllText(Path.Combine(vault, "Apendice.md"), "# Apêndice\n\nOutro texto\n");
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        async Task Pump()
        {
            for (int j = 0; j < 12; j++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(15); }
        }
        try
        {
            await view.OpenVaultAsync();
            await Settle(window, view);
            var origin = view.Documents!.Get("Capitulo.md")!;
            var create = view.CreatePublicationAsync(origin.Path);
            Dispatcher.UIThread.RunJobs();
            Assert.True(view.Dialogs.IsOpen);
            view.Dialogs.GetLogicalDescendants().OfType<TextBox>().First().Text = "Livro vivo";
            ClickButtonWithText(view.Dialogs, "Criar");
            await create;
            await Pump();

            var target = Path.Combine(vault, "Publicações", "Livro vivo.publication.json");
            Assert.True(File.Exists(target));
            var studio = view.PublicationsStudio;
            Assert.True(studio.IsVisible);
            Assert.Single(studio.Project!.Sources);
            Assert.Equal(origin.Id, studio.Project.Sections[0].Source.DocumentId);
            Assert.DoesNotContain("Texto ORIGINAL", File.ReadAllText(target));

            var appendix = view.Documents.Get("Apendice.md")!;
            studio.AddSource(appendix.Id);
            await Pump();
            Assert.Equal(2, studio.Project!.Sections.Count);
            Assert.Contains(appendix.Id, studio.Project.Sources.Select(s => s.DocumentId));
            for (int j = 0; j < 80 && !File.ReadAllText(target).Contains(appendix.Id); j++) await Pump();
            Assert.Contains(appendix.Id, File.ReadAllText(target));

            (string Name, string Text)? export = null;
            view.SavePageFile = (name, bytes) =>
            {
                export = (name, System.Text.Encoding.UTF8.GetString(bytes));
                return Task.FromResult<bool?>(true);
            };
            var exportButton = studio.GetLogicalDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Exportar HTML");
            exportButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            for (int j = 0; j < 60 && export is null; j++) await Pump();
            Assert.NotNull(export);
            Assert.Equal("Livro vivo.html", export.Value.Name);
            Assert.Contains("Texto ORIGINAL", export.Value.Text);
            Assert.Contains("Outro texto", export.Value.Text);

            var first = studio.GetLogicalDescendants().OfType<Button>()
                .First(b => AutomationProperties.GetName(b) == "Editar nota de origem: Capitulo");
            first.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Pump();
            Assert.False(studio.IsVisible);
            Assert.Equal("Capitulo.md", view.Editor.Current?.Path);
            Assert.True(view.Editor.IsVisible);

            Assert.Equal("# Capítulo\n\nTexto ORIGINAL\n", File.ReadAllText(Path.Combine(vault, "Capitulo.md")));
            view.Editor.SetMode(EditorMode.Fonte);
            view.Editor.Editor.Text = "# Capítulo\n\nTexto REVISADO\n";
            await view.ReturnToPublicationAsync();
            await Pump();
            Assert.True(studio.IsVisible);
            Assert.Equal("# Capítulo\n\nTexto REVISADO\n", File.ReadAllText(Path.Combine(vault, "Capitulo.md")));
            Assert.DoesNotContain("Texto REVISADO", File.ReadAllText(target));
            export = null;
            exportButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            for (int j = 0; j < 60 && export is null; j++) await Pump();
            Assert.NotNull(export);
            Assert.Contains("Texto REVISADO", export.Value.Text);
            Assert.DoesNotContain("Texto ORIGINAL", export.Value.Text);
            (string Name, byte[] Bytes)? epub = null;
            view.SavePageFile = (name, bytes) => { epub = (name, bytes); return Task.FromResult<bool?>(true); };
            await view.ExportPublicationEpubAsync();
            Assert.NotNull(epub);
            Assert.Equal("Livro vivo.epub", epub.Value.Name);
            using (var archive = new System.IO.Compression.ZipArchive(new MemoryStream(epub.Value.Bytes)))
            {
                Assert.Equal("mimetype", archive.Entries[0].FullName);
                using var chapter = new StreamReader(archive.GetEntry("EPUB/chapter-1.xhtml")!.Open());
                Assert.Contains("Texto REVISADO", chapter.ReadToEnd());
            }
            // CST-166: the same live notes as Word and OpenDocument files
            foreach (var (format, part) in new[] { ("docx", "word/document.xml"), ("odt", "content.xml"), ("pptx", "ppt/slides/slide1.xml") })
            {
                (string Name, byte[] Bytes)? office = null;
                view.SavePageFile = (name, bytes) => { office = (name, bytes); return Task.FromResult<bool?>(true); };
                await view.ExportPublicationOfficeAsync(format);
                Assert.NotNull(office);
                Assert.Equal("Livro vivo." + format, office.Value.Name);
                using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(office.Value.Bytes));
                using var body = new StreamReader(archive.GetEntry(part)!.Open());
                Assert.Contains("Texto REVISADO", body.ReadToEnd());
                Assert.Empty(view.LastOfficeLimitations);
            }
            // CST-191: what the format does not keep is said BEFORE saving; "Voltar" saves nothing
            var notePath = view.Documents!.List().First(d => d.Content.Contains("Texto REVISADO")).Path;
            var linked = view.Documents.Get(notePath)!;
            await ((IAssistantApp)view).SaveNoteAsync(linked, linked.Content + "\n\nVer [[Outra nota]].\n");
            await Settle(window, view);
            (string Name, byte[] Bytes)? declined = null;
            view.SavePageFile = (name, bytes) => { declined = (name, bytes); return Task.FromResult<bool?>(true); };
            var asking = view.ExportPublicationOfficeAsync("docx");
            for (int i = 0; i < 200 && !view.Dialogs.IsOpen; i++) { await Task.Delay(5); Dispatcher.UIThread.RunJobs(); }
            Assert.Contains(view.Dialogs.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Ligações [[entre notas]] viram texto") == true);
            ClickButtonWithText(view.Dialogs, "Voltar");
            await asking;
            Assert.Null(declined);
            asking = view.ExportPublicationOfficeAsync("docx");   // asked again (it was not accepted); this time saved
            for (int i = 0; i < 200 && !view.Dialogs.IsOpen; i++) { await Task.Delay(5); Dispatcher.UIThread.RunJobs(); }
            ClickButtonWithText(view.Dialogs, "Salvar assim");
            await asking;
            Assert.NotNull(declined);
            declined = null;
            await view.ExportPublicationOfficeAsync("docx");   // the same losses, accepted: not asked again
            Assert.NotNull(declined);
            await ((IAssistantApp)view).SaveNoteAsync(view.Documents.Get(notePath)!, linked.Content);   // back as it was for the PDF below
            await Settle(window, view);
            (string Name, byte[] Bytes)? pdfFile = null;
            view.SavePageFile = (name, bytes) => { pdfFile = (name, bytes); return Task.FromResult<bool?>(true); };
            await view.ExportPublicationOfficeAsync("pdf");
            Assert.Equal("Livro vivo.pdf", pdfFile!.Value.Name);
            using (var pdf = UglyToad.PdfPig.PdfDocument.Open(pdfFile.Value.Bytes))
                Assert.Contains("REVISADO", string.Join(" ", pdf.GetPages().SelectMany(pg => pg.GetWords()).Select(w => w.Text)));
            Snapshot(window, "native-publications-live-source.png");
            window.Close();
            return true;
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));
}
