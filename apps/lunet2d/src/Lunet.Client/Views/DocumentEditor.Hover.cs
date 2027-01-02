using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Editor;

namespace Lunet.Client.Views;

public sealed partial class DocumentEditor
{
    private readonly CodeHoverPopup _hoverPopup = new();
    private readonly DispatcherTimer _hoverDelay = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CancellationTokenSource? _hover;
    /// <summary>The word under the mouse (or of the open tip); −1 when none.</summary>
    private int _hoverStart = -1, _hoverEnd = -1;
    private int _hoverOffset = -1;
    private bool _hoverFromMouse;

    /// <summary>True when the symbol hover / «Info do símbolo» tooltip is on screen.</summary>
    public bool IsHoverOpen => _hoverPopup.IsOpen;

    /// <summary>Signature text shown in the hover tooltip (tests).</summary>
    public string? HoverSignature => _hoverPopup.SignatureText;

    /// <summary>XML-doc summary shown in the hover tooltip, or null (tests).</summary>
    public string? HoverDocumentation => _hoverPopup.DocumentationText;

    /// <summary>Closes the symbol tooltip and cancels a pending lookup. True when it was open.</summary>
    public bool CloseHover()
    {
        _hoverDelay.Stop();
        _hover?.Cancel();
        _hover = null;
        _hoverStart = _hoverEnd = _hoverOffset = -1;
        _hoverFromMouse = false;
        return _hoverPopup.Close();
    }

    /// <summary>Typing, scrolling and leaving the editor: cheap when nothing is pending.</summary>
    private void DismissHover()
    {
        if (_hoverStart >= 0 || _hover is not null || _hoverPopup.IsOpen) CloseHover();
    }

    /// <summary>Shows the symbol at the caret (palette / file menu «Info do símbolo», Ctrl+I).</summary>
    public Task ShowSymbolInfoAsync()
    {
        if (_surface is not CodeSurface code) return Task.CompletedTask;
        CloseHover();
        return ShowHoverAtAsync(code, code.Caret, atCaret: true);
    }

