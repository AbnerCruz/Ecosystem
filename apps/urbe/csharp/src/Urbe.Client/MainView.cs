using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Mutation;

namespace Urbe.Client;

/// <summary>
/// The app's screen (ADD-0028, DEC-0053): the Área de trabalho is the base, with the Explorer beside it (wide) or as
/// a drawer (narrow); the editor and the other screens come over them;
/// navigation rail (wide) or dock (narrow). The notes are the vault's files; their ids, dates and folders are the
/// <see cref="NoteLibrary"/>, recorded in .urbe/notas.json.
/// </summary>
public sealed partial class MainView : Grid
{
    private const double WideBreakpoint = 760;

    private readonly Panel _stage = new();
    private readonly StackPanel _rail = new();
    private readonly Dictionary<string, string> _contents = new(StringComparer.Ordinal);
    private IUrbeVaultStorage? _vault;
    private VaultSnapshot? _snapshot;
    private NoteLibrary? _library;
    private DocumentStore? _store;
    private NotesSaveScheduler? _notesSave;
    private bool _notesReadOnly;
    private LegacyTrash _trash = new();

    /// <summary>Favourites and recents of Notas, kept on the device (model.js localStorage).</summary>
    public ExplorerState ExplorerState { get; } = new(UrbeApp.LocalStatePath);
    private bool _trashReadOnly;

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public MainView(IUrbeVaultStorage? storage = null)
    {
        _vault = storage ?? UrbeApp.VaultStorageFactory?.Invoke();
        Background = UrbeTheme.Brush(UrbeTheme.Bg);
        ColumnDefinitions = new ColumnDefinitions("Auto,*");
        RowDefinitions = new RowDefinitions("*");

        Explorer = new NotesExplorer { State = ExplorerState };
        Editor = new EditorOverlay { IsVisible = false, Dialogs = Dialogs, Notes = () => _contents.Select(n => new CityNote(n.Key, n.Value)) };
        Editor.EmbedFor = BuildEmbed;
        Editor.DataReader = ReadDataSourceAsync;
        WireSemantics();
        Editor.ProgressNoteResolver = id => _store?.Get(id) is { } d && d.Id == id && ArtifactModel.IsNote(d.Path) ? d.Content : null;
        // CST-025: each block's last edit, read from the note's "Versões anteriores" (no file of its own)
        Editor.BlockTimesFor = path => _store?.Get(path) is { } doc ? new BlockTimes.Index(_history.List(doc.Id), CreatedMs(doc), createdDayOnly: true) : null;
        // CST-040/041: links and embeds find every file of the vault, and a file link opens the viewer
        // (text files that are not notes, .html, .csv, .js…, live with the notes' texts, as the embeds find them)
        // CST-141: the pictures and media an HTML being previewed uses, read from the vault (never written)
        Editor.LivePane.ReadFile = async path => _vault is { } vault ? (await vault.ReadFileAsync(path, FilePreviewPanel.MaxBytes))?.Bytes : null;
        Editor.Files = () => _attachments.Where(f => !_contents.ContainsKey(f))
            .Concat(_contents.Keys.Where(p => !p.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase)));
        Editor.OpenFile = OpenReaderSourceAsync;
        // a link followed while studying opens beside the note; otherwise in the full-screen browser
        Editor.OpenWeb = url => { if (Editor.Pinned.IsVisible) _ = Editor.Pinned.OpenWebAsync(url); else StudyBrowser.Open(url); };
        Editor.Pinned.Web.QuestionRequested += (source, text) => _ = PrepareStudyQuestionAsync(source, text);
        Editor.Pinned.Web.QuoteRequested += quote => _ = InsertWebReaderQuoteAsync(quote);
        Editor.Pinned.Web.SavePageRequested += (url, page) => _ = SaveWebPageAsync(url, page);
        Editor.Pinned.Storage = _vault;
        Editor.Pinned.Preview.Dialogs = Dialogs;
        Editor.Pinned.Files = () => _contents.Keys.Concat(_attachments);
        Editor.Pinned.ContinueReading = () => ContinueReading();
        Editor.Pinned.FlashcardsSummary = FlashcardsSummary;
        Editor.Pinned.OpenFlashcards = () => _ = ShowFlashcardsAsync(null);
        Editor.Pinned.NoteText = path => ArtifactModel.IsNote(path) ? _contents.GetValueOrDefault(path) : null;
        FilePreview.QuoteRequested += quote => _ = InsertReaderQuoteAsync(quote);
        Editor.Pinned.Preview.QuoteRequested += quote => _ = InsertReaderQuoteAsync(quote);
        foreach (var reader in new[] { FilePreview, Editor.Pinned.Preview, Editor.Split.Preview })
        {
            reader.AnnotationsRequested += path => _ = OpenSourceAnnotationsAsync(path);
            reader.ReadingState = ReadingState;
            reader.ExpandRequested += path => _ = FilePreview.OpenAsync(path);
            reader.VisualQuestionRequested+=question=>_ = PrepareStudyImageQuestionAsync(question);
            reader.ImageQuoteRequested += quote => _ = InsertImageReaderQuoteAsync(quote);
            reader.BookQuoteRequested += quote => _ = InsertBookReaderQuoteAsync(quote);
            reader.QuestionRequested += (source, text) => _ = PrepareStudyQuestionAsync(source, text);
            reader.WebLinkRequested += url => StudyBrowser.Open(url);
        }
        Editor.ConfirmEmbeddedAtlasExitAsync = ConfirmEmbeddedAtlasExitAsync;
        Editor.Properties.TagSource = () => _store is null ? [] : _store.List().SelectMany(d => d.Tags).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        Editor.PropertiesFor = path => _library?.PropertiesText(path, Now);
        // the tags the open note gets from its project (DEC-0058), shown with where they come from
        Editor.Properties.InheritedSource = text => _store is null || Editor.Current is not { } open ? [] : ProjectTags.Of(_store.List()).For(open.Path, text);
        // overlays enter with a short fade + slide (UX.md P6); IsVisible flips at once, so nothing waits for the motion
        Ui.UrbeMotion.EnterOnShow(Editor, dy: 12);
        Explorer.Closed += CloseNotesOverEditor;
        // a backlink opens its note; the panel then shows that note's context (document:updated → renderContext)
        Editor.Context.BacklinkChosen += async path =>
        {
            // a followed backlink joins the editor's trail, so Voltar comes back here (DEC-0045, UC-37)
            // the note opens at once (the one left saves behind it, UC-69), and so does its context
            var going = Editor.NavigateAsync(new CityNote(path, _contents.GetValueOrDefault(path, "")));
            ShowEditorContext();
            await going;
        };
        // UC-71: a point or a row of Conexões opens its note, and the graph follows it (it joins the trail, like a backlink)
        Editor.Connections.SkyRequested += () =>
        {
            if (StillReading() || Editor.Current is not { } open || _store?.Get(open.Path) is not { } doc) return;
            Editor.Connections.IsVisible = false;
            _ = ShowConstellationAsync(doc.Id);
        };
        Editor.Connections.NoteChosen += async path =>
        {
            var going = Editor.NavigateAsync(new CityNote(path, _contents.GetValueOrDefault(path, "")));
            ShowEditorConnections();
            await going;
        };
        // [[link]] to a note that does not exist yet: created next to the open note, in its folder (DEC-0045, UC-37)
        Editor.CreateLinked = name => CreateNoteAsync(Editor.Current is { } open ? NoteLibrary.FolderOf(open.Path) : "", name, open: false);
        Editor.CreateHere = () => CreateNoteAsync(Editor.Current is { } open ? NoteLibrary.FolderOf(open.Path) : "", open: false);
        Explorer.SelectingChanged += UpdateFloatingNav;
        // an action that failed with an error nobody caught: said on the screen, never a button that silently does nothing
        CrashLog.Failed += ex => ShowLifeNotice("Não foi possível concluir: " + StorageProblems.Explain(ex), Ui.ToastKind.Warning);
        Explorer.SelectionAction += (action, paths) => { if (!StillReading()) _ = SelectionActionAsync(action, paths); };
        Explorer.MoreRequested += () => { if (!StillReading()) _ = ShowNotesMenuAsync(); };
        Explorer.NewRequested += () => { if (!StillReading()) _ = ShowNotesCreateMenuAsync(); };
        Explorer.CreateFirstNoteRequested += () => _ = CreateNoteInNotesAsync();
        Explorer.RestoreRequested += id => _ = RestoreFromTrashAsync(id);
        Explorer.FileRequested += path => { if (!StillReading()) _ = ShowFileAsync(path); };
        Explorer.FileMenuRequested += path => { if (!StillReading()) _ = ShowAttachmentActionsAsync(path, withView: true); };
        Explorer.FolderMenuRequested += folder => { if (!StillReading()) _ = ShowFolderMenuAsync(folder, inExplorer: true); };
        // UC-83: a row renamed in place goes through the same verified renames as the dialogs
        Explorer.RenameCommitted += (key, name) =>
        {
            if (StillReading()) return;
            _ = key.StartsWith(NotesExplorer.FolderPrefix, StringComparison.Ordinal)
                ? RenameFolderAsync(key[NotesExplorer.FolderPrefix.Length..], name)
                : RenameNoteAsync(key, name);
        };
        Explorer.MoveRequested += async (paths, folder) => { if (!StillReading()) await MoveSelectionToAsync(paths, folder); Explorer.ClearSelection(); };
        Explorer.FileMoveRequested += (path, folder) => { if (!StillReading()) _ = MoveAttachmentAsync(path, folder); };
        Explorer.PurgeRequested += id => _ = PurgeFromTrashAsync(id);
        Explorer.EmptyTrashRequested += () => _ = EmptyTrashAsync();
        Explorer.RestoreAllRequested += () => _ = RestoreAllFromTrashAsync();
        Explorer.NoteRequested += OpenFromNotes;
        // UC-69: Voltar slides the editor away the way it came (a picture of it; the screen under it is there at once)
        Editor.Leaving += () => Ui.UrbeMotion.Ghost(Editor, _stage, dy: 12);
        Editor.Closed += (_, _) =>
        {
            Editor.Context.IsVisible = false;
            Editor.Connections.IsVisible = false;
            SaveEditorToMemory();
            // CST-129: the Explorer is drawn first; the lists catch up with the note right after (rebuilding the
            // Área de trabalho cost a frozen frame at every exit)
            Dispatcher.UIThread.Post(RefreshNotes, DispatcherPriority.Background);
        };
        if (_vault is not null) Editor.SaveRequested += SaveNoteAsync;
        Editor.Saved += AnchorAfterSave;   // ADR-0056: durable identity for new @Nome declarations
        if (_vault is not null) WireDrafts();   // CST-144
        Editor.Editor.TextChanged += (_, _) => CaptureEditorHistory();
        Editor.MoreRequested += ShowEditorMenuAsync;
        // UC-69: a tap on the title renames the note; a save that failed after leaving the editor is told here
        Editor.RenameRequested += () => { if (Editor.Current is { } open) _ = RenameNoteAsync(open.Path); };
        Editor.SaveFailed += message => _notice.Show(message, TimeSpan.FromSeconds(8), "Tentar de novo", () => _ = Editor.RetrySavesAsync(), Ui.ToastKind.Warning);
        Editor.AgentAsked += call => _ = AskAgentInNoteAsync(call);
        Editor.Shown += path => { ApplyEditorCompatibility(path); NoteOpened?.Invoke(path); Touch(); };   // plugins: "nota:aberta"; #51: using the app
        Editor.ReadOnlyChanged += PreventUnsafeEditorToggle;

