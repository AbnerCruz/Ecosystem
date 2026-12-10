using Urbe.Core;
using Urbe.Core.Mutation;

namespace Urbe.Client;

/// <summary>
/// NUM-R16: the vault session as the host of the <see cref="NoteMutationService"/> — the one path plugins and the
/// Assistente write notes through (history entry under the caller's name, protected authorship, expected revision,
/// event, trash). The editor keeps its own save (docs/csharp/MUTATION.md).
/// </summary>
public sealed partial class MainView
{
    private NoteMutationService? _mutations;

    /// <summary>The mutation service of this vault session.</summary>
    public NoteMutationService Mutations
    {
        get
        {
            if (_mutations is not null) return _mutations;
            _mutations = new NoteMutationService(new MutationHost(this));
            _mutations.Mutated += OnMutated;
            return _mutations;
        }
    }

    private void OnMutated(MutationRecord record)
    {
        if (record.Kind == MutationKind.Trashed) return;
        // a plugin's own write is not fed back to the plugins' "nota:salva": a handler that writes would loop
        if (record.Actor.Kind != MutationActorKind.Plugin) NoteSaved?.Invoke(record.Path);
        if (record.Path == EditorLayout.Path) ApplyEditorLayout();
    }

    private sealed class MutationHost(MainView v) : INoteMutationHost
    {
        public bool Writable => v.VaultWritable && v._library is not null && v._vault is not null;
        public long NowMs => Now;
        public string? PersistedContent(string path) => v._contents.GetValueOrDefault(path);
        public string? DocumentId(string path) => v._store?.Get(path)?.Id;
        public LegacyHistory? History => v._historyReadOnly ? null : v._history;
        public void MarkHistoryDirty() => v._historyDirty = true;
        public Task PersistHistoryAsync() => v.SaveHistoryAsync();

        public async Task WriteExistingAsync(string path, string content)
        {
            try { await v._vault!.SaveExistingTextFileAsync(path, content); }
            catch (Exception error) when (error is not VaultChangedOutsideException)
            {
                // CST-004: the bytes may be there although the answer was lost; only a text that is not there failed
                if (await v.OnDiskAsync(path) != content) throw new IOException(StorageProblems.Explain(error), error);
            }
        }

        public async Task CreateAsync(string path, string content)
        {
            await v.EnsureFolderAsync(DirOf(path));
            await v._vault!.CreateTextFileAsync(path, content);
        }

        // the one trash route (confirmation already given by the caller): the trash first, then the file, and the note's last text in the history
        public async Task TrashAsync(string path)
        {
            if (!await v.DeleteNoteAsync(path, confirmed: true))
                throw new InvalidOperationException("Não foi possível mover " + path + " para a lixeira.");
        }

        public void Applied(MutationRecord record, string content)
        {
            v._contents[record.Path] = content;
            if (record.Kind == MutationKind.Created)
            {
                v._library!.AddNote(record.Path, content, Now, record.Actor.Kind == MutationActorKind.Assistant ? "ai.agent" : record.Actor.Kind == MutationActorKind.Plugin ? "plugin" : "explorer.create");
                v.NotesChanged();
                return;
            }
            v.RecordSaved(record.Path, content);
            if (v._historyNote == record.Path) v._historyText = content;   // the editor's next change starts from this text
        }
    }
}
