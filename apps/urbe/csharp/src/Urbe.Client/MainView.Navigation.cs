using Urbe.Core;

namespace Urbe.Client;

public sealed partial class MainView
{
    private Task ShowWorkspaceCreateAsync()
    {
        if (Dialogs.IsOpen || StillReading()) return Task.CompletedTask;
        var folder = Workspace.Folder;
        var documents = Documents;
        var items = new List<DialogItem>
        {
            new("Nota", UrbeTheme.Icons.File, Run: () => CreateNoteInNotesAsync(folder: folder)),
            new("Modelos", UrbeTheme.Icons.Page, Run: () => ShowWorkspaceTemplatesAsync(folder)),
            new("Projeto", UrbeTheme.Icons.Folder, Run: () => CreateProjectAsync()),
            new("Tabela", UrbeTheme.Icons.List, Run: () => { if (ReferenceEquals(documents, Documents) && !StillReading()) ShowTypedData(); return Task.CompletedTask; }),
            new("Grafo", UrbeTheme.Icons.Layers, Run: () => CreateGraphAsync(folder: folder))
        };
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

    private Task ShowWorkspaceAccountAsync()
    {
        if (Dialogs.IsOpen) return Task.CompletedTask;
        var items = new List<DialogItem>();
#if NUMA_IDENTITY_PILOT
        items.AddRange(IdentityActions());
#endif
        items.AddRange(AccountTableActions());
        items.Add(new("Dados do aplicativo", UrbeTheme.Icons.Storage, "O que o Numa guarda e onde", Run: ShowAppDataAsync));
        if (_vault is not null)
        {
            items.Add(new("Importar arquivos", UrbeTheme.Icons.Upload, Run: () => ImportAsync(Workspace.Folder)));
            items.Add(new("Exportar tudo (.zip)", UrbeTheme.Icons.Download, Run: ExportAsync));
            items.Add(new("Pasta do Numa no dispositivo", UrbeTheme.Icons.Storage, Run: OpenVaultAsync));
        }
        items.Add(new("Configurações", UrbeTheme.Icons.Settings, Run: ShowSettingsAsync));
#if NUMA_IDENTITY_PILOT
        return Dialogs.MenuAsync("Conta e arquivos", items, AccountStorageDescription());
#else
        return Dialogs.MenuAsync("Conta e arquivos", items);
#endif
    }
}