        Explorer.TitleMark = _vaultDot;
        Explorer.HeaderActions.Children.Add(_fileSettings = SettingsButton());
        _topButtons = Explorer.HeaderActions;   // the plugins' buttons go before Configurações
        PaintDot();
        Explorer.Status = "Nenhuma pasta aberta";
        _stage.Children.Add(Explorer);
        _stage.Children.Add(Editor);
        WireWorkspace();
        FilePreview.Storage = _vault;
        FilePreview.Dialogs = Dialogs;
        FilePreview.AtlasOpenNote = TryOpenAtlasNoteAsync;
        FilePreview.ActionsRequested += path => _ = ShowAttachmentActionsAsync(path);
        FilePreview.PageActionsRequested += path => _ = ShowPageMenuAsync(path);
        _stage.Children.Add(FilePreview);
        _stage.Children.Add(StudyBrowser);
        FilePreview.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) UpdateReaderVisibility(); };
        StudyBrowser.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) UpdateReaderVisibility(); };
        Dialogs.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) UpdateReaderVisibility(); };
        StudyBrowser.QuestionRequested += (source, text) => _ = PrepareStudyQuestionAsync(source, text);
        StudyBrowser.QuoteRequested += quote => _ = InsertWebReaderQuoteAsync(quote);
        StudyBrowser.SavePageRequested += (url, page) => _ = SaveWebPageAsync(url, page);
        _stage.Children.Add(_notice);
        _stage.Children.Add(_pluginPanels);   // the plugins' panels, over the Explorer and the editor (ADD-0021)
        InstallAssistantLauncher();          // contextual AI lives over the editor, not in a second destination
        Customize = new CustomizePanel(Customization, Dialogs);
        Customize.OpenFileRequested += path => Editor.Open(new CityNote(path, _contents.GetValueOrDefault(path, "")));
        Customize.NativePlugins = NativePlugins;
        Customize.SetNativePlugin = SetNativePlugin;
        Customization.Applied += ApplyCustomization;
        Customization.Applied += SyncPlugins;   // the safe mode turns every plugin off
        Customization.PluginsChanged += SyncPlugins;
        SetColumn(_stage, 1);
        Children.Add(_stage);

        BuildRail();
        SetColumn(_rail, 0);
        Children.Add(_rail);

        // .uc and .udlg are position:fixed over the whole app, bottom navigation included
        // #mathPane (z-index 10400), under the dialogs
        Editor.AskFormula = (tex, block, editing) => Formula.ShowAsync(tex, block, editing);
        foreach (var overlay in new Control[] { Customize, Formula, ActionSheet, Dialogs })
        {
            SetRowSpan(overlay, 2);
            SetColumnSpan(overlay, 2);
            Children.Add(overlay);
        }
        Search = new SearchFeature(this, () => _contents.Select(n => new CityNote(n.Key, n.Value)).ToList());
        Search.UserShortcuts = MyShortcuts;
        RestoreTouchDebug();
        WatchErrors();
        WatchActivity();
        WatchSession();
        WatchTips();
        WireSplit();
    }

    /// <summary>quick-open.js / command-palette.js / keymap.js: Buscar notas, Comandos and their shortcuts.</summary>
    public SearchFeature Search { get; }

    /// <summary>A map may navigate only to an existing exact note in this selected vault, never create one.</summary>
    private Task<bool> TryOpenAtlasNoteAsync(string path)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (!AtlasMapSession.TryNotePath(path, out var relative) ||
                    !_contents.TryGetValue(relative, out var content) || _vault is not { IsConnected: true })
                {
                    result.TrySetResult(false);
                    return;
                }
                if (FilePreview.IsVisible && !await FilePreview.TryCloseAsync()) { result.TrySetResult(false); return; }
                CloseNotesOverEditor();
                await Editor.NavigateAsync(new CityNote(relative, content));
                result.TrySetResult(Editor.Current?.Path == relative);
            }
            catch (Exception) { result.TrySetResult(false); }
        });
        return result.Task;
    }

    /// <summary>document.open for a note of the vault: the editor over the Explorer.</summary>
    public void OpenNoteByPath(string path)
    {
        // a publication opens where it is made: the Estúdio, not its JSON (#956)
        if (IsPublication(path)) { _ = OpenPublicationAsync(path); return; }
        CloseNotesOverEditor();
        if (_store?.Get(path) is { } opened) ExplorerState.TouchRecent(opened.Id);
        RefreshWorkspaceRecents();
        Editor.Open(new CityNote(path, _contents.GetValueOrDefault(path, "")));
    }

    // ---- avisar(): a discreet pill under the top, 4.5 s, fading in .6 s (the shared toast, UC-69)
    private readonly Ui.UrbeToast _notice = new(top: 70, fade: TimeSpan.FromSeconds(.6));

    /// <summary>The text of the notice currently shown, or null.</summary>
    public string? NoticeText => _notice.Text;

    private readonly List<string> _notices = [];

    /// <summary>The notices shown lately (the last 20, oldest first): each notice is shown 4.5 s (tests).</summary>
    public IReadOnlyList<string> Notices => _notices;

    private void ShowLifeNotice(string text, Ui.ToastKind kind = Ui.ToastKind.Info)
    {
        _notices.Add(text);
        if (_notices.Count > 20) _notices.RemoveAt(0);
        _notice.Show(text, kind: kind);
    }

    public NotesExplorer Explorer { get; }
    public EditorOverlay Editor { get; }

    /// <summary>The preview of a file that is not a note (openFilePreview).</summary>
    public FilePreviewPanel FilePreview { get; } = new();

    /// <summary>
    /// The Explorer of the vault (1.8.4 Notas): back to its tree, up to date. Beside the Área de trabalho on a wide
    /// window; over it (a drawer) on a phone, and over the editor while one is open.
    /// </summary>
    public void ShowNotes()
    {
        Explorer.ShowTrash(null);
        Explorer.ShowCollection(null);
        RefreshNotes();
        if (Editor.IsVisible || !SidebarDocked) ShowNotesOverEditor();
    }

    /// <summary>
    /// ui.explorer.open from the editor ("Mostrar nas notas"): Notas over the open editor (theme.css: z-index 52 while
    /// #editorFull is open); Fechar shows the editor again, a note tapped there opens in it.
    /// </summary>
    public void ShowNotesOverEditor()
    {
        if (Editor.IsVisible) Editor.CaptureContextPlace();
        Explorer.ShowTrash(null);
        RefreshNotes();
        Explorer.Overlaid = true;
        Explorer.ZIndex = 1;
        PlaceSidebar();
        UpdateFloatingNav();
        // a phone's drawer slides in from the left (UX.md P6)
        if (!SidebarDocked) Ui.UrbeMotion.Enter(Explorer, dx: -24, dy: 0);
    }

    /// <summary>Notas goes back under the editor.</summary>
    private void CloseNotesOverEditor()
    {
        if (!Explorer.Overlaid) return;
        // UC-69: the phone's drawer slides back to the left
        if (!SidebarDocked) Ui.UrbeMotion.Ghost(Explorer, _stage, dx: -24, dy: 0);
        Explorer.Overlaid = false;
        Explorer.ZIndex = 0;
        PlaceSidebar();
        UpdateFloatingNav();
        Editor.RestoreContextPlace();
    }

    /// <summary>True while Notas is shown over the open editor.</summary>
    public bool NotesOverEditor => Explorer.Overlaid;

    /// <summary>editor.contextPanel: Outline of the text being edited and the notes that link to it (knowledge.backlinks).</summary>
    public void ShowEditorContext()
    {
        if (Editor.Current is not { } note) return;
        var backlinks = new List<(string, string)>();
        if (_store?.Get(note.Path) is { } doc)
        {
            using var index = new KnowledgeIndex(_store);
            backlinks.AddRange(index.Backlinks(doc.Id).Select(d => (d.Title, d.Path)));
        }
        Editor.Context.Show(note.Content, backlinks);
    }

    /// <summary>"Conexões" (UC-71): the local graph of the open note, from its links as they are now.</summary>
    public void ShowEditorConnections()
    {
        if (Editor.Current is not { } note || _store is null) return;
        using var index = new KnowledgeIndex(_store);
        if (LinkGraph.Around(_store, index, note.Path) is { } graph) Editor.Connections.Show(graph, index.Unresolved(note.Path), SemanticDiagnosticsOfOpenNote());
    }

    partial void DeviceVaultReady();

    public async Task InitializeAsync()
    {
        try
        {
            if (_vault is not null)
            {
                Explorer.Opening = Workspace.Opening = true;
                // UC-78: the tree of the last opening at once, from its names, while the folder is read
                ShowLastNames();
                // #51: the last note comes back only when this opening continues the production session
                bool continues = OpeningContinuesSession();
                // and the last note, read alone, before the whole folder (it becomes editable once the folder is read)
                if (continues) await ShowLastNoteEarlyAsync();
                try
                {
                    var snapshot = await _vault.RestoreAsync();
                    // UC-59: the last note opens as soon as the vault is read
                    if (snapshot is not null) { await ShowVaultAsync(snapshot, restoreSession: continues); return; }
                }
                catch (Exception ex) { ShowLifeNotice("Vault indisponível: " + ex.Message, Ui.ToastKind.Warning); }
            }
            // no folder yet: no notes (DEC-0045, UC-40/UC-64: the Tutorial is never created in the vault by itself)
            await LoadAsync([]);
        }
        finally
        {
            Editor.CancelEarly();   // the folder was not read: no note shown from before
            LeaveLastNames();
            Explorer.Opening = Workspace.Opening = false;
            MarkReady();   // UC-56: a widget's quick note waits for the first vault
            OfferFirstRun();   // UC-58: no folder yet, the first time on this device
            DeviceVaultReady();
        }
    }

    public async Task OpenVaultAsync() => await OpenVaultAsync(false);

    private async Task OpenVaultAsync(bool provisionManagedFolder)
    {
        UiStallWatch.Doing("abrir o vault");
#if NUMA_IDENTITY_PILOT
        if (_workspace != null)
        {
            await ChooseDeviceFolderAsync();
            return;
        }
#endif
        if (_vault is null) return;
        if (!await Editor.Pinned.TryUnpinAsync()) return;
        if (!await Editor.Split.Preview.TryCloseAsync()) return;
        CloseSplit();
        if (!await FlushPhysicalTablesAsync()) return;
        try
        {
            Explorer.Opening = Workspace.Opening = true;   // only shows while the list is empty
            var snapshot = provisionManagedFolder && _vault is IManagedNumaFolderHost managed
                ? await managed.PickNewNumaFolderAsync(CancellationToken.None)
                : await _vault.PickAsync();
            if (snapshot is not null) await ShowVaultAsync(snapshot);
        }
        catch (Exception ex)
        {
            ShowLifeNotice("Não foi possível abrir a pasta: " + ex.Message, Ui.ToastKind.Warning);
        }
        finally { Explorer.Opening = Workspace.Opening = false; }
    }

    private async Task ShowVaultAsync(VaultSnapshot snapshot, bool restoreSession = false,
        IReadOnlyList<string>? listedFiles = null, IReadOnlyList<string>? listedFolders = null)
    {
        var openingKey = _vault?.AtlasVaultSessionKey;
        _typedVaultKey = null;
        _ = CloseAccountTablesAsync();
        var opening = _tablesGeneration;
        UiStallWatch.Doing("mostrar o vault");
        Touch(force: true);   // #51: opening a folder is using the app
        if (!await Editor.Pinned.TryUnpinAsync()) return;
        // an import interrupted (app closed, error) left its journal: the vault is put back as it was first
        if (snapshot.Files.ContainsKey(ImportTransaction.JournalPath) && _vault?.ImportStorage is { } importer)
        {
            try
            {
                if (await new ImportTransaction(importer).RecoverAsync() && await _vault.ReloadAsync() is { } recovered) snapshot = recovered;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException) { /* the vault stays protected (Plan refuses) */ }
        }
        // the previous vault's pending record is written first (abrirCidade: rodarSinc(true) + flush)
        if (_notesSave is { } previous)
        {
            try { await previous.FlushAsync(); } catch { /* shown by the state; the new vault opens anyway */ }
            previous.Stop();
            _notesSave = null;
        }
        _snapshot = snapshot;
        // workspace.js readSide('trash'): the v2 file, else the v1 file; another version is kept and not written
        string? Text(string path) => snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, path, StringComparison.OrdinalIgnoreCase)).Value is { } file
            ? System.Text.Encoding.UTF8.GetString(file.Bytes.Span).TrimStart('﻿') : null;
        _trash = LegacyTrash.Read(Text(LegacyTrash.Path), Text(LegacyTrash.PathV1), out _trashReadOnly);
        LoadHistory(Text);
        LoadArea(Text(AreaLayout.Path));
        LoadFlashcards(Text(Urbe.Core.Study.FlashcardLibrary.Path));
        _skyText = Text(Constellation.Path);
        Editor.SaveOnClose = !snapshot.IsReadOnly;
        var notes = snapshot.Documents.Where(d => d.Text is not null && !GraphDocument.IsGraphPath(d.Path)).Select(d => new CityNote(d.Path, d.Text!)).ToArray();
        // .urbe/notas.json: ids, dates and folders; a vault without it takes them from its 1.8.4 map, read only
        var record = Text(NoteLibrary.Path);
        _notesReadOnly = NoteLibrary.IsFuture(record);
        // CST-148: identifying the notes is pure work over every note's text: off the screen's thread, so a big vault
        // opening never freezes the app (the fields it sets are read only after it, by this same opening)
        var ids = await Task.Run(() => OpeningIds(snapshot, notes, record));
        _attachments.Clear();
        IReadOnlyList<string>? diskFolders = null;
        if (_vault is not null)
        {
            // the folders as they are on disk now (1:1): one deleted on the device is gone, one created there appears
            try { diskFolders = listedFolders ?? await _vault.ListFolderPathsAsync(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { /* the record's folders */ }
            // every other file of the vault, by name only, for the Explorer (DEC-0045, UC-38); hidden folders (.urbe) stay out
            try { foreach (var path in listedFiles ?? await _vault.ListFilePathsAsync()) _attachments.Add(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { /* the Explorer shows the notes */ }
            // CST-006: a write the app closing cut in the middle left the storage's copy of the previous text: it is
            // resolved and the folder read again, once, before the notes are shown
            if (!_recoveringWrites && !snapshot.IsReadOnly && _attachments.Any(InterruptedWrites.IsCopy))
            {
                _recoveringWrites = true;
                try
                {
                    var told = await RecoverInterruptedWritesAsync(snapshot);
                    if (told is not null && await _vault.ReloadAsync() is { } again)
                    {
                        await ShowVaultAsync(again, restoreSession);
                        ShowLifeNotice(told, Ui.ToastKind.Warning);
                        return;
                    }
                }
                finally { _recoveringWrites = false; }
            }
        }
        _lastNames = null;   // UC-78: the folder read replaces the names of the last opening
        // the library (every note's document, links, tags) is built off the screen's thread too; shown on it
        var otherFiles = _attachments.ToList();
        var library = await Task.Run(() => NoteLibrary.Open(notes.Select(n => (n.Path, n.Content, ids[n.Path])).ToList(), record, snapshot.MapJson, otherFiles, diskFolders));
        var sameVault = opening == _tablesGeneration && openingKey == _vault?.AtlasVaultSessionKey &&
            ReferenceEquals(snapshot, _snapshot);
        Open(library, notes);
        _typedVaultKey = sameVault ? openingKey : null;
        StartVaultAccount();
        // the other files only: a note deleted later must not stay behind as a file of its folder
        _attachments.ExceptWith(notes.Select(n => n.Path));
        Explorer.Status = snapshot.IsReadOnly ? "Somente leitura" : null;
        // v23Atualizar: the brand is Disco.cidade (the vault folder's name), 'Urbe' without one
        Explorer.HomeTitle = _vault?.VaultName is { Length: > 0 } folder ? folder : "Urbe";
        #if NUMA_IDENTITY_PILOT
        if (CanConnectAccountOnboarding && (_vault is IManagedNumaFolderHost || _workspace != null)) Explorer.HomeTitle = "Numa";
#endif
        Workspace.Title = Explorer.HomeTitle;
        UpdateAccountPresentation();
        // a note tapped while the folder was read opens now, instead of the last session's
        if (TakeOpenWhenRead() is { } tapped) OpenFromNotes(new CityNote(tapped, _contents[tapped]));
        else if (restoreSession) RestoreSession();
        VaultNotices(snapshot);
        TipsLoaded();
        StartNotesSaves(snapshot, record);
        RememberNames();
        // tutorial.js: workspace:loaded → setTimeout(semear, 300)
    }

    /// <summary>
    /// The id of each note at the opening: the one .urbe/notas.json (or, before it exists, the 1.8.4 map) gives its path;
    /// then .urbe/identity.json for the same path and for a note renamed or moved outside the app while it was closed
    /// (same content, LegacyIdentity.Reconcile; vault-notices.js tells what was recognized); a new id for the rest.
    /// </summary>
    private Dictionary<string, string> OpeningIds(VaultSnapshot snapshot, IReadOnlyList<CityNote> notes, string? record)
    {
        _identity = null;
        _identityOnDisk = null;
        _identityReadOnly = false;
        _identityNotice = null;
        var file = snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, VaultIdentity.Path, StringComparison.OrdinalIgnoreCase)).Value;
        if (file is not null)
        {
            _identityOnDisk = file.Bytes.ToArray();
            _identity = VaultIdentity.Parse(file.Bytes, out var future);
            _identityReadOnly = future;
        }
        var known = NoteLibrary.Ids(notes.Select(n => n.Path), record, snapshot.MapJson);
        var items = notes.Select(n => new LegacyIdentity.Item(n.Path, n.Content, known.GetValueOrDefault(n.Path))).ToList();
        if (_identity is not null && !snapshot.RecoveredFromJournal)
        {
            var result = LegacyIdentity.Reconcile(items, _identity);
            if (result.Ambiguous.Count > 0)
                _identityNotice = "Notas idênticas apareceram fora do app (" + string.Join("; ", result.Ambiguous.Select(a => string.Join(", ", a.To))) + "): entraram como notas novas.";
            else if (result.Renames.Count == 1)
                _identityNotice = "Uma nota renomeada fora do app foi reconhecida: " + result.Renames[0].To + ".";
            else if (result.Renames.Count > 1)
                _identityNotice = result.Renames.Count + " notas renomeadas ou movidas fora do app foram reconhecidas.";
        }
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in items) if (i.Id is { } id && used.Add(id)) ids[i.Path] = id;
        // the rest: the id the reader gave it when no other note has it, else a new one
        foreach (var d in snapshot.Documents)
            if (d.Text is not null && !ids.ContainsKey(d.Path)) ids[d.Path] = used.Add(d.Id) ? d.Id : DocumentModel.CreateDocumentId();
        return ids;
    }

    /// <summary>
    /// Readers under something else (a dialog, the Assistente, another reader) pause their native views. The Assistente
    /// is read only if it exists: asking for it would build it, and it is made the first time it opens.
    /// </summary>
    private void UpdateReaderVisibility()
    {
        bool assistant = _assistant is { IsVisible: true };
        Editor.Pinned.Preview.SetSuspended(FilePreview.IsVisible || StudyBrowser.IsVisible || Dialogs.IsOpen || assistant);
        Editor.Split.Preview.SetSuspended(FilePreview.IsVisible || StudyBrowser.IsVisible || Dialogs.IsOpen || assistant);
        FilePreview.SetSuspended(StudyBrowser.IsVisible || Dialogs.IsOpen || assistant);
        ReaderActivity.SetActive(StudyBrowser, !Dialogs.IsOpen && !assistant);
        ReaderActivity.SetActive(Editor.Pinned.Web, !Dialogs.IsOpen && !assistant && !FilePreview.IsVisible && !StudyBrowser.IsVisible);
        UpdateFloatingNav();
    }

    /// <summary>The notes of the vault on the screen: the Explorer, the Personalização and the editor's properties.</summary>
    private void Open(NoteLibrary? library, IReadOnlyList<CityNote> notes)
    {
        // A new vault must not retain source IDs, subscriptions or previews from the last one.
        if (!ReferenceEquals(_store, library?.Store))
        {
            _publicationsStudio?.Close();
            _publicationsCatalog?.Dispose();
            _publicationsCatalog = null;
            _publicationsCatalogStore = null;
            _publicationReturnPath = null;
        }
        _library = library;
        _ = CloseAccountTablesAsync();
        _typedVaultKey = null;
        ReleaseTypedData();   // another vault has its own typed-data store
        _store = library?.Store;
        if (_store is not null) EnsureSemanticCache();   // the baseline for what a later change reaches
        _contents.Clear();
        foreach (var n in notes) _contents[n.Path] = n.Content;
        RefreshNotes();
        // workspace:loaded → customize recarregar(); it writes only with a writable vault folder
        Customization.Writer = _vault is { IsConnected: true } && _snapshot is { IsReadOnly: false } ? WriteVaultFileAsync : null;
        Customization.Load(_contents);
        if (Editor.IsVisible) Editor.RefreshProperties();
    }

    /// <summary>
    /// From now on the notes' ids, dates and folders are written to .urbe/notas.json (with .urbe/identity.json derived from
    /// them): only for a real, writable vault, never over a record of a newer version. The first save of a vault opened
    /// before writes its record for the first time; .urbe/mapa.json and .urbe/mundo.json are never written (ADD-0028).
    /// </summary>
    private void StartNotesSaves(VaultSnapshot snapshot, string? record)
    {
        if (_vault is null || snapshot.IsReadOnly || snapshot.RecoveredFromJournal || _notesReadOnly) return;
        var library = _library;
        NotesSaveScheduler? scheduler = null;
        scheduler = new NotesSaveScheduler(() => ReferenceEquals(_library, library) ? library?.Serialize() : null, async json =>
        {
            await _vault.SaveNotesRecordAsync(json);
            await SaveIdentityAsync();
        }, record);
        scheduler.StateChanged += (_, _) =>
        {
            Explorer.Status = scheduler.State switch { "error" => "Erro ao salvar o registro das notas", _ => _snapshot?.IsReadOnly == true ? "Somente leitura" : null };
            // statusSinc: 'gravando' while writing, 'erro' on a failure, else ok
            _saveState = scheduler.State switch { "saving" => "gravando", "error" => "erro", _ => "ok" };
            if (scheduler.State == "saved") _lastSavedAt = DateTimeOffset.UtcNow;
            PaintDot();
        };
        _notesSave = scheduler;
        // abrirCidade ends with marcarSinc(): the first save writes the record of the opened vault when it changed
        scheduler.MarkSync();
    }

    /// <summary>The notes' ids, dates or folders changed: their record is written soon (marcarSinc).</summary>
    // the open graph redraws too: a card may have lost (or found again) its note (CST-066)
    private void NotesChanged() { _notesSave?.MarkSync(); _graphBoard?.Canvas.InvalidateVisual(); RefreshSemanticDependents(); }

    /// <summary>The save of the notes' record (null with no folder open and for read-only vaults).</summary>
    public NotesSaveScheduler? NotesSave => _notesSave;

    /// <summary>The documents of the open vault, or null.</summary>
    public DocumentStore? Documents => _store;

    /// <summary>The notes of the open vault (documents and folders), or null.</summary>
    public NoteLibrary? Library => _library;

    /// <summary>flushPending: write a pending record now (window closing, app going to the background).</summary>
    public async Task FlushPendingAsync()
    {
        if (_copyingPhysicalVault) return;
        await FlushPendingWritesAsync();
        await FlushPhysicalTablesAsync();
    }

    private async Task FlushPendingWritesAsync()
    {
        WriteDraftNow();   // the typed text is kept even if the save cannot finish before the app is gone
        if (_notesSave is { } notes) await notes.FlushAsync();
        await ReadingState.FlushAsync();
    }

    internal Action<string, string>? AccountNotePersisted { get; set; }
    internal Action<string, string>? AccountNoteCreated { get; set; }
    partial void PrepareAccountNoteWrite(Action<string, string>? captured, string? vaultKey,
        string path, string content, bool created);

    // Keep the one-argument signature for Editor.SaveRequested (Func<CityNote, Task>).
    private async Task SaveNoteAsync(CityNote note)
    {
        var accountSave = AccountNotePersisted;
        var vaultKey = _vault?.AtlasVaultSessionKey;
        PrepareAccountNoteWrite(accountSave, vaultKey, note.Path, note.Content, created: false);
        bool wroteOriginal;
        try
        {
            await SaveNoteAsync(note, expectedUndoContent: null);
            wroteOriginal = true;
        }
        catch (VaultChangedOutsideException) { wroteOriginal = await SaveAfterOutsideChangeAsync(note); }
        if (wroteOriginal)
            PublishAccountNoteWrite(accountSave, AccountNotePersisted, vaultKey, note.Path, note.Content);
        TellAffectedPublications(note.Path);
    }

    private void PublishAccountNoteWrite(Action<string, string>? captured, Action<string, string>? current,
        string? vaultKey, string path, string content)
    {
        // A reload can redirect the editor's draft to a conflict copy. Never enqueue the old path in that case.
        // The captured handler also binds this write to the account session that was active when it began.
        if (captured is not null && ReferenceEquals(captured, current) && !string.IsNullOrEmpty(vaultKey) &&
            vaultKey == _vault?.AtlasVaultSessionKey && _contents.GetValueOrDefault(path) == content)
            captured(path, content);
    }

    private readonly HashSet<string> _toldAffected = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// CST-153: the first time a note is saved, the publications made from it are named, so a change never reaches a
    /// product silently. Only the publication files are read (they name their sources by id), never the whole vault.
    /// </summary>
    private void TellAffectedPublications(string path)
    {
        if (_store?.Get(path) is not { } note) return;
        var using_ = _store.List().Where(d => d.Path.EndsWith(".publication.json", StringComparison.OrdinalIgnoreCase) && d.Content.Contains("\"" + note.Id + "\"", StringComparison.Ordinal)).ToList();
        if (using_.Count == 0) return;
        static string Title(UrbeDocument d) => System.IO.Path.GetFileName(d.Path)[..^".publication.json".Length];
        // a passage a publication takes from this note was removed: said at every save while it lasts
        foreach (var publication in using_)
        {
            PublicationProject project;
            try { project = PublicationProjectCodec.Parse(publication.Content); }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException or NotSupportedException) { continue; }
            if (PublicationAssets.MissingFragments(project, note.Id, note.Content) is { Count: > 0 } missing)
            {
                ShowLifeNotice("A publicação " + Title(publication) + " usa " + (missing.Count == 1 ? "o trecho “" + missing[0] + "”, que" : "os trechos " +
                    string.Join(", ", missing.Select(m => "“" + m + "”")) + ", que") + " não " + (missing.Count == 1 ? "existe" : "existem") +
                    " mais nesta nota. Restaure o título ou escolha outro trecho na publicação.", Ui.ToastKind.Warning);
                return;
            }
        }
        if (!_toldAffected.Add(path)) return;
        var titles = using_.Select(Title).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        Editor.Notify("Esta nota alimenta " + (titles.Count == 1 ? "a publicação " : titles.Count + " publicações: ") + string.Join(", ", titles.Take(3)) +
            (titles.Count > 3 ? " e outras" : "") + ". A mudança entra na próxima exportação.");
    }

    /// <summary>
    /// CST-005: the folder changed outside the Urbe (a sync, another editor) since it was read. It is read again —
    /// every change made outside is kept and shown — and then the note is saved, when the note itself is as the Urbe
    /// knew it. When the note was changed outside too, nothing is overwritten: the person's text goes to a copy next
    /// to it, which the editor goes on with.
    /// </summary>
    private async Task<bool> SaveAfterOutsideChangeAsync(CityNote note, Func<CityNote, Task>? save = null)
    {
        var known = _contents.GetValueOrDefault(note.Path);
        if (await _vault!.ReloadAsync() is not { } snapshot) throw new VaultChangedOutsideException();
        // the notes' record changed outside too (another device): the one there wins over the one waiting here
        if (_notesSave is { } waiting && snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, NoteLibrary.Path, StringComparison.OrdinalIgnoreCase)).Value is { } record &&
            System.Text.Encoding.UTF8.GetString(record.Bytes.Span).TrimStart('\uFEFF') != waiting.OnDisk)
        {
            waiting.Stop();
            _notesSave = null;
        }
        await ShowVaultAsync(snapshot);
        if (known is not null && _contents.TryGetValue(note.Path, out var onDisk) && onDisk == known)
        {
            if (save is not null) await save(note);   // the caller's own route (the mutation path), not the editor's
            else await SaveNoteAsync(note, expectedUndoContent: null);
            Editor.Notify("A pasta mudou fora do Numa: ela foi lida de novo, e a nota foi salva.");
            return true;
        }
        var copy = ConflictCopyPath(note.Path, DateTimeOffset.Now);
        // the copy is the person's own note: it is created through the one mutation path (document, event), next to the note
        await Mutations.ApplyAsync(new NoteMutation(copy, note.Content, MutationActor.Person, MutationMode.Create));
        RefreshNotes();
        await SaveHistoryAsync();
        if (Editor.Current?.Path == note.Path) Editor.Renamed(copy);
        ShowLifeNotice("“" + System.IO.Path.GetFileNameWithoutExtension(note.Path) + "” foi alterada fora do Numa. As duas versões ficaram: " +
            "a de fora na nota, a sua em “" + System.IO.Path.GetFileNameWithoutExtension(copy) + "”.", Ui.ToastKind.Warning);
        return false;
    }

    /// <summary>"Nome (conflito 2026-10-29 14h05).md", next to the note and free.</summary>
    private string ConflictCopyPath(string path, DateTimeOffset at)
    {
        var folder = path.Contains('/') ? path[..(path.LastIndexOf('/') + 1)] : "";
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        var extension = System.IO.Path.GetExtension(path);
        var stamp = at.ToString("yyyy-MM-dd HH'h'mm", System.Globalization.CultureInfo.InvariantCulture);
        bool Taken(string candidate) => _contents.Keys.Concat(_attachments).Any(p => string.Equals(p, candidate, StringComparison.OrdinalIgnoreCase));
        var copy = folder + name + " (conflito " + stamp + ")" + extension;
        for (int n = 2; Taken(copy); n++) copy = folder + name + " (conflito " + stamp + " " + n + ")" + extension;
        return copy;
    }

    /// <param name="sealsByEngine">The Assistente's route: its seals were composed by AiAuthorship (UC-51), which may
    /// replace a regenerated block's seal or drop a deleted block's; the person's routes keep the guard below.</param>
    private async Task SaveNoteAsync(CityNote note, string? expectedUndoContent, bool sealsByEngine = false)
    {
        if (_copyingPhysicalVault || _vault is null || !_vault.IsConnected || _snapshot is null)
            throw new InvalidOperationException("Selecione uma pasta real para gravar.");
        if (_snapshot.IsReadOnly)
            throw new InvalidOperationException("Vault em modo somente leitura.");
        // Last defense for every native write route (editor Fonte/Visual and assistant):
        // keep already-persisted attribution tokens immutable.
        if (NoteMutationService.RefusesAuthorship(note.Path, _contents.GetValueOrDefault(note.Path), note.Content, MutationActorKind.Person, sealsByEngine, expectedUndoContent))
            throw new InvalidOperationException(NoteMutationService.ProtectedAuthorshipMessage);
        // CST-101: the open note was deleted outside the Urbe: it is created again, never lost
        if (await RecreateIfGoneAsync(note)) return;
        try { await _vault.SaveExistingTextFileAsync(note.Path, note.Content); }
        catch (Exception error) when (error is not VaultChangedOutsideException)
        {
            // CST-004: the bytes may be there although the answer was lost; only a text that is not there failed
            if (await OnDiskAsync(note.Path) != note.Content) throw new IOException(StorageProblems.Explain(error), error);
        }
        _contents[note.Path] = note.Content;
        RecordSaved(note.Path, note.Content);
        await SaveHistoryAsync();
        NoteSaved?.Invoke(note.Path);   // plugins: "nota:salva"
        if (note.Path == EditorLayout.Path) ApplyEditorLayout();
    }

    /// <summary>
    /// 1.8.4 editor input: modified = nowDate(); session.record → document:updated → persistence schedule() + marcarSinc()
    /// </summary>
    private void RecordSaved(string path, string content)
    {
        if (_store?.Get(path) is not { } doc || doc.Content == content) return;
        _library!.Edited(path, content, Now);
        NotesChanged();
    }

    /// <summary>
    /// Opens these notes with no vault folder (no folder chosen yet, the tests): nothing is written. The Explorer shows
    /// them and the editor opens them; creating notes asks for a folder first.
    /// </summary>
    public Task LoadAsync(IReadOnlyList<CityNote> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var library = NoteLibrary.Open(files.Select(f => (f.Path, f.Content, DocumentModel.CreateDocumentId())).ToList(), null, null);
        Open(library, files);
        return Task.CompletedTask;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        bool wide = e.NewSize.Width >= WideBreakpoint;
        _rail.IsVisible = wide;
        UpdateFloatingNav();
        PlaceAssistant(_assistant, e.NewSize.Width);
        if (e.HeightChanged) ResizeAssistantMini();
    }

    // ---------------- the Explorer's header ----------------

    private readonly Border _vaultDot = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
    private string _saveState = "ok";
    private readonly Button _fileSettings;
    private StackPanel? _topButtons;

    /// <summary>#v23VaultDot: ok (green), gravando (warn) or erro (danger), with a 3px ring of the same colour at 15 %.</summary>
    private void PaintDot()
    {
        var color = _saveState switch { "gravando" => UrbeTheme.Warn, "erro" => UrbeTheme.Danger, _ => UrbeTheme.Ok };
        _vaultDot.Background = UrbeTheme.Brush(color);
        _vaultDot.BoxShadow = BoxShadows.Parse("0 0 0 3 #26" + color[1..]);   // the ring: the colour at 15 %
        ToolTip.SetTip(_vaultDot, _saveState switch { "gravando" => "Gravando…", "erro" => "Erro ao gravar", _ => "Tudo salvo" });
    }

    /// <summary>The state of the dot (statusSinc), for the tests.</summary>
    public string SaveDotState => _saveState;

    /// <summary>
    /// settings.js: "Configurações" with what the native app has — Personalização, Tutorial, Exportar tudo (.zip),
    /// Importar arquivos, Pasta no dispositivo (the vault folder), Assistente, Páginas and Diagnóstico de toques.
    /// </summary>
    public Task ShowSettingsAsync() => ShowSettingsAsync(fromAccount: false);

    private DialogItem? BackupRestoreItem() => CanRestoreToDevice && (!VaultWritable || !ReferenceEquals(_vault, LocalRestoreStorage))
        ? new("Restaurar backup (.zip)", UrbeTheme.Icons.Restore, "Criar uma cópia local em outra pasta", Run: RestoreBackupAsync) : null;
    private DialogItem PublicationsItem() => new("Publicações", UrbeTheme.Icons.Page, "Livros, artigos e páginas feitos de notas reais", Run: ShowPublicationsAsync);
    private DialogItem StudyCardsItem() => new("Flashcards", UrbeTheme.Icons.Book, "Biblioteca de cartões de estudo", Run: () => ShowFlashcardsAsync(null));

    private Task ShowSettingsAsync(bool fromAccount)
    {
        if (Dialogs.IsOpen) return Task.CompletedTask;
        var items = new List<DialogItem>
        {
            new("Personalização", UrbeTheme.Icons.Brush, "Tema, cores, fontes, editor, estilos e plugins", Run: () => { Customize.Open(); return Task.CompletedTask; }),
            new("Tutorial", UrbeTheme.Icons.Book, "Guia completo de tudo o que o Numa faz", Run: ShowTutorialMenuAsync),
            new("Atalhos", UrbeTheme.Icons.List, "Os atalhos de teclado, e os seus em atalhos.json", Run: ShowShortcutsAsync),
            new("Barra do editor e menu /", UrbeTheme.Icons.Pencil, "Quais botões e em que ordem, em editor.json", Run: EditEditorLayoutAsync),
            new("Configuração inicial", UrbeTheme.Icons.Select, "Pasta, aparência e Assistente, passo a passo", Run: () => { ShowFirstRun(); return Task.CompletedTask; })
        };
        if (!fromAccount)
        {
            if (_vault is not null)
                items.Add(new("Exportar tudo (.zip)", UrbeTheme.Icons.Download, "Cópia de segurança das notas e tabelas de dados", Run: () => ExportAsync()));
            if (BackupRestoreItem() is { } restore) items.Add(restore);
            items.Add(new("Importar arquivos", UrbeTheme.Icons.Upload, "Notas, pastas ou .zip do aparelho", Run: () => ImportAsync()));
            if (_vault is not null)
                items.Add(new("Pasta no dispositivo", UrbeTheme.Icons.Storage, "Onde os arquivos ficam salvos", Run: () => OpenVaultAsync()));
            items.Add(new("Assistente", UrbeTheme.Icons.Assistant, "Agentes que pesquisam, escrevem e organizam o vault", Run: () => { ToggleAssistant(); return Task.CompletedTask; }));
            items.Add(PublicationsItem());
            items.Add(StudyCardsItem());
        }
        items.Add(new("Diagnóstico de teclado e toques", UrbeTheme.Icons.Select, TouchDebugOn ? "Ligado — toque para desligar" : "Registrar foco, rolagem, IME e toques; desligado por padrão", Run: ToggleTouchDebugAsync));
        if (UpdateItem() is { } update) items.Add(update);
        if (_snapshot is { FutureFiles.Count: > 0 })
            items.Add(new("Compatibilidade do vault", UrbeTheme.Icons.Storage,
                "Arquivos protegidos e opções de cópia ou exclusão consciente", Run: ShowVaultCompatibilityAsync));
        if (CrashLog.Read().Length > 0)
            items.Add(new("Relatório de erros", UrbeTheme.Icons.List, "Erros que o Numa registrou neste aparelho", Run: ShowErrorReportAsync));
        return Dialogs.MenuAsync("Configurações", items);
    }

    private Button SettingsButton()
    {
        var b = RoundButton(UrbeTheme.Icons.Settings, "Configurações");
        b.Click += (_, _) => _ = ShowSettingsAsync();
        return b;
    }

    /// <summary>A header button (44×44, radius 12, a 22px icon): Configurações and the plugins' buttons.</summary>
    private static Button RoundButton(string icon, string tip)
    {
        var b = new Button
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = UrbeTheme.Icon(icon, 22, UrbeTheme.Text2, 1.8),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0)
        };
        ToolTip.SetTip(b, tip);
        Avalonia.Automation.AutomationProperties.SetName(b, tip);
        return Ui.UrbeMotion.Pressable(b);
    }

    /// <summary>Personalização (customize.js): Personalização/tema.json of the open vault.</summary>
    public Customization Customization { get; } = new();
    public CustomizePanel Customize { get; }

    /// <summary>The Personalização applied: theme, text, shape and editor.</summary>
    private void ApplyCustomization()
    {
        UrbeAppearance.Apply(this);   // Personalização: tema, texto, forma e editor
        if (Customization.Config["editor"] is System.Text.Json.Nodes.JsonObject ed) Editor.ApplyOptions((string?)ed["largura"], (string?)ed["modoInicial"], Customization.BlockTimes);
        Editor.LineNumbersMode = Customization.LineNumbers;
        ApplyEditorLayout();
        if (Editor.IsVisible) Editor.RefreshVisual();   // tag colours (DEC-0045, UC-43)
    }

    /// <summary>UC-61: Personalização/editor.json — the editor's bar and "/" menu.</summary>
    private void ApplyEditorLayout()
    {
        var (bar, menu) = EditorLayout.Parse(_contents.GetValueOrDefault(EditorLayout.Path), EditorOverlay.ToolbarIds,
            [.. LegacyEditorTools.FilterSlashWithAddons("").Select(x => x.Act)]);
        Editor.ApplyLayout(bar, menu);
    }

    /// <summary>The customize.js writer (docs.upsert of a Personalização file): the vault file, and its document.</summary>
    private async Task WriteVaultFileAsync(string path, string content, bool exists)
    {
        if (_vault is null || !_vault.IsConnected || _snapshot is null || _snapshot.IsReadOnly)
            throw new InvalidOperationException("Selecione uma pasta real para gravar.");
        if (exists) await _vault.SaveExistingTextFileAsync(path, content);
        else await _vault.CreateTextFileAsync(path, content);
        _contents[path] = content;
        // docs.upsert({...d, path, content}, {source:'customize'}): the document follows the file
        if (_library is not null)
        {
            if (_store!.Get(path) is null) _library.AddNote(path, content, Now, "customize");
            else _library.Edited(path, content, Now);
            NotesChanged();
        }
        RefreshNotes();
    }

    /// <summary>UrbeDialogs: one dialog at a time over everything.</summary>
    public UrbeDialogs Dialogs { get; } = new();

    /// <summary>The formula pane of the editor (math/editor.js #mathPane).</summary>
    public FormulaPane Formula { get; } = new();

    /// <summary>
    /// v21CreateFileInRegion: the name dialog, a name unique in <paramref name="folder"/> ("" = the
    /// root), the file written to the vault and the editor open. Nothing is created in memory only: without a writable
    /// vault folder the note is not created.
    /// </summary>
    public async Task<CityNote?> CreateNoteAsync(string? folder = null, string? typedName = null, bool open = true)
    {
        if (_library is not { } library) return null;
        if (!VaultWritable)
        {
            await Dialogs.AlertAsync("Nova nota", "Abra a pasta do seu vault (Configurações → Pasta no dispositivo) para criar notas.");
            return null;
        }
        var accountCreate = AccountNoteCreated;
        var vaultKey = _vault?.AtlasVaultSessionKey;
        var typed = typedName ?? await Dialogs.PromptAsync(new PromptOptions("Nova nota", Label: "Nome", Placeholder: "Ex.: Ideias",
            Hint: "Sem extensão, vira .md. Também aceita .txt, .html, .css, .js, .json, .yaml e .csv.", Confirm: "Criar nota"));
        if (typed is null) return null;
        var (path, content) = library.PlanNewNote(folder ?? "", typed);
        PrepareAccountNoteWrite(accountCreate, vaultKey, path, content, created: true);
        if (!await WriteOrAskAsync("Não foi possível criar a nota", () => _vault!.CreateTextFileAsync(path, content),
                async () => await OnDiskAsync(path) == content))
            return null;
        _contents[path] = content;
        library.AddNote(path, content, Now);
        NotesChanged();
        PublishAccountNoteWrite(accountCreate, AccountNoteCreated, vaultKey, path, content);
        RefreshNotes();
        var note = new CityNote(path, content);
        if (open)
        {
            CloseNotesOverEditor();
            Editor.Open(note);
        }
        return note;
    }

    /// <summary>The sheet of the editor's "Mais ações" (UX.md P4, P8: it rises from the bottom, a swipe down closes it).</summary>
    public Ui.BottomSheet ActionSheet { get; } = new();

    /// <summary>
    /// Quick access to the file tree, editing, recovery and study. Document operations
    /// stay in Ações da nota so that both levels share the editor's position handling.
    /// </summary>
    private async Task ShowEditorMenuAsync(EditorOverlay editor)
    {
        if (Dialogs.IsOpen || ActionSheet.IsOpen || editor.Current is not { } note) { editor.ClearContextPlace(); return; }
        Task Do(Action action) { action(); return Task.CompletedTask; }
        var items = new List<DialogItem>
        {
            new("Pastas", UrbeTheme.Icons.Folder, Run: () => Do(ShowNotesOverEditor))
        };
        if (editor.HasContextMode) items.Add(new(editor.ContextModeLabel, UrbeTheme.Icons.FileCode, Run: () => Do(editor.ToggleContextMode)));
        if (editor.HasContextProperties) items.Add(new("Propriedades", UrbeTheme.Icons.List, Run: () => Do(editor.ToggleContextProperties)));
        var recovery = editor.RecoverableSyncState(note.Path);
        if (recovery is Ui.AccountNoteStatus.Offline or Ui.AccountNoteStatus.Error or Ui.AccountNoteStatus.Conflict)
            items.Add(new(recovery == Ui.AccountNoteStatus.Conflict ? "Ver conflito de sincronização" : "Tentar sincronizar de novo", UrbeTheme.Icons.Restore,
                "A nota já está salva neste aparelho.", Run: () => editor.RetryCurrentNoteSyncAsync(note.Path)));
        items.Add(new("Assistente", UrbeTheme.Icons.Assistant, Run: () => Do(ToggleAssistant)));
        items.Add(new("Estudo", UrbeTheme.Icons.Book, "Fixar uma fonte ao lado desta nota", Run: StartStudyAsync));
        items.Add(new("Grafos", UrbeTheme.Icons.Layers, Run: ShowGraphsHomeAsync));
        items.Add(new("Ações da nota", UrbeTheme.Icons.MoreUi, Run: () => ShowFullEditorMenuAsync(editor)));
        var selection = await Dialogs.ChooseAsync("Nota", items);
        if (selection is not { } choice) { editor.RestoreContextPlace(); return; }
        var item = items[choice];
        if (item.Label == "Pastas")
        {
            if (item.Run is { } open) await open();
            return; // keep original position until the drawer closes
        }
        if (item.Label == editor.ContextModeLabel) editor.ClearContextPlace(); // the requested editing mode changes
        else editor.RestoreContextPlace();
        if (item.Run is { } run) await run();
    }

    private Task ShowFullEditorMenuAsync(EditorOverlay editor)
    {
        if (Dialogs.IsOpen || ActionSheet.IsOpen || editor.Current is not { } note) return Task.CompletedTask;
        var recovery = editor.RecoverableSyncState(note.Path);
        return SheetMenuAsync(NoteLibrary.FullNoteName(note.Path),
        [
            .. (recovery is Ui.AccountNoteStatus.Offline or Ui.AccountNoteStatus.Error or Ui.AccountNoteStatus.Conflict ? new[]
                {
                    new DialogItem(recovery == Ui.AccountNoteStatus.Conflict ? "Ver conflito de sincronização" : "Tentar sincronizar de novo",
                        UrbeTheme.Icons.Restore, "A nota já está salva neste aparelho.", Run: () => editor.RetryCurrentNoteSyncAsync(note.Path))
                } : []),
            new DialogItem(editor.ReadOnly ? "Modo edição" : "Modo leitura", editor.ReadOnly ? UrbeTheme.Icons.Pencil : UrbeTheme.Icons.Book,
                editor.ReadOnly ? "Volta a escrever na nota." : "Só ler: nada é alterado sem querer.", Run: () => { editor.ReadOnly = !editor.ReadOnly; return Task.CompletedTask; }),
            new DialogItem("Nova nota nesta pasta", UrbeTheme.Icons.File, NotesWhere(NoteLibrary.FolderOf(note.Path)), Run: () => editor.NewNoteHereAsync()),
            new DialogItem("Abrir outra nota em nova aba", UrbeTheme.Icons.Plus, "Esta nota continua aberta na aba dela.", Run: () => { Search.OpenNewTabPicker(); return Task.CompletedTask; }),
            new DialogItem("Criar publicação desta nota", UrbeTheme.Icons.Page,
                "Um livro, artigo ou página feito desta nota.", Run: () => CreatePublicationAsync(note.Path)),
            .. (!Subtitles.HasTimedParts(editor.Editor.Text ?? "") ? [] : new[]
                {
                    new DialogItem("Exportar legendas", UrbeTheme.Icons.Download,
                        "SRT ou WebVTT feitos desta transcrição revisada.", Run: () => ExportSubtitlesAsync(note.Path, editor.Editor.Text ?? ""))
                }),
            .. (DueCards(note) is { Count: > 0 } cards ? new[]
                {
                    new DialogItem("Revisar cartões (" + cards.Count + ")", UrbeTheme.Icons.Book,
                        "Os cartões pergunta::resposta desta nota que vencem hoje.", Run: () => ReviewCardsAsync(new CityNote(note.Path, editor.Editor.Text ?? note.Content)))
                } : []),
            new DialogItem("Onde esta nota é usada", UrbeTheme.Icons.Connections,
                "Publicações, dados, progresso e notas que dependem dela.", Run: () => ShowNoteUsageAsync(note.Path)),
            new DialogItem("Criar publicação de um trecho", UrbeTheme.Icons.Page,
                "Um título da nota e o que vem embaixo dele, ou o parágrafo selecionado.", Run: () => CreatePublicationFromSectionAsync(note.Path)),
            .. (_publicationReturnPath is null ? [] : new[]
                {
                    new DialogItem("Voltar à publicação", UrbeTheme.Icons.Back,
                        "Retornar ao estúdio com a nota atualizada.", Run: ReturnToPublicationAsync)
                }),
            new DialogItem("Renomear", UrbeTheme.Icons.Pencil, Run: () => RenameNoteAsync(note.Path)),
            new DialogItem("Mover para outra pasta", UrbeTheme.Icons.Folder, Run: async () =>
            {
                // UC-54: move from inside the editor (the note stays open at its new path)
                if (await ChooseFolderAsync(current: DirOf(note.Path)) is { } folder) await MoveNotesToAsync([note.Path], folder);
            }),
            new DialogItem("Selecionar nota inteira", UrbeTheme.Icons.List,
                "Todo o texto, para copiar ou formatar.",
                Run: () => { editor.SelectEntireNote(); return Task.CompletedTask; }),
            new DialogItem("Versões anteriores", UrbeTheme.Icons.Restore, Run: ShowVersionsAsync),
            new DialogItem("Conexões", UrbeTheme.Icons.Connections, "As notas que ela cita e as que a citam.", Run: () => { ShowEditorConnections(); return Task.CompletedTask; }),
            new DialogItem("Estrutura e backlinks", UrbeTheme.Icons.List, Run: () => { ShowEditorContext(); return Task.CompletedTask; }),
            .. (_vault is { CanShare: true } ? [new DialogItem("Compartilhar", UrbeTheme.Icons.Share, "Enviar o arquivo da nota para outro app.", Run: async () =>
            {
                // what is shared is the file: the note is saved first
                if (editor.HasChanges && !await editor.SaveAsync()) return;
                if (!await _vault.ShareAsync(note.Path)) ShowLifeNotice("Não foi possível compartilhar esta nota.", Ui.ToastKind.Warning);
            })] : Array.Empty<DialogItem>()),
            new DialogItem("Mover para a lixeira", UrbeTheme.Icons.Trash, Danger: true, Run: () => DeleteNoteAsync(note.Path))
        ]);
    }

    /// <summary>A menu in the <see cref="ActionSheet"/>: a title and one 56 dp row per action; a choice closes it, then runs.</summary>
    private Task SheetMenuAsync(string title, IReadOnlyList<DialogItem> items)
    {
        var done = new TaskCompletionSource();
        var list = new StackPanel { Spacing = 2 };
        list.Children.Add(new TextBlock
        {
            Text = title, FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Title.Size, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = UrbeTheme.Brush(UrbeTokens.Color.TextPrimary), Margin = new Thickness(UrbeTokens.Space.Xs, 0, UrbeTokens.Space.Xs, UrbeTokens.Space.Xs)
        });
        bool chosen = false;
        foreach (var x in items)
        {
            var item = x;
            var ink = item.Danger ? UrbeTokens.Color.Danger : UrbeTokens.Color.TextPrimary;
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = item.Label, FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Body.Size, FontWeight = FontWeight.Medium, Foreground = UrbeTheme.Brush(ink) });
            if (item.Detail is not null)
                text.Children.Add(new TextBlock { Text = item.Detail, FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Footnote.Size, Foreground = UrbeTheme.Brush(UrbeTokens.Color.TextTertiary), TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
            // icon | text in a grid: the detail wraps inside the sheet instead of being cut at its edge
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = UrbeTokens.Space.M };
            Grid.SetColumn(text, 1);
            if (item.Icon is not null)
                row.Children.Add(new Border
                {
                    Width = 40, Height = 40, CornerRadius = new CornerRadius(UrbeTokens.Radius.M),
                    Background = item.Danger ? UrbeTheme.Brush(UrbeTokens.Color.Danger, .12) : UrbeTheme.Brush(UrbeTokens.Color.SurfaceOverlay),
                    Child = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = UrbeTheme.Icon(item.Icon, 20, item.Danger ? UrbeTokens.Color.Danger : UrbeTokens.Color.TextSecondary, 1.8) }
                });
            row.Children.Add(text);
            var b = new Button
            {
                Content = row, MinHeight = 56, Padding = new Thickness(UrbeTokens.Space.Xs, UrbeTokens.Space.Xxs), CornerRadius = new CornerRadius(UrbeTokens.Radius.M),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center
            };
            b.Resources["ButtonBackgroundPointerOver"] = UrbeTheme.Brush(UrbeTokens.Color.SurfaceOverlay, .6);
            b.Resources["ButtonBackgroundPressed"] = UrbeTheme.Brush(UrbeTokens.Color.SurfaceOverlay);
            Avalonia.Automation.AutomationProperties.SetName(b, item.Detail is null ? item.Label : item.Label + ". " + item.Detail);
            Ui.UrbeMotion.Pressable(b, haptic: true);
            b.Click += async (_, _) =>
            {
                if (chosen) return;
                chosen = true;
                _ = ActionSheet.CloseAsync();
                try { if (item.Run is { } run) await run(); }
                finally { done.TrySetResult(); }
            };
            list.Children.Add(b);
        }
        void OnClosed() { ActionSheet.Closed -= OnClosed; if (!chosen) done.TrySetResult(); }
        ActionSheet.Closed += OnClosed;
        ActionSheet.Open(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        return done.Task;
    }

    /// <summary>
    /// renomearNota (final, app.js ≈2397): UD.prompt "Renomear" with the full file name, v21UniqueName in the note's
    /// folder and aplicarNomeCompletoNota. The file is moved in the vault FIRST, verified, and only then the document
    /// follows, so nothing is renamed in memory only. Unsaved text of the open note is saved before the move.
    /// </summary>
    public async Task RenameNoteAsync(string path, string? typedName = null)
    {
        if (_library is not { } library || _store?.Get(path) is not { } selected) return;
        if (!VaultWritable)
        {
            await Dialogs.AlertAsync("Renomear", "Abra a pasta do seu vault (Configurações → Pasta no dispositivo) para renomear notas.");
            return;
        }
        var typed = typedName ?? await Dialogs.PromptAsync(new PromptOptions("Renomear", Label: "Nome do arquivo",
            Value: NoteLibrary.FullNoteName(path), Hint: "Mantenha a extensão (.md, .txt, .html…) para preservar o tipo.", Confirm: "Renomear"));
        if (typed is null || _library != library || !SelectedNoteUnchanged(selected)) return;
        var plan = library.PlanRename(path, typed);
        var editing = Editor.IsVisible && Editor.Current?.Path == path;
        if (editing && Editor.HasChanges && !await Editor.SaveAsync())
        {
            await Dialogs.AlertAsync("Não foi possível renomear", "A nota tem alterações que não foram salvas no vault.");
            return;
        }
        if (string.Equals(plan.Path, path, StringComparison.Ordinal)) return;
        if (_store.Get(path) is not { } source || _vault is not { } storage || _library != library) return;
        var text = _contents.GetValueOrDefault(path, source.Content);
        bool caseOnly = string.Equals(plan.Path, path, StringComparison.OrdinalIgnoreCase);
        if (!await WriteNoteMoveAsync(source, plan.Path, 0, "Não foi possível renomear", () => storage.MoveTextFileAsync(path, plan.Path),
                async () => !caseOnly && await OnDiskAsync(plan.Path) == text && await OnDiskAsync(path) is null))
            return;
        if (_contents.Remove(path, out var content)) _contents[plan.Path] = content;
        // aplicarNomeCompletoNota: the same document at the new path, modified today
        if (_store.Get(path) is { } doc)
        {
            var moved = NoteLibrary.MoveDocument(_store, doc, plan.Path);
            library.Edited(moved.Path, moved.Content, Now);
        }
        NotesChanged();
        RefreshNotes();
        if (editing)
        {
            Editor.Renamed(plan.Path);
            Editor.Notify("Arquivo renomeado.");
        }
        await RelinkAsync([(path, plan.Path)]);
        await RetargetGraphsAsync([(path, plan.Path)]);
    }

    /// <summary>
    /// removerNota (app.js ≈1852): UD.confirm "Mover para a lixeira?", explorer.delete → trash.trash (the document kept
    /// in .urbe/trash.v2.json, removed from the store) and the editor closes. The trash is written and verified first,
    /// then the file is removed, and only then the document follows. Nothing is deleted in memory only.
    /// </summary>
    public async Task<bool> DeleteNoteAsync(string path, bool confirmed = false)
    {
        if (_store?.Get(path) is not { } selected) return false;
        var storage = _vault;
        if (!VaultWritable || storage == null)
        {
            await Dialogs.AlertAsync("Excluir", "Abra a pasta do seu vault (Configurações → Pasta no dispositivo) para excluir notas.");
            return false;
        }
        if (_trashReadOnly)
        {
            await Dialogs.AlertAsync("Excluir", "A lixeira deste vault é de outra versão do Numa e foi preservada; nada é excluído.");
            return false;
        }
        if (!confirmed && !await Dialogs.ConfirmAsync("Mover para a lixeira?",
                "“" + NoteLibrary.FullNoteName(path) + "” poderá ser restaurada pela Lixeira, em Notas.", "Mover para a lixeira", danger: true))
            return false;
        if (_vault != storage || !SelectedNoteUnchanged(selected)) return false;
        var editing = Editor.IsVisible && Editor.Current?.Path == path;
        if (editing && Editor.HasChanges && !await Editor.SaveAsync())
        {
            await Dialogs.AlertAsync("Não foi possível excluir", "A nota tem alterações que não foram salvas no vault.");
            return false;
        }
        if (_vault != storage || _store.Get(path) is not { } doc || doc.Id != selected.Id) return false;
        // the trash as it will be: nothing changes in memory until the vault holds it
        long now = Now;
        // the storage writes the trash, then removes the file: both on the disk means it is in the trash
        if (!await WriteNoteMoveAsync(doc, null, now, "Não foi possível mover para a lixeira", () => storage.TrashTextFileAsync(path, _trash.ExportWith(doc, now)),
                async () => await OnDiskAsync(path) is null && await TrashOnDiskHoldsAsync(doc.Id)))
            return false;
        _trash.Trash(_store, doc.Id, now, "explorer.delete");
        _contents.Remove(path);
        if (editing) Editor.IsVisible = false;
        NotesChanged();
        if (_batch > 0)
        {
            // many at once (UC-65): the history is written and the tree redrawn once, at the end of the batch
            CaptureRemoved(doc);
            if (++_batchDone % 10 == 0 && _batchTotal > 10) ShowLifeNotice($"Movendo para a lixeira… {_batchDone} de {_batchTotal}");
            return true;
        }
        await CaptureRemovedAsync(doc);   // document:removed → history.captureRemoved
        RefreshNotes();
        return true;
    }

    private int _batch, _batchDone, _batchTotal;

    /// <summary>
    /// UC-65: many notes to the trash in one go (a folder): the trash, holding all of them, is written and verified
    /// first, then their files are removed and the vault verified, once. Nothing changes in memory until the vault
    /// holds it; if the vault refuses half-way, it is read again so the screen shows what is on the disk.
    /// </summary>
    private async Task<bool> TrashNotesAsync(IReadOnlyList<UrbeDocument> docs)
    {
        if (_store is null || _vault is null) return false;
        if (!TrashWritable(out var problem)) { await Dialogs.AlertAsync("Excluir", problem!); return false; }
        if (docs.Count == 1) return await DeleteNoteAsync(docs[0].Path, confirmed: true);
        // the note being written is saved first, so the trash keeps what is on the screen
        var editing = Editor.IsVisible && Editor.Current?.Path is { } open && docs.Any(d => d.Path == open);
        if (editing && Editor.HasChanges && !await Editor.SaveAsync())
        {
            await Dialogs.AlertAsync("Não foi possível excluir", "A nota aberta tem alterações que não foram salvas no vault.");
            return false;
        }
        var current = docs.Select(d => _store.Get(d.Id)).OfType<UrbeDocument>().ToList();
        long now = Now;
        ShowLifeNotice($"Movendo {current.Count} notas para a lixeira…");
        try
        {
            await _vault.TrashTextFilesAsync([.. current.Select(d => d.Path)], _trash.ExportWith(current, now));
        }
        catch (Exception ex)
        {
            await Dialogs.AlertAsync("Não foi possível excluir", StorageProblems.Explain(ex));
            if (await _vault.ReloadAsync() is { } snapshot) await ShowVaultAsync(snapshot);
            return false;
        }
        foreach (var doc in current)
        {
            _trash.Trash(_store, doc.Id, now, "explorer.delete");
            _contents.Remove(doc.Path);
            CaptureRemoved(doc);
        }
        if (editing) Editor.IsVisible = false;
        NotesChanged();
        if (_batch == 0)
        {
            await SaveHistoryAsync();
            RefreshNotes();
        }
        return true;
    }

    /// <summary>
    /// UC-65: many notes to the trash at once (a folder, a selection). Each note is still trashed and verified on its
    /// own, first in the trash and then off the disk; only the history's write and the tree's redraw wait for the end.
    /// </summary>
    private async Task<T> InBatchAsync<T>(int total, Func<Task<T>> work)
    {
        if (_batch++ == 0) { _batchDone = 0; _batchTotal = total; }
        try { return await work(); }
        finally
        {
            if (--_batch == 0)
            {
                await SaveHistoryAsync();
                RefreshNotes();
            }
        }
    }

    /// <summary>The vault's files that are not notes (images, PDFs…), by path, for the Explorer.</summary>
    private readonly HashSet<string> _attachments = new(StringComparer.Ordinal);
    private bool _recoveringWrites;

    /// <summary>Notas shows the notes, every folder (empty ones too, like model.folders) and the other files.</summary>
    /// <summary>The Explorer redrawn from the vault as it is in memory (what a save or a refresh does; tests).</summary>
    public void RefreshNotesForTests() => RefreshNotes();

    private void RefreshNotes()
    {
        if (RefreshLastNames()) { _notesShown = null; return; }
        // opening Notas (or any of the many callers) with nothing changed rebuilt the tree and the Área de trabalho's
        // index of the whole vault; a note's text is an immutable string, so a new reference is a new content
        var shown = NotesFingerprint();
        if (shown == _notesShown) return;
        _notesShown = shown;
        Explorer.SetNotes(_contents.Select(n => _store?.Get(n.Key) is { } d
            ? new CityNote(n.Key, n.Value) { Title = d.Title, Modified = d.Modified ?? d.Created, Created = d.Created }
            : new CityNote(n.Key, n.Value)), _library?.Folders);
        var files = new HashSet<string>(_attachments, StringComparer.Ordinal);
        files.ExceptWith(_contents.Keys);
        Explorer.SetFiles(files);
        RefreshWorkspace();
        RememberNames();
    }

    private int? _notesShown;

    private int NotesFingerprint()
    {
        var h = new HashCode();
        h.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_store));
        foreach (var (path, text) in _contents) { h.Add(path); h.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(text)); }
        foreach (var file in _attachments) h.Add(file);
        if (_library is { } library) foreach (var folder in library.Folders) h.Add(folder);
        h.Add(_contents.Count);
        h.Add(_attachments.Count);
        return h.ToHashCode();
    }

    /// <summary>A file of the Explorer that is not a note (DEC-0045, UC-38): its preview (abrirEntradaTree → openFilePreview).</summary>
    private Task ShowFileAsync(string path) => Dialogs.IsOpen ? Task.CompletedTask : GraphDocument.IsGraphPath(path) ? OpenGraphAsync(path)
        : IsPublication(path) ? OpenPublicationAsync(path) : FilePreview.OpenAsync(path);

    private static bool IsPublication(string path) => path.EndsWith(".publication.json", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The "⋯" of a folder in the Explorer (the 1.8.4 showed no options when a folder was selected, DEC-0045, UC-38):
    /// Nova nota aqui, Nova subpasta, Renomear, Mover para (UC-54) and Mover para a lixeira.
    /// </summary>
    private Task ShowFolderMenuAsync(string folder, bool inExplorer = false)
    {
        if (Dialogs.IsOpen) return Task.CompletedTask;
        return Dialogs.MenuAsync(LastName(folder),
        [
            new("Nova nota aqui", UrbeTheme.Icons.File, NotesWhere(folder), Run: () => CreateNoteInNotesAsync(folder: folder)),
            new("Nova subpasta", UrbeTheme.Icons.Folder, "Dentro desta pasta.", Run: () => CreateFolderAsync(folder)),
            new("Novo grafo aqui", UrbeTheme.Icons.Layers, Run: () => CreateGraphAsync(folder: folder)),
            new("Renomear", UrbeTheme.Icons.Pencil, "Muda o nome da pasta.",
                Run: () => inExplorer && Explorer.BeginRename(NotesExplorer.FolderPrefix + folder) ? Task.CompletedTask : RenameFolderAsync(folder)),
            new("Mover para", UrbeTheme.Icons.Move, "A pasta e tudo o que há nela.", Run: () => MoveFolderAsync(folder)),
            new("Criar publicação desta pasta", UrbeTheme.Icons.Page, "Seleciona as notas atuais da pasta e vincula suas fontes reais.", Run: () => CreatePublicationAsync(sourceFolder: folder)),
            .. AreaMenuItems(folder),
            new("Mover para a lixeira", UrbeTheme.Icons.Trash, "A pasta e as notas dela.", Danger: true, Run: () => SelectionActionAsync("delete", [NotesExplorer.FolderPrefix + folder]))
        ]);
    }

    /// <summary>mobile-ui.js newMenu: "Criar" with Nova nota (in the selected folder), A partir de um modelo, Nova pasta
    /// and Nota de voz.</summary>
    public Task ShowNotesCreateMenuAsync()
    {
        if (Dialogs.IsOpen) return Task.CompletedTask;
        var folder = Explorer.CurrentFolder;
        var items = new List<DialogItem>
        {
            new("Nova nota", UrbeTheme.Icons.File, NotesWhere(folder), Run: () => CreateNoteInNotesAsync()),
            new("Nova pasta", UrbeTheme.Icons.Folder, NotesWhere(folder), Run: () => CreateFolderAsync(folder)),
            new("Novo grafo", UrbeTheme.Icons.Layers, "Canvas livre no vault", Run: () => CreateGraphAsync(folder: folder))
        };
        if (Documents is { } documents)
            items.Insert(2, new("Tabela de dados", UrbeTheme.Icons.List, "Criar ou abrir tabelas deste cofre", Run: () =>
            {
                if (ReferenceEquals(documents, Documents) && !StillReading()) ShowTypedData();
                return Task.CompletedTask;
            }));
        // UC-44: notes in Modelos/ are templates; with any, a note can start from one
        if (NoteTemplateEngine.Templates(_contents.Keys).Count > 0)
            items.Insert(1, new("A partir de um modelo", UrbeTheme.Icons.File, "Uma nota de “" + NoteTemplateEngine.Folder + "” ou um arquivo " + NoteTemplateEngine.Suffix + ". " + NotesWhere(folder),
                Run: () => CreateNoteFromTemplateAsync()));
        if (CanRecoverPortableTables)
            items.Add(PortableRecovery());
        if (QuickVoiceItem() is { } voice) items.Add(voice);
        return Dialogs.MenuAsync("Criar", items);
    }

    /// <summary>
    /// UC-44 (DEC-0045): "A partir de um modelo" — pick a note of Modelos/, name the new note, and it is created (the
    /// same verified path as Nova nota) with the template's content, {{titulo}} and {{data}} filled in and each other
    /// {{campo}} asked for after the name.
    /// </summary>
    public async Task CreateNoteFromTemplateAsync(string? templatePath = null, string? typedName = null, string? folder = null)
    {
        var sourceVault = _vault;
        var sourceKey = sourceVault?.AtlasVaultSessionKey;
        var sourceStore = _store;
        var sourceAccount = AccountNoteCreated;
        bool SameTemplateVault() => ReferenceEquals(_vault, sourceVault) && sourceKey == _vault?.AtlasVaultSessionKey &&
            ReferenceEquals(_store, sourceStore) && ReferenceEquals(AccountNoteCreated, sourceAccount);
        var templates = NoteTemplateEngine.Templates(_contents.Keys);
        if (templates.Count == 0) return;
        if (templatePath is null)
        {
            var pick = await Dialogs.ChooseAsync("A partir de um modelo",
                templates.Select(p => new DialogItem(NoteTemplateEngine.NameOf(p), UrbeTheme.Icons.File)).ToList(),
                "Notas da pasta “" + NoteTemplateEngine.Folder + "” e arquivos " + NoteTemplateEngine.Suffix + ".");
            if (pick is not { } i) return;
            templatePath = templates[i];
        }
        if (!SameTemplateVault() || !_contents.TryGetValue(templatePath, out var template)) return;
        // CST-046: [Nome] written as if it were a field is not one; say so, and offer to make it one
        if (NoteTemplateEngine.InputFields(template).Count == 0 && NoteTemplateEngine.BracketPlaceholders(template) is { Count: > 0 } brackets)
        {
            var shown = string.Join(", ", brackets.Take(4).Select(b => "[" + b + "]")) + (brackets.Count > 4 ? "…" : "");
            var choice = await Dialogs.ChooseAsync("Campos entre colchetes",
            [
                new DialogItem("Converter em campos", UrbeTheme.Icons.Pencil, "Troca no modelo cada [Texto] por {{Texto}}, que o formulário pergunta."),
                new DialogItem("Usar como está", UrbeTheme.Icons.File, "Os colchetes ficam como texto na nota nova.")
            ], "Este modelo tem " + shown + ". Texto entre colchetes não vira pergunta: um campo do modelo se escreve {{Nome}}.");
            if (choice is null || !SameTemplateVault()) return;
            if (choice == 0 && _store?.Get(templatePath) is { } templateDoc)
            {
                try
                {
                    var converted = NoteTemplateEngine.ConvertBrackets(template);
                    await ((IAssistantApp)this).SaveNoteAsync(templateDoc, converted);
                    template = converted;
                }
                catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
                { await Dialogs.AlertAsync("Modelo não alterado", error.Message); return; }
            }
        }
        if (!SameTemplateVault()) return;
        folder ??= Explorer.CurrentFolder;
        FormDraftStore? completedDrafts = null;
        bool fillInEditor = false;
        string? completedKey = null, completedPath = null;
        var createdPath = await CreateNoteInNotesAsync(typedName, folder, async name =>
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            if (NoteTemplateEngine.InputFields(template).Count > 0 || template.Contains("<!-- urbe-form ", StringComparison.Ordinal))
            {
                try
                {
                    var definition = FormDefinition.FromTemplate(NoteTemplateEngine.NameOf(templatePath), template);
                    if (!SameTemplateVault()) return null;
                    // Only persist/resume a draft when the native storage can identify its exact vault.
                    // Old name-only keys cannot safely prove which cofre (or account) owned an answer.
                    var destination = (folder.Length > 0 ? folder + "/" : "") + name + (ArtifactModel.IsText(name) ? "" : ".md");
                    IAssistantStorage storage = !string.IsNullOrEmpty(sourceKey) && UrbeApp.AssistantFolder is { } formFolder
                        ? new FolderAssistantStorage(formFolder) : new MemoryAssistantStorage();
                    var drafts = new FormDraftStore(storage);
                    var key = FormDraftStore.ScopedTemplateKey(string.IsNullOrEmpty(sourceKey) ? "ephemeral" : sourceKey, templatePath, destination);
                    var session = drafts.LoadOrCreate(key, definition, template, out var left);
                    if (left.Count > 0)
                        await Dialogs.AlertAsync("O modelo mudou", "As respostas que você deixou continuam onde o modelo ainda tem os mesmos campos. Estas não cabem mais nele:\n\n" +
                            string.Join("\n", left.Select(l => "• " + l.Label + ": " + l.Value)));
                    if (!SameTemplateVault()) return null;
                    var (answers, inEditor) = await Dialogs.TemplateFormAsync(session, () => drafts.Save(key, session),
                        _store?.List().Where(d => ArtifactModel.IsNote(d.Path)).Select(d => d.Path).ToArray(), _library?.Folders);
                    if (!SameTemplateVault()) return null; // leave the originating draft intact
                    if (answers is null) { drafts.Delete(key); return null; }
                    foreach (var entry in session.TemplateValues()) values[entry.Key] = entry.Value;
                    fillInEditor = inEditor;
                    completedDrafts = drafts;
                    completedKey = key;
                    completedPath = destination;
                }
                catch (Exception error) when (error is ArgumentException or IOException or System.Text.Json.JsonException)
                { await Dialogs.AlertAsync("Formulário do modelo", error.Message); return null; }
            }
            var title = ArtifactModel.IsText(name) ? System.IO.Path.GetFileNameWithoutExtension(name) : name;
            // CST-050: what was answered is in the note; the rest is left blank to be written in the editor
            return fillInEditor
                ? NoteTemplateEngine.FillPartially(template, title, DateTime.Now, values.Where(v => v.Value.Length > 0).ToDictionary(v => v.Key, v => v.Value))
                : NoteTemplateEngine.Fill(template, title, DateTime.Now, values);
        }, syncGeneratedNote: true);
        if (SameTemplateVault() && completedDrafts is not null && completedKey is not null &&
            completedPath is not null && createdPath == completedPath && _contents.ContainsKey(completedPath))
        {
            try { completedDrafts.Delete(completedKey); }
            catch (IOException error) { ShowLifeNotice("A nota foi criada, mas o rascunho não pôde ser removido: " + error.Message); }
        }
    }

    /// <summary>mobile-ui.js where(folder).</summary>
    private static string NotesWhere(string folder) => folder.Length > 0 ? "Em “" + folder + "”." : "Na raiz das notas.";

    /// <summary>mobile-ui.js cleanName.</summary>
    private static string CleanNoteName(string? s)
    {
        var t = System.Text.RegularExpressions.Regex.Replace((s ?? "").Trim(), "[\\\\/:*?\"<>|\u0000-\u001f]", "-");
        t = System.Text.RegularExpressions.Regex.Replace(t, "^\\.+|\\.+$", "");
        return t.Length > 90 ? t[..90] : t;
    }

    /// <summary>
    /// mobile-ui.js createNote: "Nova nota" in the selected folder (or the root), "Ex.: Ideias", a name without an
    /// extension becomes .md, a name already taken there is refused; the empty file is written to the vault first, then
    /// its document is created (explorer.create) and it opens.
    /// </summary>
    /// <summary>CST-235 "Salvar página como nota": a new note with the page's text, its address and the day; the page stays open.</summary>
    public async Task SaveWebPageAsync(string url, WebClip.Page page)
    {
        var content = WebClip.Note(url, page, DateTime.Now);
        var name = CleanNoteName(page.Title);
        var path = await CreateNoteInNotesAsync(name.Length > 0 && _store?.Get((Explorer.CurrentFolder.Length > 0 ? Explorer.CurrentFolder + "/" : "") + name + ".md") is null ? name : null,
            contentFor: _ => Task.FromResult<string?>(content), open: false);
        if (path is not null) _notice.Show("Página salva em " + path + ".", TimeSpan.FromSeconds(8), "Abrir", () => { CloseNotesOverEditor(); Editor.Open(new CityNote(path, _contents.GetValueOrDefault(path, content))); });
    }

    public async Task<string?> CreateNoteInNotesAsync(string? typedName = null, string? folder = null, Func<string, Task<string?>>? contentFor = null, bool open = true,
        bool syncGeneratedNote = false)
    {
        if (_library is not { } library || _store is not { } store || _vault is not { } vault) return null;
        if (!VaultWritable)
        {
            await Dialogs.AlertAsync("Nova nota", "Abra a pasta do seu vault (Configurações → Pasta no dispositivo) para criar notas.");
            return null;
        }
        folder ??= Explorer.CurrentFolder;
        string PathOf(string name)
        {
            if (!ArtifactModel.IsText(name)) name += ".md";
            return (folder.Length > 0 ? folder + "/" : "") + name;
        }
        // Only explicit user-created notes (including template notes) are eligible here.
        // Do not change the policy for other generated/received content at this entry point.
        var accountCreate = contentFor is null || syncGeneratedNote ? AccountNoteCreated : null;
        var currentAccount = AccountNoteCreated;
        var vaultKey = vault.AtlasVaultSessionKey;
        bool SameTarget() => ReferenceEquals(vault, _vault) && vaultKey == _vault?.AtlasVaultSessionKey &&
            ReferenceEquals(store, _store) && ReferenceEquals(library, _library) &&
            ReferenceEquals(currentAccount, AccountNoteCreated) && VaultWritable;
        var raw = typedName ?? await Dialogs.PromptAsync(new PromptOptions("Nova nota", Label: "Nome", Placeholder: "Ex.: Ideias",
            Hint: NotesWhere(folder) + " Sem extensão, será salva como .md.", Confirm: "Criar nota",
            Validate: v => CleanNoteName(v) is not { Length: > 0 } n ? "Use um nome válido." : store.Get(PathOf(n)) is not null ? "Já existe uma nota com esse nome aqui." : null));
        var name = CleanNoteName(raw);
        if (name.Length == 0 || !SameTarget()) return null;
        var path = PathOf(name);
        if (store.Get(path) is not null || _contents.ContainsKey(path)) return null;
        // UC-44: a note made from a template starts with its filled-in content (null: the person gave up)
        var content = contentFor is null ? "" : await contentFor(name);
        if (content is null || !SameTarget() || store.Get(path) is not null || _contents.ContainsKey(path)) return null;
        if (accountCreate is not null && (vault is not ISessionNoteStorage || string.IsNullOrEmpty(vaultKey))) return null;
        PrepareAccountNoteWrite(accountCreate, vaultKey, path, content, created: true);
        // The same captured vault and account must still own the write after a form or retry.
        Task Write()
        {
            if (!SameTarget()) throw new InvalidOperationException("O cofre mudou durante a criação da nota.");
            return vault is ISessionNoteStorage session && !string.IsNullOrEmpty(vaultKey)
                ? session.CreateInSessionAsync(vaultKey, path, content, CancellationToken.None)
                : vault.CreateTextFileAsync(path, content);
        }
        if (!await WriteOrAskAsync("Não foi possível criar a nota", Write,
                async () => SameTarget() && await OnDiskAsync(path) == content, SameTarget) || !SameTarget())
            return null;
        library.AddNote(path, content, Now);
        _contents[path] = content;
        NotesChanged();
        PublishAccountNoteWrite(accountCreate, AccountNoteCreated, vaultKey, path, content);
        RefreshNotes();
        // document.open: touchRecent is not called by createNote; the editor opens
        if (open)
        {
            CloseNotesOverEditor();
            Editor.Open(new CityNote(path, content));
            Editor.SetCreatedAppearance();
        }
        return path;
    }

    /// <summary>
    /// mobile-ui.js deleteSelected: folders inside another selected folder and notes inside a selected folder are
    /// dropped; one confirmation ("Excluir a pasta “X”?" / "Excluir 1 pasta e 2 notas?" with how many notes go to the
    /// Lixeira, or "Mover para a lixeira?" for notes only); then explorer.deleteFolder for each folder and
    /// explorer.delete for the notes.
    /// </summary>
    /// <summary>CST-210: subtitles of a transcription note, as the person reviewed it (SRT or WebVTT).</summary>
    public async Task ExportSubtitlesAsync(string notePath, string markdown)
    {
        var cues = Subtitles.FromTranscript(markdown);
        if (cues.Count == 0) { await Dialogs.AlertAsync("Exportar legendas", "A nota não tem trechos com horário e texto."); return; }
        var choice = await Dialogs.ChooseAsync("Exportar legendas", [new DialogItem("SRT", Detail: "O formato mais aceito por players e editores de vídeo."), new DialogItem("WebVTT", Detail: "O formato das páginas web (tag <track>).")]);
        if (choice is not { } k) return;
        var vtt = k == 1;
        var name = System.IO.Path.GetFileNameWithoutExtension(notePath).Replace(" — transcrição", "") + (vtt ? ".vtt" : ".srt");
        var bytes = System.Text.Encoding.UTF8.GetBytes(vtt ? Subtitles.ToVtt(cues) : Subtitles.ToSrt(cues));
        try
        {
            var saved = SavePageFile is { } save ? await save(name, bytes) : await SavePublicationFileAsync(name, bytes, vtt ? "vtt" : "srt", vtt ? "text/vtt" : "application/x-subrip");
            if (saved == true) ShowLifeNotice(cues.Count + " legendas salvas.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        { await Dialogs.AlertAsync("Não foi possível salvar as legendas", StorageProblems.Explain(ex)); }
    }

    /// <summary>CST-226: the things that depend on a note, each one openable.</summary>
    public async Task ShowNoteUsageAsync(string notePath)
    {
        if (_store?.Get(notePath) is not { } note) return;
        var usage = NoteUsage.Of(_store, note);
        if (usage.Count == 0) { await Dialogs.AlertAsync("Onde esta nota é usada", "Nada depende desta nota: nenhuma publicação, bloco de dados, barra de progresso, incorporação ou ligação."); return; }
        var items = usage.Select(u => new DialogItem(System.IO.Path.GetFileNameWithoutExtension(u.Path).Replace(".publication", ""),
            u.Kind == NoteUsage.Publication ? UrbeTheme.Icons.Page : UrbeTheme.Icons.File, u.Kind + " · " + u.Detail)).ToList();
        var choice = await Dialogs.ChooseAsync("Onde esta nota é usada", items, usage.Count + (usage.Count == 1 ? " item depende" : " itens dependem") + " desta nota.");
        if (choice is not { } k) return;
        var chosen = usage[k];
        if (chosen.Kind == NoteUsage.Publication) await OpenPublicationAsync(chosen.Path);
        else OpenNoteByPath(chosen.Path);
    }

    private async Task DeleteSelectionAsync(IReadOnlyList<string> selection)
    {
        var folders = selection.Where(x => x.StartsWith(NotesExplorer.FolderPrefix, StringComparison.Ordinal))
            .Select(x => x[NotesExplorer.FolderPrefix.Length..]).Where(f => f.Length > 0).ToList();
        folders = folders.Where(f => !folders.Any(g => g != f && f.StartsWith(g + "/", StringComparison.Ordinal))).ToList();
        bool Within(string path) => folders.Any(f => path.StartsWith(f + "/", StringComparison.Ordinal));
        var chosen = selection.Where(x => !x.StartsWith(NotesExplorer.FolderPrefix, StringComparison.Ordinal) && !Within(x)).ToList();
        // the vault's other files chosen with them have no Lixeira: they are deleted for good, and the question says so
        var files = chosen.Where(x => _attachments.Contains(x)).ToList();
        var notes = chosen.Where(x => !_attachments.Contains(x)).ToList();
        if (notes.Count == 0 && folders.Count == 0 && files.Count == 0) return;
        static string Plural(int n, string one, string many) => n.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);
        string title, message;
        if (folders.Count > 0)
        {
            if (!TrashWritable(out var problem)) { await Dialogs.AlertAsync("Excluir", problem!); return; }
            int total = notes.Count + folders.Sum(f => NoteLibrary.FolderDocuments(_store!, f).Count);
            title = folders.Count == 1 && notes.Count == 0
                ? "Excluir a pasta “" + LastName(folders[0]) + "”?"
                : "Excluir " + string.Join(" e ", new[] { Plural(folders.Count, "pasta", "pastas"), notes.Count > 0 ? Plural(notes.Count, "nota", "notas") : "" }.Where(x => x.Length > 0)) + "?";
            message = total > 0
                ? Plural(total, "nota vai", "notas vão") + " para a Lixeira e " + (total == 1 ? "pode" : "podem") + " ser restaurada" + (total == 1 ? "" : "s") + ". Outros arquivos da pasta ficam no vault."
                : "A pasta está vazia.";
        }
        else if (notes.Count > 0)
        {
            title = "Mover para a lixeira?";
            message = notes.Count == 1 ? "A nota poderá ser restaurada pela Lixeira." : notes.Count + " notas poderão ser restauradas pela Lixeira.";
        }
        else
        {
            title = files.Count == 1 ? "Excluir “" + files[0][(files[0].LastIndexOf('/') + 1)..] + "”?" : "Excluir " + files.Count + " arquivos?";
            message = "";
        }
        if (files.Count > 0)
            message = (message.Length > 0 ? message + "\n\n" : "") + (files.Count == 1 ? "1 arquivo (imagem, PDF, áudio…) será apagado do vault de vez: arquivos não vão para a Lixeira."
                : files.Count + " arquivos (imagens, PDFs, áudio…) serão apagados do vault de vez: arquivos não vão para a Lixeira.");
        // CST-226: what depends on the notes is said before they go (nothing dependent is changed)
        if (_store is { } usageStore)
        {
            // one pass over the vault for every note chosen (each one read the whole vault before)
            var docs = notes.Select(p => usageStore.Get(p)).OfType<UrbeDocument>().ToList();
            var usage = NoteUsage.OfMany(usageStore, docs);
            var impact = docs.Select(d => NoteUsage.Summary(usage[d.Id])).OfType<string>().ToList();
            if (impact.Count > 0) message += "\n\n" + string.Join("\n", impact.Take(3)) + "\nEsses itens vão mostrar a fonte como indisponível até você restaurar a nota.";
        }
        var bound = _accountTables;
        var single = bound?.Notes != null && notes.Count == 1 && folders.Count == 0 && files.Count == 0
            ? _store?.Get(notes[0]) : null;
        if (!await Dialogs.ConfirmAsync(title, message, folders.Count > 0 || files.Count > 0 ? "Excluir" : "Mover para a lixeira", danger: true)) return;
        if (single != null)
        {
            if (Current(bound!) && SelectedNoteUnchanged(single) && await DeleteNoteAsync(single.Path, confirmed: true))
                Explorer.ClearSelection();
            return;
        }
        await InBatchAsync(notes.Count + folders.Sum(f => NoteLibrary.FolderDocuments(_store!, f).Count), async () =>
        {
            foreach (var f in folders)
                if (!await DeleteFolderAsync(f)) break;
            var picked = notes.Select(p => _store?.Get(p)).OfType<UrbeDocument>().ToList();
            if (picked.Count > 0) await TrashNotesAsync(picked);
            foreach (var file in files) await DeleteAttachmentAsync(file, confirmed: true);
            return true;
        });
        Explorer.ClearSelection();
    }

    /// <summary>
    /// mobile-ui.js moreMenu ("Notas") with the items the native app has, in its order: Buscar notas, Comandos,
    /// Recentes, Favoritos, Importar arquivos (into the open folder), Exportar tudo (.zip), Lixeira (n item(ns)) and
    /// Pasta do Urbe no dispositivo.
    /// </summary>
    public Task ShowNotesMenuAsync()
    {
        if (Dialogs.IsOpen) return Task.CompletedTask;
        int n = _trash.Items.Count;
        var search = new DialogItem("Buscar notas", UrbeTheme.Icons.SearchUi, "No texto e nos nomes das notas", Run: () => { Search.OpenQuickOpen(); return Task.CompletedTask; });
        var commands = new DialogItem("Comandos", UrbeTheme.Icons.Layers, "Abra a paleta de ações do Numa", Run: () => { Search.OpenPalette(); return Task.CompletedTask; });
        var sort = new DialogItem("Ordenar notas", "M3 5h12 M3 11h9 M3 17h6 M18 5v14 M14 15l4 4 4-4", ExplorerState.Sort switch { "modificadas" => "Modificadas por último primeiro", "criadas" => "Criadas por último primeiro", _ => "Por nome" },
            Run: () => ChooseSortAsync());
        var trash = new DialogItem("Lixeira", UrbeTheme.Icons.Trash, Detail: n == 0 ? "Vazia" : n == 1 ? "1 item" : $"{n} itens",
            Run: () => { ShowTrashView(); return Task.CompletedTask; });
        if (Explorer.Overlaid && !SidebarDocked)
            return Dialogs.MenuAsync("Arquivos", [sort, search, commands, trash]);
        return Dialogs.MenuAsync("Explorer",
        [
            search,
#if NUMA_IDENTITY_PILOT
            .. IdentityActions(),
#endif
            .. AccountTableActions(),
            .. MessageActions(),
            commands,
            new DialogItem("Recentes", UrbeTheme.Icons.Clock, Run: () => { ShowCollection("recent"); return Task.CompletedTask; }),
            new DialogItem("Favoritos", UrbeTheme.Icons.Star, Run: () => { ShowCollection("favorites"); return Task.CompletedTask; }),
            sort,
            new DialogItem("Constelação", UrbeTheme.Icons.Star, "As notas como um céu à noite", Run: () => ShowConstellationAsync()),
            new DialogItem("Grafos", UrbeTheme.Icons.Layers, "Criar e navegar em grafos livres", Run: () => ShowGraphsHomeAsync()),
            new DialogItem("Importar arquivos", UrbeTheme.Icons.Upload, "Notas, pastas ou .zip do aparelho", Run: () => ImportAsync(Explorer.CurrentFolder)),
            new DialogItem("Exportar tudo (.zip)", UrbeTheme.Icons.Download, "Cópia de segurança das notas e tabelas de dados", Run: () => ExportAsync()),
            trash,
            new DialogItem("Dados do aplicativo", UrbeTheme.Icons.Storage, "O que o Numa guarda e onde", Run: () => ShowAppDataAsync()),
            .. (_vault is null ? Array.Empty<DialogItem>() :
                [new DialogItem("Pasta do Numa no dispositivo", UrbeTheme.Icons.Storage, "Escolher onde os arquivos ficam salvos", Run: () => OpenVaultAsync())])
        ]);
    }

    /// <summary>How the notes of each folder are ordered in the tree (kept on this device); folders stay first.</summary>
    public async Task ChooseSortAsync()
    {
        var options = new (string Id, DialogItem Item)[]
        {
            ("nome", new DialogItem("Por nome", UrbeTheme.Icons.Notes, "De A a Z")),
            ("modificadas", new DialogItem("Modificadas por último", UrbeTheme.Icons.Clock, "As que você mexeu por último primeiro")),
            ("criadas", new DialogItem("Criadas por último", UrbeTheme.Icons.Plus, "As mais novas primeiro"))
        };
        if (await Dialogs.ChooseAsync("Ordenar notas", options.Select(o => o.Item).ToList()) is not { } chosen) return;
        ExplorerState.Sort = options[chosen].Id;
        Explorer.Resort();
    }

    /// <summary>Where the .zip goes (a save dialog); the tests replace it. Null = cancelled.</summary>
    public Func<byte[], Task<bool?>>? SaveExport { get; set; }

    /// <summary>
    /// app.js exportarVault: the pending note and map are written first, then every physical file of the vault except
    /// the journals goes into "Urbe-vault.zip" with the urbe-export.json manifest (VaultArchive.Export, REQ-044).
    /// "Vault completo exportado." or "Falhou ao exportar: …". Only reads the vault.
    /// </summary>
    public async Task ExportAsync()
    {
        if (_vault is not { IsConnected: true } vault || _snapshot is null)
        {
            ShowLifeNotice("Abra o Numa antes de exportar.");
            return;
        }
        if (!ReferenceEquals(vault, LocalRestoreStorage))
        {
            ShowLifeNotice("Para exportar um backup local, abra a pasta do dispositivo.");
            return;
        }
        try
        {
            var snapshot = _snapshot;
            var typedDirectory = TypedDataDirectory();
            if (Editor.HasChanges && Editor.SaveOnClose && !await Editor.SaveAsync()) throw new IOException("a nota aberta não foi salva");
            await FlushPendingAsync();
            var files = await vault.ReadAllFilesAsync();
            if (!ReferenceEquals(vault, _vault) || !ReferenceEquals(snapshot, _snapshot) ||
                typedDirectory != TypedDataDirectory())
                throw new IOException("o vault mudou durante a exportação");
            var zip = VaultArchive.Export(files, new VaultArchiveExportOptions
            {
                AppVersion = "urbe-native-preview",
                VaultName = vault.VaultName,
                VaultFormatVersion = snapshot.VaultFormatVersion,
                TypedDataSnapshot = SnapshotTypedDataForExport(typedDirectory),
                // collectState: this device's preferences that travel with the export (tips, editor session, plugin approvals; never AI keys)
                State = VaultExportStatePolicy.Collect(Customization.Device.All(), "Urbe")
            });
            var saved = await (SaveExport ?? SaveZipAsync)(zip.Bytes.ToArray());
            if (saved == true) ShowLifeNotice("Vault completo exportado.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowLifeNotice("Falhou ao exportar: " + ex.Message);
        }
    }

    private async Task<bool?> SaveZipAsync(byte[] bytes)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanSave: true } storage)
            throw new NotSupportedException("este aparelho não permite salvar arquivos");
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exportar tudo (.zip)",
            SuggestedFileName = "Urbe-vault.zip",
            DefaultExtension = "zip",
            FileTypeChoices = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"], MimeTypes = ["application/zip"] }]
        });
        if (file is null) return null;
        await using var stream = await file.OpenWriteAsync();
        await stream.WriteAsync(bytes);
        return true;
    }

    /// <summary>show('recent') / show('favorites'): model.listRecent / listFavorites (notes that still exist).</summary>
    public void ShowCollection(string view)
    {
        var ids = view == "recent" ? ExplorerState.Recent : ExplorerState.Favorites;
        var notes = ids.Select(id => _store?.Get(id)).Where(d => d is not null && _contents.ContainsKey(d.Path))
            .Select(d => new CityNote(d!.Path, _contents[d.Path])).ToList();
        Explorer.ShowCollection(view == "recent"
            ? new NotesExplorer.Collection("Recentes", notes, "Nada recente", "As notas que você abrir aparecem aqui.")
            : new NotesExplorer.Collection("Favoritos", notes, "Nenhum favorito", "Selecione notas (toque e segure) e escolha Favoritar."));
    }

    /// <summary>
    /// The selection bar of Notas (mobile-ui.js): Abrir (the first note, touchRecent), Favoritar, Mover para pasta
    /// (explorer.move), Duplicar (explorer.duplicate), Agrupar em nova pasta and Mover para a lixeira (explorer.delete,
    /// one confirmation for all). Files are written (and verified) before the documents change; the selection is cleared
    /// after the action (model.clear()).
    /// </summary>
    public async Task SelectionActionAsync(string action, IReadOnlyList<string> selection)
    {
        if (selection.Count == 0) return;
        if (action == "delete")
        {
            await DeleteSelectionAsync(selection);
            return;
        }
        // the actions that only apply to notes (renderBar disables them when only folders are selected)
        var paths = selection.Where(x => !x.StartsWith(NotesExplorer.FolderPrefix, StringComparison.Ordinal)).ToList();
        if (paths.Count == 0) return;
        switch (action)
        {
            case "open":
                Explorer.ClearSelection();
                if (_contents.TryGetValue(paths[0], out var text))
                {
                    if (_store?.Get(paths[0]) is { } d) ExplorerState.TouchRecent(d.Id);
                    CloseNotesOverEditor();
                    Editor.Open(new CityNote(paths[0], text));
                }
                return;
            case "favorite":
                foreach (var p in paths) if (_store?.Get(p) is { } d) ExplorerState.Favorite(d.Id);
                Explorer.ClearSelection();
                return;
            case "move":
                await MoveToFolderAsync(paths);
                return;
            case "duplicate":
                await DuplicateNotesAsync(paths);
                return;
            case "publication":
                Explorer.ClearSelection();
                await CreatePublicationAsync(sourcePaths: paths);
                return;
            case "group":
                await GroupIntoFolderAsync(paths);
                return;
        }
    }

    /// <summary>folders(): every folder of the Notas tree (recorded ones and the folders of files), depth first, each
    /// level sorted by name (localeCompare).</summary>
    private List<string> NoteFolders()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        void Add(string folder) { for (var f = folder; f.Length > 0; f = DirOf(f)) all.Add(f); }
        foreach (var f in _library?.Folders ?? []) Add(f);
        foreach (var path in _contents.Keys) Add(DirOf(path));
        var output = new List<string>();
        void Walk(string parent)
        {
            var kids = all.Where(f => DirOf(f) == parent).OrderBy(LastName, StringComparer.CurrentCulture);
            foreach (var k in kids) { output.Add(k); Walk(k); }
        }
        Walk("");
        return output;
    }

    /// <summary>moveSelected: D.choose "Mover para" (Raiz + every folder), then explorer.move for each note.</summary>
    private async Task MoveToFolderAsync(IReadOnlyList<string> paths)
    {
        if (_store is null) return;
        if (!VaultWritable)
        {
            await Dialogs.AlertAsync("Mover", NoVaultMessage);
            return;
        }
        if (await ChooseFolderAsync(current: SharedFolder(paths)) is not { } folder) return;
        await MoveNotesAndFilesToAsync(paths, folder);
    }

    /// <summary>Notes and the vault's other files (images, PDFs, audio) chosen together go to one folder: the notes as
    /// notes (ids, dates, links), each file with the links to it updated.</summary>
    private async Task MoveNotesAndFilesToAsync(IReadOnlyList<string> paths, string folder)
    {
        var files = paths.Where(p => _attachments.Contains(p)).ToList();
        var notes = paths.Where(p => !_attachments.Contains(p)).ToList();
        if (notes.Count > 0) await MoveNotesToAsync(notes, folder);
        foreach (var file in files)
        {
            var to = (folder.Length > 0 ? folder + "/" : "") + file[(file.LastIndexOf('/') + 1)..];
            if (to != file) await MoveAttachmentToAsync(file, to, files.Count == 1 ? "Arquivo movido." : "Arquivos movidos.");
        }
    }

    /// <summary>uiDestinoRegiao("Mover para"): Raiz or one of the folders; "" is the root, null when cancelled. A folder
    /// being moved leaves itself and the folders below it out (UC-54).</summary>
    /// <summary>
    /// "Mover para": Raiz and the folders, without the folder being moved and its subfolders (<paramref name="except"/>)
    /// nor the folder the items are already in (<paramref name="current"/>, CST-039: choosing it would do nothing).
    /// </summary>
    private async Task<string?> ChooseFolderAsync(string? except = null, string? current = null)
    {
        var folders = NoteFolders();
        if (except is { Length: > 0 }) folders.RemoveAll(f => f == except || f.StartsWith(except + "/", StringComparison.Ordinal));
        if (current is { Length: > 0 }) folders.Remove(current);
        var targets = new List<string>();
        var options = new List<DialogItem>();
        if (current is not "") { targets.Add(""); options.Add(new("Raiz", UrbeTheme.Icons.Notes, "Fora de qualquer pasta")); }
        foreach (var f in folders) { targets.Add(f); options.Add(new DialogItem(LastName(f), UrbeTheme.Icons.Folder, f)); }
        if (options.Count == 0)
        {
            await Dialogs.AlertAsync("Mover para", "Não há outra pasta para onde mover. Crie uma pasta primeiro.");
            return null;
        }
        if (await Dialogs.ChooseAsync("Mover para", options) is not { } chosen) return null;
        return targets[chosen];
    }

    /// <summary>The folder every one of <paramref name="paths"/> is in, or null when they are in different folders.</summary>
    private static string? SharedFolder(IReadOnlyList<string> paths) =>
        paths.Count > 0 && paths.Select(DirOf).Distinct(StringComparer.Ordinal).Count() == 1 ? DirOf(paths[0]) : null;

    /// <summary>explorer.move of each note into <paramref name="folder"/> ("" = the root): the file first, then the
    /// document (modified today). Also what dragging notes onto a folder in the Explorer does (DEC-0045, UC-38).</summary>
    public async Task MoveNotesToAsync(IReadOnlyList<string> paths, string folder)
    {
        if (_library is not { } library || _store is null) return;
        if (!VaultWritable)
        {
            await Dialogs.AlertAsync("Mover", NoVaultMessage);
            return;
        }
        long now = Now;
        var moves = new List<(string From, string To)>();
        foreach (var from in paths)
        {
            if (_store.Get(from) is not { } doc) continue;
            var to = NoteLibrary.FolderMovePath(_store, doc, folder);
            if (to == from) continue;
            if (Editor.IsVisible && Editor.Current?.Path == from && Editor.HasChanges && !await Editor.SaveAsync()) continue;
            var text = _contents.GetValueOrDefault(from) ?? doc.Content;
            if (!await WriteOrAskAsync("Não foi possível mover “" + NoteLibrary.FullNoteName(from) + "”", () => _vault!.MoveTextFileAsync(from, to),
                    async () => await OnDiskAsync(to) == text && await OnDiskAsync(from) is null))
                break;
            if (_contents.Remove(from, out var content)) _contents[to] = content;
            var moved = NoteLibrary.MoveDocument(_store, doc, to);
            library.Edited(moved.Path, moved.Content, now);
            library.AddFolder(folder);
            if (Editor.IsVisible && Editor.Current?.Path == from) Editor.Renamed(to);
            moves.Add((from, to));
        }
        NotesChanged();
        RefreshNotes();
        await RelinkAsync(moves);
        await RetargetGraphsAsync(moves);
    }

    /// <summary>duplicateSelected: explorer.duplicate for each note — "X cópia.ext" in the same folder with the same
    /// text. The new file is written first.</summary>
    private async Task DuplicateNotesAsync(IReadOnlyList<string> paths)
    {
        if (_store is null) return;
        if (!VaultWritable)
        {
            await Dialogs.AlertAsync("Duplicar", NoVaultMessage);
            return;
        }
        long now = Now;
        foreach (var from in paths)
        {
            if (_store.Get(from) is not { } doc) continue;
            int dot = doc.Path.LastIndexOf('.');
            var target = NoteLibrary.UniqueDocumentPath(_store, (dot >= 0 ? doc.Path[..dot] : doc.Path) + " cópia" + (dot >= 0 ? doc.Path[dot..] : ""));
            var content = _contents.GetValueOrDefault(from, doc.Content);
            if (!await WriteOrAskAsync("Não foi possível duplicar “" + NoteLibrary.FullNoteName(from) + "”", () => _vault!.CreateTextFileAsync(target, content),
                    async () => await OnDiskAsync(target) == content))
                break;
            var copy = NoteLibrary.DuplicateDocument(_store, doc with { Content = content }, now);
            _contents[copy.Path] = content;
        }
        NotesChanged();
        RefreshNotes();
    }

    /// <summary>Where each note of the Lixeira came from (tests).</summary>
    public IReadOnlyList<string> TrashOriginalPaths() => _trash.Items.Select(i => (string?)i["originalPath"] ?? "").ToList();

    /// <summary>show('trash'): the Lixeira in Notas.</summary>
    public void ShowTrashView() => Explorer.ShowTrash(_trash.Items.Select(i =>
        new NotesExplorer.TrashEntry((string?)i["document"]?["id"] ?? "", (string?)i["document"]?["title"] ?? "", (string?)i["originalPath"] ?? "")).ToList());

    private bool TrashWritable(out string? problem)
    {
        problem = !VaultWritable || _store is null
            ? "Abra a pasta do seu vault (Configurações → Pasta no dispositivo) para usar a lixeira."
            : _trashReadOnly ? "A lixeira deste vault é de outra versão do Numa e foi preservada." : null;
        return problem is null;
    }

    /// <summary>
    /// Restaurar (trash.restore): the note goes back to its path with its id and dates. The file is created in the vault
    /// first, then the trash is rewritten without it; a document already at that path is refused.
    /// </summary>
    public async Task RestoreFromTrashAsync(string id)
    {
        if (!TrashWritable(out var problem)) { await Dialogs.AlertAsync("Lixeira", problem!); return; }
        var item = _trash.Items.FirstOrDefault(i => (string?)i["document"]?["id"] == id);
        if (item is null || _library is not { } library) return;
        var path = (string?)item["originalPath"] ?? (string?)item["document"]?["path"] ?? "";
        var content = (string?)item["document"]?["content"] ?? "";
        if (_store!.Get(path) is not null || _contents.ContainsKey(path))
        {
            await Dialogs.AlertAsync("Não foi possível restaurar", "Já existe uma nota em " + path + ". Renomeie ou mova essa nota e restaure de novo.");
            return;
        }
        // the note is written back first (a try that wrote it already finds it there), then the trash without it
        if (!await WriteOrAskAsync("Não foi possível restaurar", () => _vault!.CreateTextFileAsync(path, content),
                async () => await OnDiskAsync(path) == content))
            return;
        bool trashWritten = await WriteOrAskAsync("A nota voltou, mas a lixeira não foi atualizada", () => _vault!.SaveTrashAsync(_trash.ExportAfter(t => t.Purge(id))),
            async () => !await TrashOnDiskHoldsAsync(id));
        var doc = library.Restore(_trash.Restore(_store!, id)!, Now);
        // the note is back on the disk either way: it is shown; a trash not rewritten still lists it until the next write
        if (!trashWritten) ShowLifeNotice("“" + doc.Title + "” foi restaurada. A lixeira ainda a lista até a próxima gravação.", Ui.ToastKind.Warning);
        _contents[doc.Path] = doc.Content;
        NotesChanged();
        RefreshNotes();
        ShowTrashView();
    }

    /// <summary>
    /// Restaurar tudo: every note of the Lixeira goes back to where it was, its folder made again when it is gone. Each
    /// file is created first; the trash is rewritten once at the end without the ones restored. A note whose place is
    /// taken stays in the Lixeira, and the person is told how many.
    /// </summary>
    public async Task RestoreAllFromTrashAsync()
    {
        if (!TrashWritable(out var problem)) { await Dialogs.AlertAsync("Lixeira", problem!); return; }
        if (_library is not { } library || _store is null || _vault is null) return;
        var items = _trash.Items.ToList();
        if (items.Count == 0) return;
        ShowLifeNotice($"Restaurando {items.Count} notas…");
        var restored = new List<string>();
        int taken = 0, failed = 0;
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var id = (string?)item["document"]?["id"];
            var path = (string?)item["originalPath"] ?? (string?)item["document"]?["path"] ?? "";
            var content = (string?)item["document"]?["content"] ?? "";
            if (id is null || path.Length == 0) { failed++; continue; }
            if (_store.Get(path) is not null || _contents.ContainsKey(path) || !placed.Add(path)) { taken++; continue; }
            try
            {
                await EnsureFolderAsync(DirOf(path));
                await _vault.CreateTextFileAsync(path, content);
                restored.Add(id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
            {
                // the bytes may be there although the answer was lost (CST-004)
                if (await OnDiskAsync(path) == content) restored.Add(id); else failed++;
            }
        }
        if (restored.Count > 0)
        {
            bool trashWritten = await WriteOrAskAsync("As notas voltaram, mas a lixeira não foi atualizada",
                () => _vault.SaveTrashAsync(_trash.ExportAfter(t => { foreach (var id in restored) t.Purge(id); })),
                async () => { foreach (var id in restored) if (await TrashOnDiskHoldsAsync(id)) return false; return true; });
            foreach (var id in restored)
                if (_trash.Restore(_store, id) is { } back)
                {
                    var doc = library.Restore(back, Now);
                    _contents[doc.Path] = doc.Content;
                }
            if (!trashWritten) ShowLifeNotice("As notas foram restauradas. A lixeira ainda as lista até a próxima gravação.", Ui.ToastKind.Warning);
            NotesChanged();
            RefreshNotes();
        }
        ShowTrashView();
        var told = restored.Count == 1 ? "1 nota restaurada" : restored.Count + " notas restauradas";
        if (taken > 0) told += "; " + taken + (taken == 1 ? " ficou" : " ficaram") + " na Lixeira porque já existe uma nota no mesmo lugar";
        if (failed > 0) told += "; " + failed + (failed == 1 ? " não pôde" : " não puderam") + " ser restaurada" + (failed == 1 ? "" : "s");
        ShowLifeNotice(told + ".", taken + failed > 0 ? Ui.ToastKind.Warning : Ui.ToastKind.Success);
    }

    /// <summary>✕ Excluir de vez (trash.purge) after "Excluir de vez?".</summary>
    public async Task PurgeFromTrashAsync(string id, bool confirmed = false)
    {
        if (!TrashWritable(out var problem)) { await Dialogs.AlertAsync("Lixeira", problem!); return; }
        var item = _trash.Items.FirstOrDefault(i => (string?)i["document"]?["id"] == id);
        if (item is null) return;
        if (!confirmed && !await Dialogs.ConfirmAsync("Excluir de vez?",
                "“" + ((string?)item["document"]?["title"] ?? "") + "” será apagada para sempre. Não dá para desfazer.", "Excluir de vez", danger: true))
            return;
        if (!await WriteOrAskAsync("Não foi possível excluir de vez", () => _vault!.SaveTrashAsync(_trash.ExportAfter(t => t.Purge(id))),
                async () => !await TrashOnDiskHoldsAsync(id)))
            return;
        _trash.Purge(id);
        ShowTrashView();
    }

    /// <summary>Esvaziar (trash.clear) after "Esvaziar a lixeira?".</summary>
    public async Task EmptyTrashAsync(bool confirmed = false)
    {
        if (!TrashWritable(out var problem)) { await Dialogs.AlertAsync("Lixeira", problem!); return; }
        int n = _trash.Items.Count;
        if (n == 0) return;
        if (!confirmed && !await Dialogs.ConfirmAsync("Esvaziar a lixeira?",
                "Todos os " + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + " itens serão apagados para sempre. Não dá para desfazer.", "Esvaziar", danger: true))
            return;
        var ids = _trash.Items.Select(i => (string?)i["document"]?["id"]).OfType<string>().ToList();
        if (!await WriteOrAskAsync("Não foi possível esvaziar a lixeira", () => _vault!.SaveTrashAsync(_trash.ExportAfter(t => t.Clear())),
                async () => ids.Count > 0 && (await Task.WhenAll(ids.Select(TrashOnDiskHoldsAsync))).All(held => !held)))
            return;
        _trash.Clear();
        ShowTrashView();
    }

    private void SaveEditorToMemory()
    {
        if (Editor.Current is { } edited) _contents[edited.Path] = edited.Content;
    }

    private Avalonia.Controls.Platform.IInputPane? _inputPane;
    private Avalonia.Controls.Platform.IInsetsManager? _insets;
    private TopLevel? _keyboardTop;
    // the keyboard counts as open (a short close while moving from one block to the next does not give the space back)
    private bool _keyboardOpen;
    private readonly DispatcherTimer _keyboardClosed = new() { Interval = TimeSpan.FromMilliseconds(220) };

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // the phone's keyboard: the app ends where the keyboard starts, so the editor's formatting bar (bottom row on
        // a phone) and the text being typed stay above the keys (UC-48/UC-55)
        _keyboardTop = TopLevel.GetTopLevel(this);
        _inputPane = _keyboardTop?.InputPane;
        _insets = _keyboardTop?.InsetsManager;
        if (_inputPane is not null) _inputPane.StateChanged += OnInputPane;
        if (_insets is not null) _insets.SafeAreaChanged += OnSafeArea;
        if (_keyboardTop is not null) _keyboardTop.PropertyChanged += OnTopLevelResized;
        _keyboardClosed.Tick += OnKeyboardClosed;
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (_inputPane is not null) _inputPane.StateChanged -= OnInputPane;
        if (_insets is not null) _insets.SafeAreaChanged -= OnSafeArea;
        if (_keyboardTop is not null) _keyboardTop.PropertyChanged -= OnTopLevelResized;
        _keyboardClosed.Tick -= OnKeyboardClosed;
        _keyboardClosed.Stop();
        _inputPane = null;
        _insets = null;
        _keyboardTop = null;
        _ = CloseAccountTablesAsync();
        _typedVaultKey = null;
        ReleaseTypedData();   // the store's lock goes with the screen; the data stays in its files
        base.OnDetachedFromVisualTree(e);
    }

    private void OnInputPane(object? sender, Avalonia.Controls.Platform.InputPaneStateEventArgs e)
    {
        if (_touchDebug?.IsVisible == true)
        {
            var rect = _inputPane?.OccludedRect;
            _touchDebug.RecordExternal("IME " + e.NewState + " · janela=" + Math.Round(_keyboardTop?.ClientSize.Height ?? 0) +
                " · topo=" + Math.Round(rect?.Top ?? 0) + " · coberto=" + Math.Round(rect?.Height ?? 0));
        }
        if (e.NewState == Avalonia.Controls.Platform.InputPaneState.Open)
        {
            _keyboardClosed.Stop();
            _keyboardOpen = true;
            FitKeyboard();
        }
        // moving from one block to the next closes and reopens the keyboard: wait a moment before giving the
        // space back, so the screen does not jump down and up again (16/10/2026)
        else if (!_keyboardClosed.IsEnabled) _keyboardClosed.Start();
    }

    private void OnKeyboardClosed(object? sender, EventArgs e)
    {
        _keyboardClosed.Stop();
        _keyboardOpen = false;
        FitKeyboard();
    }

    // the keyboard grew or shrank (suggestions, emoji), or the system bars changed
    private void OnSafeArea(object? sender, Avalonia.Controls.Platform.SafeAreaChangedArgs e) => FitKeyboard();

    private void OnTopLevelResized(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TopLevel.ClientSizeProperty) FitKeyboard();
    }

    /// <summary>
    /// The space the keyboard covers at the bottom of the window, from the window's height and the keyboard's top taken
    /// at the same moment. A window the system shrinks for the keyboard (Android up to 14: adjustResize, the app not
    /// edge-to-edge) is never covered: adding the keyboard's height there pushed the app up and left the window's black
    /// background between it and the keys (16/10 and 22/10/2026). An edge-to-edge host can already reserve part of
    /// the cover for the system navigation bar; subtract only that overlap, not the whole keyboard a second time.
    /// </summary>
    public static double KeyboardCover(double windowHeight, double keyboardTop, bool windowShrinks = false, double reservedBottom = 0) =>
        windowShrinks || double.IsNaN(keyboardTop) ? 0 : Math.Max(0, windowHeight - keyboardTop - Math.Max(0, reservedBottom));

    private void FitKeyboard()
    {
        var height = _keyboardTop?.ClientSize.Height ?? 0;
        // the keyboard's place now, not the one announced when it started to open (the window may have changed since)
        var top = _keyboardOpen && _inputPane is { } pane && pane.OccludedRect.Height > 0 ? pane.OccludedRect.Top : double.NaN;
        // Android's OccludedRect.Top already subtracts SafeAreaPadding.Bottom. When the Android activity root
        // consumes that padding, only the remaining cover belongs in MainView's margin. Read the live insets so
        // notification order between TopLevel and this child cannot leave us using the previous root padding.
        var reservedBottom = OperatingSystem.IsAndroid() && _keyboardTop?.Content is Decorator { Child: var child } root
            && ReferenceEquals(child, this) && TopLevel.GetAutoSafeAreaPadding(root)
            ? _insets?.SafeAreaPadding.Bottom ?? 0 : 0;
        var covered = height <= 0 ? 0 : KeyboardCover(height, top,
            windowShrinks: _insets is { DisplaysEdgeToEdge: false }, reservedBottom: reservedBottom);
        if (Math.Abs(Margin.Bottom - covered) > .5)
        {
            if (_touchDebug?.IsVisible == true) _touchDebug.RecordExternal("viewport: janela=" + Math.Round(height) +
                " · topoTeclado=" + (double.IsNaN(top) ? "—" : Math.Round(top).ToString()) + " · margemInferior=" + Math.Round(covered));
            Margin = new Thickness(0, 0, 0, covered);
        }
    }

    // ---------------- navigation (rail / radial menu) ----------------

    // A wide window: the rail, with the Assistente in its floating launcher. A phone: the radial menu (CST-043).
    private static readonly (string Icon, string Label)[] Destinations =
        [(UrbeTheme.Icons.Notes, "Notas"), (UrbeTheme.Icons.Book, "Estudo"), (UrbeTheme.Icons.Layers, "Grafos")];

    private void BuildRail()
    {
        _rail.Width = 72;
        _rail.Background = UrbeTheme.Brush(UrbeTheme.Bg);
        _rail.Spacing = 10;
        _rail.Margin = new Thickness(0, 12, 0, 0);
        for (int i = 0; i < Destinations.Length; i++)
            _rail.Children.Add(NavItem(Destinations[i].Icon, Destinations[i].Label, i == 0));
    }

    private readonly List<(string Label, string Icon, Border Ico, TextBlock Text)> _nav = [];

    /// <summary>The destination shown as active (.ativo) in the rail and the radial menu: Assistente while it is open, else Notas.</summary>
    public string ActiveDestination => GraphOpen ? "Grafos" : AssistantOpen ? "Assistente" : StudyOpen ? "Estudo" : "Notas";

    private void UpdateNav()
    {
        foreach (var (label, icon, ico, text) in _nav)
        {
            bool active = label == ActiveDestination;
            ico.Background = active ? UrbeTheme.Brush(UrbeTheme.Accent, .14) : Brushes.Transparent;
            ico.Child = UrbeTheme.Icon(icon, 22, active ? UrbeTheme.Accent : UrbeTheme.Text3, 1.8);
            text.Foreground = UrbeTheme.Brush(active ? UrbeTheme.Text : UrbeTheme.Text3);
        }
        _radial?.SetActive(ActiveDestination);
    }

    private async Task GoToNotesAsync()
    {
        if (GraphOpen && !await CloseGraphAsync()) return;
        if (AssistantOpen) ToggleAssistant();
        ShowWorkspace();
    }

    private Control NavItem(string icon, string label, bool active)
    {
        var ico = new Border
        {
            Width = 56,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Background = active ? UrbeTheme.Brush(UrbeTheme.Accent, .14) : Brushes.Transparent,
            Child = UrbeTheme.Icon(icon, 22, active ? UrbeTheme.Accent : UrbeTheme.Text3, 1.8), // #v23Dock .ui-icon: 22px, stroke 1.8
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var text = new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = UrbeTheme.Brush(active ? UrbeTheme.Text : UrbeTheme.Text3),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var item = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { ico, text } };
        _nav.Add((label, icon, ico, text));
        var button = new Button
        {
            Content = item,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            // the whole part of the dock (or the rail's width) is the button: centred, and the touch area is all of it
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0)
        };
        if (label == "Notas")
        {
            ToolTip.SetTip(button, "Notas e pastas do vault");
            button.Click += (_, _) => _ = GoToNotesAsync();
        }
        else if (label == "Estudo")
        {
            ToolTip.SetTip(button, "Estudo: site, vídeo ou livro ao lado da nota");
            button.Click += (_, _) => _ = StartStudyAsync();
        }
        else if (label == "Grafos")
        {
            ToolTip.SetTip(button, "Grafos: criar, conectar e navegar no vault");
            button.Click += (_, _) => _ = ShowGraphsHomeAsync();
        }
        if (Avalonia.Automation.AutomationProperties.GetName(button) is not { Length: > 0 }) Avalonia.Automation.AutomationProperties.SetName(button, label);
        return Ui.UrbeMotion.Pressable(button);
    }
}
