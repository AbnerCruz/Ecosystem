using Urbe.Core;

namespace Urbe.Client;

public sealed partial class MainView
{
    internal Task ShowWorkspaceToolsAsync()
    {
        if (Dialogs.IsOpen || StillReading()) return Task.CompletedTask;
        var items = new List<DialogItem>();
        foreach (var message in MessageActions(availableOnly: true))
            items.Add(message with { Icon = "M4 4h16v13H9l-5 4z M8 9h8 M8 13h5" });
        items.Add(new("Assistente", UrbeTheme.Icons.Assistant, "Trabalhar com as suas notas", Run: () => { ToggleAssistant(); return Task.CompletedTask; }));
        if (Documents is { } documents)
            items.Add(new("Tabelas", "M3 4h18v16H3z M3 10h18 M10 10v10 M3 15h18", "Criar e consultar dados", Run: () =>
            {
                if (ReferenceEquals(documents, Documents) && !StillReading()) ShowTypedData();
                return Task.CompletedTask;
            }));
        items.Add(new("Mapas livres", UrbeTheme.Icons.MindMap, "Desenhar ou editar grafos", Run: ShowGraphsHomeAsync));
        items.Add(new("Conexões", UrbeTheme.Icons.Connections, "Explorar as notas na Constelação", Run: () => ShowConstellationAsync()));
        items.Add(StudyCardsItem() with { Icon = UrbeTheme.Icons.Flashcards });
        items.Add(PublicationsItem() with { Icon = UrbeTheme.Icons.Book });
        return Dialogs.ToolsAsync(items);
    }

    private Task ShowWorkspaceCreateAsync()
    {
        if (Dialogs.IsOpen || StillReading()) return Task.CompletedTask;
        var folder = Workspace.Folder;
        var items = new List<DialogItem>
        {
            new("Nota", UrbeTheme.Icons.File, folder.Length > 0 ? NotesWhere(folder) : null, Run: () => CreateNoteInNotesAsync(folder: folder)),
            new("Projeto", UrbeTheme.Icons.Folder, folder.Length > 0 ? "Na raiz" : null, Run: () => CreateProjectAsync()),
            new("Modelos", UrbeTheme.Icons.Page, folder.Length > 0 ? NotesWhere(folder) : null, Run: () => ShowWorkspaceTemplatesAsync(folder))
        };
        if (QuickVoiceItem() is { } voice) items.Add(voice);
        return Dialogs.MenuAsync("Criar", items);
    }

    // Original local templates use the same markdown renderer and verified note-creation entry
    // point as the existing repository's custom templates. No network or generated assets.
    private static readonly (string Name, string Content)[] WorkspaceTemplates =
    [
        ("Estudo", "# {{titulo}}\n\n## Objetivo\n\n## Anotações\n\n## Perguntas\n\n## Revisão\n- [ ] Revisar\n"),
        ("Projeto", "# {{titulo}}\n\n## Objetivo\n\n## Planejamento\n- [ ] Próximo passo\n\n## Referências\n"),
        ("Reunião", "# {{titulo}}\n\n{{data}}\n\n## Pauta\n\n## Decisões\n\n## Próximos passos\n- [ ] \n")
    ];

    private async Task ShowWorkspaceTemplatesAsync(string folder)
    {
        var vault = _vault;
        var key = vault?.AtlasVaultSessionKey;
        var store = _store;
        var handler = AccountNoteCreated;
        bool Same() => ReferenceEquals(vault, _vault) && key == _vault?.AtlasVaultSessionKey &&
            ReferenceEquals(store, _store) && ReferenceEquals(handler, AccountNoteCreated) && VaultWritable;
        if (!Same()) return;
        var existing = NoteTemplateEngine.Templates(_contents.Keys);
        var options = WorkspaceTemplates.Select(x => new DialogItem(x.Name, UrbeTheme.Icons.Page)).ToList();
        options.AddRange(existing.Select(path => new DialogItem(NoteTemplateEngine.NameOf(path), UrbeTheme.Icons.File, "Seu modelo")));
        if (await Dialogs.ChooseAsync("Modelos", options) is not { } selected || !Same()) return;
        if (selected >= WorkspaceTemplates.Length)
        {
            var path = existing[selected - WorkspaceTemplates.Length];
            if (!_contents.TryGetValue(path, out var markdown) ||
                !await Dialogs.TemplatePreviewAsync(NoteTemplateEngine.NameOf(path), markdown) || !Same()) return;
            await CreateNoteFromTemplateAsync(path, folder: folder);
            return;
        }
        var template = WorkspaceTemplates[selected];
        var preview = NoteTemplateEngine.Fill(template.Content, template.Name, DateTime.Now);
        if (!await Dialogs.TemplatePreviewAsync(template.Name, preview) || !Same()) return;
        await CreateNoteInNotesAsync(folder: folder, contentFor: name => Task.FromResult<string?>(
            NoteTemplateEngine.Fill(template.Content, name, DateTime.Now)), syncGeneratedNote: true);
    }

    private DialogItem PortableRecovery() => new("Restaurar tabelas (.numa)", UrbeTheme.Icons.Restore,
        "Pasta vazia, sem sincronização automática.", Run: RecoverPortableTablesAsync);

    internal Task ShowWorkspaceAccountAsync()
    {
        if (Dialogs.IsOpen) return Task.CompletedTask;
        var items = new List<DialogItem>();
#if NUMA_IDENTITY_PILOT
        items.AddRange(IdentityActions());
#endif
        // A managed workspace already opens its table catalogue from Ferramentas.
        var tables = AccountTableActions();
#if NUMA_IDENTITY_PILOT
        if (_workspace is not null) tables = [.. tables.Skip(1)];
#endif
        items.AddRange(tables);
        items.Add(new("Dados do aplicativo", UrbeTheme.Icons.Storage, Run: ShowAppDataAsync));
        if (_vault is not null)
        {
            items.Add(new("Importar arquivos", UrbeTheme.Icons.Upload, Workspace.Folder.Length > 0 ? NotesWhere(Workspace.Folder) : null, Run: () => ImportAsync(Workspace.Folder)));
            items.Add(new("Exportar tudo (.zip)", UrbeTheme.Icons.Download, Run: ExportAsync));
            items.Add(new("Trocar pasta", UrbeTheme.Icons.Folder, Run: OpenVaultAsync));
        }
        if (CanRecoverPortableTables) items.Add(PortableRecovery());
        if (BackupRestoreItem() is { } restore) items.Add(restore);
        items.Add(new("Configurações", UrbeTheme.Icons.Settings, Run: () => ShowSettingsAsync(fromAccount: true)));
#if NUMA_IDENTITY_PILOT
        return Dialogs.MenuAsync("Conta e arquivos", items, AccountStorageDescription(), searchable: false);
#else
        return Dialogs.MenuAsync("Conta e arquivos", items, "Somente local", searchable: false);
#endif
    }
}