    private void HookHover(CodeSurface code)
    {
        var area = code.Editor.TextArea;
        var view = area.TextView;
        _hoverDelay.Tick += (_, _) =>
        {
            _hoverDelay.Stop();
            if (_hoverFromMouse && _hoverOffset >= 0 && !IsCompletionOpen) _ = ShowHoverAtAsync(code, _hoverOffset, atCaret: false);
        };
        view.AddHandler(PointerMovedEvent, (_, e) => OnHoverMoved(code, e), RoutingStrategies.Bubble, handledEventsToo: true);
        view.PointerExited += (_, e) => { if (e.Pointer.Type == PointerType.Mouse && _hoverFromMouse) CloseHover(); };
        area.AddHandler(PointerPressedEvent, (_, _) => DismissHover(), RoutingStrategies.Tunnel, handledEventsToo: true);
        area.AddHandler(PointerWheelChangedEvent, (_, _) => DismissHover(), RoutingStrategies.Tunnel, handledEventsToo: true);
        area.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt) return;
            if (e.Key == Key.I && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; _ = ShowSymbolInfoAsync(); return; }
            if (e.Key == Key.Escape && IsHoverOpen) { CloseHover(); e.Handled = true; return; }
            DismissHover();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        view.ScrollOffsetChanged += (_, _) => DismissHover();
        DetachedFromVisualTree += (_, _) => DismissHover();
    }

    private void OnHoverMoved(CodeSurface code, PointerEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse) return;
        var view = code.Editor.TextArea.TextView;
        var point = e.GetCurrentPoint(view);
        if (point.Properties.IsLeftButtonPressed || point.Properties.IsRightButtonPressed) return;
        var offset = CharacterAt(code, point.Position);
        if (_hoverFromMouse && offset >= _hoverStart && offset < _hoverEnd) return;
        if (_hoverFromMouse) CloseHover();
        if (offset < 0 || IsCompletionOpen || OpenPath?.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) != true) return;
        var doc = code.Editor.Document;
        if (!IsWordChar(doc.GetCharAt(offset))) return;
        var (start, end) = (offset, offset + 1);
        while (start > 0 && IsWordChar(doc.GetCharAt(start - 1))) start--;
        while (end < doc.TextLength && IsWordChar(doc.GetCharAt(end))) end++;
        CloseHover();
        (_hoverStart, _hoverEnd, _hoverOffset, _hoverFromMouse) = (start, end, offset, true);
        _hoverDelay.Start();
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>The document offset of the character drawn under <paramref name="position"/> (TextView coordinates), or −1.</summary>
    private static int CharacterAt(CodeSurface code, Point position)
    {
        var view = code.Editor.TextArea.TextView;
        if (!view.VisualLinesValid || position.X < 0 || position.Y < 0) return -1;
        var at = position + view.ScrollOffset;
        if (view.GetVisualLineFromVisualTop(at.Y) is not { } line) return -1;
        var column = line.GetVisualColumnFloor(at, false);
        if (column >= line.VisualLength) return -1;
        var offset = line.StartOffset + line.GetRelativeOffset(column);
        return offset < code.Editor.Document.TextLength ? offset : -1;
    }

    private async Task ShowHoverAtAsync(CodeSurface code, int offset, bool atCaret)
    {
        if (_tab != WorkspaceTab.Code || OpenPath is not { } path || !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) return;
        if (_shell.Assistant is not { } assistant) return;
        var cts = _hover = new CancellationTokenSource();
        HoverInfo? info;
        try
        {
            info = await assistant.HoverAtAsync(path, code.Text, offset, ++_analysisRevision, cts.Token, atCaret);
            if (info is { Documentation: null, DocumentationId: { } id })
            {
                var summary = await Task.Run(() => DocsLibrary.SummaryOf(id), cts.Token);
                if (summary is not null) info = info with { Documentation = summary };
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (ReferenceEquals(_hover, cts)) { CloseHover(); _shell.Report("Não foi possível obter o símbolo: " + ex.Message); }
            return;
        }
        finally
        {
            cts.Dispose();
        }

        if (!ReferenceEquals(_hover, cts)) return;
        _hover = null;
        if (cts.IsCancellationRequested) return;
        if (OpenPath != path || !ReferenceEquals(assistant, _shell.Assistant)) { CloseHover(); return; }
        if (info is null)
        {
            if (atCaret) { CloseHover(); _shell.Report("Coloque o cursor sobre um nome no código."); }
            return;
        }
        EnsureFrame();
        _hoverStart = info.Start;
        _hoverEnd = info.Start + info.Length;
        _hoverPopup.Show(info);
        PlaceHover(code, info.Start);
    }

    /// <summary>Puts the tip under the symbol (above it when there is no room), inside the editor.</summary>
    private void PlaceHover(CodeSurface code, int offset)
    {
        if (_documentHost is not { } host) return;
        var view = code.Editor.TextArea.TextView;
        view.EnsureVisualLines();
        var position = new TextViewPosition(code.Editor.Document.GetLocation(offset));
        var top = view.TranslatePoint(view.GetVisualPosition(position, VisualYPosition.LineTop) - view.ScrollOffset, host) ?? default;
        var bottom = view.TranslatePoint(view.GetVisualPosition(position, VisualYPosition.LineBottom) - view.ScrollOffset, host) ?? default;
        var size = host.Bounds.Size;
        const double gap = LunetTokens.Space.Xs;
        _hoverPopup.Margin = default;
        _hoverPopup.MaxWidth = Math.Max(120, Math.Min(420, size.Width - 2 * gap));
        _hoverPopup.MaxHeight = Math.Max(48, size.Height - 2 * gap);
        _hoverPopup.Measure(size);
        var tip = _hoverPopup.DesiredSize;
        var x = Math.Clamp(top.X, gap, Math.Max(gap, size.Width - tip.Width - gap));
        var y = bottom.Y + LunetTokens.Space.Xxs;
        if (y + tip.Height > size.Height - gap) y = top.Y - tip.Height - LunetTokens.Space.Xxs;
        y = Math.Clamp(y, gap, Math.Max(gap, size.Height - tip.Height - gap));
        _hoverPopup.Margin = new Thickness(x, y, 0, 0);
    }
}
