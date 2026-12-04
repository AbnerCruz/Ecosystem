namespace Lunet.Studio;

/// <summary>
/// Bounded undo/redo (LUNET-486). Pixel edits store only the touched frame as raw ARGB (4 bytes/pixel);
/// structural edits (frames, FPS) store the whole document. One checkpoint per gesture, not per pixel.
/// </summary>
public sealed class SpriteHistory
{
    public const long MaxBytes = 32L * 1024 * 1024;

    private sealed record Entry(Guid Layer, int Frame, uint[]? Pixels, SpriteDocument? Document, int Width, int Height)
    {
        public long Bytes => (Pixels?.LongLength ?? 0) * 4 + (Document?.RawBytes ?? 0) + 64;
    }

    private readonly List<Entry> _undo = [];
    private readonly List<Entry> _redo = [];
    private Entry? _pendingFrame;

    public int UndoCount => _undo.Count;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public long Bytes => _undo.Sum(e => e.Bytes) + _redo.Sum(e => e.Bytes);

    /// <summary>Snapshot of the whole document, for frame add/remove/reorder, FPS or resize.</summary>
    public void Checkpoint(SpriteDocument document) { Push(Full(document)); _redo.Clear(); }

    public void ChangeDocument(SpriteDocument document, Action edit)
    {
        var before = Full(document);
        try
        {
            edit();
            document.Validate();
        }
        catch
        {
            Apply(document, before);
            throw;
        }
        _redo.Clear();
        Push(before);
    }

    /// <summary>Snapshot of one frame, for drawing tools.</summary>
    public void CheckpointFrame(SpriteDocument document, int frame)
    {
        _redo.Clear();
        Push(CaptureFrame(document, frame));
    }

    /// <summary>Starts a tentative frame edit without discarding the redo history.</summary>
    public void BeginFrameStroke(SpriteDocument document, int frame)
        => _pendingFrame = CaptureFrame(document, frame);

    public void FinishFrameStroke(SpriteDocument document, bool cancelled)
    {
        if (_pendingFrame is not { } entry) return;
        _pendingFrame = null;
        if (cancelled)
        {
            Apply(document, entry);
            return;
        }
        if (document.FrameLayer(entry.Layer) is { } layer && layer[entry.Frame].AsSpan().SequenceEqual(entry.Pixels)) return;
        _redo.Clear();
        Push(entry);
    }

    private static Entry CaptureFrame(SpriteDocument document, int frame) =>
        new(document.ActiveLayerId, frame, (uint[])document.Frames[frame].Clone(), null, document.Width, document.Height);

    public SpriteDocument Undo(SpriteDocument current) => Move(current, _undo, _redo);
    public SpriteDocument Redo(SpriteDocument current) => Move(current, _redo, _undo);

    /// <summary>Restores the last checkpoint without creating a redo step (a cancelled gesture).</summary>
    public SpriteDocument Rollback(SpriteDocument current)
    {
        if (_undo.Count == 0) return current;
        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Apply(current, entry);
        return current;
    }

    private static Entry Full(SpriteDocument d) =>
        new(Guid.Empty, -1, null, d.Duplicate(), d.Width, d.Height);

    private void Push(Entry entry)
    {
        _undo.Add(entry);
        long total = Bytes;
        while (_undo.Count > 1 && total > MaxBytes) { total -= _undo[0].Bytes; _undo.RemoveAt(0); }
    }

    private static SpriteDocument Move(SpriteDocument current, List<Entry> from, List<Entry> to)
    {
        if (from.Count == 0) return current;
        var entry = from[^1];
        from.RemoveAt(from.Count - 1);
        var layer = current.FrameLayer(entry.Layer);
        to.Add(entry.Frame >= 0 && layer is not null && entry.Frame < layer.Count && entry.Width == current.Width && entry.Height == current.Height
            ? new Entry(entry.Layer, entry.Frame, (uint[])layer[entry.Frame].Clone(), null, current.Width, current.Height)
            : Full(current));
        Apply(current, entry);
        return current;
    }

    private static void Apply(SpriteDocument document, Entry entry)
    {
        if (entry.Document is { } full) document.Restore(full);
        else if (entry.Pixels is not null && document.FrameLayer(entry.Layer) is { } cels && entry.Frame < cels.Count)
            cels[entry.Frame] = (uint[])entry.Pixels.Clone();
    }
}
