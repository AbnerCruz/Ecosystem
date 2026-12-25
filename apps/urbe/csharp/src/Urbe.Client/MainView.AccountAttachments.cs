using Avalonia.Threading;
using Urbe.Client.Ui;
using Urbe.Core.Sync;

namespace Urbe.Client;

public sealed partial class MainView
{
    private void BindAccountAttachments(TypedSyncAccountSession session)
    {
        if (session.Attachments == null || _vault is not IAccountFileStorage storage || !Current(session)) return;
        // Only this native account vault may receive a remote file. Neither callback can
        // follow a later selection, including another folder opened by the same person.
        session.ReadAttachment = (path, ct) => Dispatcher.UIThread.InvokeAsync<byte[]?>(async () =>
        {
            ct.ThrowIfCancellationRequested();
            if (!Current(session) || _vault != storage) throw new OperationCanceledException();
            var read = await storage.ReadFileAsync(path, AccountAttachmentJournal.MaxBytes, ct);
            if (!Current(session) || _vault != storage) throw new OperationCanceledException();
            return read?.Bytes;
        }).GetAwaiter().GetResult();
        session.ApplyAttachment = (path, bytes, ct) => Dispatcher.UIThread.InvokeAsync<bool>(() =>
            ReceiveAccountAttachmentAsync(session, storage, path, bytes, ct)).GetAwaiter().GetResult();
    }

    private async Task<bool> ReceiveAccountAttachmentAsync(TypedSyncAccountSession session,
        IAccountFileStorage storage, string path, byte[] bytes, CancellationToken ct)
    {
        bool Active() => Current(session) && !ct.IsCancellationRequested && _vault == storage &&
            !_refreshingFromDisk && _batch == 0 && _library != null;
        if (!Active()) return false;
        try { IUrbeVaultStorage.EnsureWritableBinaryPath(path); }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException)
        { throw new InvalidDataException("O destino do anexo recebido não é válido."); }

        // Never replace a local file. Retrying after a crash uses the same visible
        // conflict copy, and a hand-edited conflict copy cannot be overwritten either.
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        var existing = await storage.ReaderRevisionAsync(path, ct);
        if (!Active()) return false;
        bool conflict = existing != null && existing != hash;
        if (conflict)
        {
            path = "Conflitos/Anexo " + SyncRevision.OfHash(path, hash) + Path.GetExtension(path);
            existing = await storage.ReaderRevisionAsync(path, ct);
            if (!Active() || (existing != null && existing != hash)) return false;
        }
        if (existing == null) await storage.CreateBinaryFileAsync(path, bytes, ct);
        if (!Active() || await storage.ReaderRevisionAsync(path, ct) != hash || !Active()) return false;
        if (_attachments.Add(path))
        {
            _library!.AddFolderOf(path);
            NotesChanged();
            RefreshNotes();
        }
        if (conflict)
            ShowLifeNotice("O anexo local foi preservado. A outra versão está em Conflitos.", ToastKind.Warning);
        return true;
    }

    private async Task CreateAccountAttachmentAsync(string path, byte[] bytes, bool imported = false,
        CancellationToken token = default)
    {
        var storage = _vault!;
        token.ThrowIfCancellationRequested();
        Task Write() => imported ? storage.CreateImportedFileAsync(path, bytes, token) :
            storage.CreateBinaryFileAsync(path, bytes, token);
        if (storage is not IAccountFileStorage || _accountTables is not { Attachments: { } journal } session ||
            !Current(session) || session.ApplyAttachment == null)
        {
            await Write();
            return;
        }
        IUrbeVaultStorage.EnsureWritableBinaryPath(path);
        if (await storage.ReadFileAsync(path, 0, token) != null) throw new IOException("Já existe um arquivo neste caminho: " + path);

        // Reserve only an explicit native creation. A local write is still useful when
        // the private queue is unavailable; it must not be reported as synchronized.
        NoteSaveAttempt? intent = null;
        try { intent = await Task.Run(() => journal.Begin(path, bytes), token); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or SyncProtocolException)
        { ShowLifeNotice("Não foi possível incluir o anexo na sincronização. O arquivo ficará neste aparelho.", ToastKind.Warning); }
        try
        {
            token.ThrowIfCancellationRequested();
            if (_vault != storage || !Current(session)) throw new IOException("O cofre foi trocado. Abra o destino de novo.");
            await Write();
        }
        catch
        {
            if (intent != null) journal.Cancel(intent);
            throw;
        }
        if (intent == null || !Current(session) || _vault != storage) return;
        try { await session.SaveAttachmentAsync(intent, bytes); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            SyncProtocolException or ObjectDisposedException)
        {
            if (Current(session))
                ShowLifeNotice("Anexo salvo neste aparelho. A gravação na fila não pôde ser confirmada.", ToastKind.Warning);
        }
    }
}
