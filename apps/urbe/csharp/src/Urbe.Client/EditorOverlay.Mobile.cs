using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Urbe.Client;

public sealed partial class EditorOverlay
{
    internal bool MobileModes => ToolbarAtBottom && IsMarkdown && !ShowingEarly;
    internal bool WasTyping => Writing || _contextPlace?.Visual != null || Mode == EditorMode.Fonte;
    internal string? Statistics => _status.Text;
    private readonly Grid _modes = new() { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 4 };
    private DockPanel _desktopFooter = null!;
    private int _paintedMode = -1;
    private ContextPlace? _writingPlace, _sourcePlace, _modePress, _beforeSearch;
    private enum Choice { Read, Edit, Source }
    private Choice Selected => ReadOnly ? Choice.Read : Mode == EditorMode.Visual ? Choice.Edit : Choice.Source;

    private static readonly (string Name, string Icon)[] Choices =
    [
        ("Leitura", "M12 6Q7 3 2 5v14q5-2 10 1 5-3 10-1V5q-5-2-10 1v14"),
        ("Edição", UrbeTheme.Icons.Pencil),
        ("Fonte", "M7 7l-5 5 5 5 M17 7l5 5-5 5 M14 4l-4 16")
    ];

    private void BuildModes()
    {
        for (var i = 0; i < Choices.Length; i++)
        {
            var target = (Choice)i;
            var button = new Button
            {
                MinHeight = 48, CornerRadius = new CornerRadius(14), Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0)
            };
            AutomationProperties.SetName(button, Choices[i].Name);
            if (target == Choice.Source) AutomationProperties.SetHelpText(button, "Editar Markdown");
            button.AddHandler(PointerPressedEvent, (_, _) => _modePress = CurrentPlace(), RoutingStrategies.Tunnel, true);
            button.KeyDown += (_, _) => _modePress = null;
            button.Click += (_, _) =>
            {
                var at = _modePress;
                _modePress = null;
                if (MobileModes && !FindBar.IsVisible && target != Selected && IsVisible)
                    SwitchTo(target, SameNote(at) ? at : CurrentPlace());
            };
            SetColumn(button, i);
            _modes.Children.Add(button);
        }
    }

    private void PaintModes()
    {
        _desktopFooter.IsVisible = !MobileModes;
        _modes.IsVisible = MobileModes;
        if (!MobileModes || (int)Selected == _paintedMode) return;
        _paintedMode = (int)Selected;
        for (int i = 0; i < Choices.Length; i++)
        {
            var button = (Button)_modes.Children[i];
            bool active = i == _paintedMode;
            var color = active ? UrbeTheme.Accent : UrbeTheme.Text2;
            button.Background = active ? UrbeTheme.Brush(color, .14) : Brushes.Transparent;
            AutomationProperties.SetItemStatus(button, active ? "Selecionado" : "");
            button.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children =
            {
                UrbeTheme.Icon(Choices[i].Icon, 18, color, 1.9),
                new TextBlock { Text = Choices[i].Name, FontSize = 14, Foreground = UrbeTheme.Brush(color),
                    FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center }
            }};
        }
    }

    private ContextPlace? CurrentPlace() => _note is null ? null : new(_note.Path, Editor.Text ?? "", Mode, OnSurface,
        Editor.CaretIndex, Editor.SelectionStart, Editor.SelectionEnd,
        (OnSurface ? _visualScroll : _sourceScroll).Offset, OnSurface ? _visual.Snapshot() : null);

    private bool SameNote(ContextPlace? p) => p != null && p.Path == _note?.Path && p.Text == (Editor.Text ?? "");

    // The canonical buffer stays mounted. Keep a location per mode only for the same revision.
    private void SwitchTo(Choice target, ContextPlace? outgoing)
    {
        if (ShowingEarly || !SameNote(outgoing)) return;
        var original = outgoing!.Surface ? _visualScroll : _sourceScroll;
        var extent = original.Extent.Height - original.Viewport.Height;
        var fraction = extent > 0 ? outgoing.Offset.Y / extent : 0;
        if (!ReadOnly)
        {
            if (Mode == EditorMode.Fonte) _sourcePlace = outgoing;
            else { _writingPlace = outgoing; if (outgoing.Visual != null) _sourcePlace = null; }
        }
        ReadOnly = target == Choice.Read;
        if (ReadOnly != (target == Choice.Read)) return; // the host can enforce protected reading
        if (ReadOnly) FinishWriting();
        else SetSelectedEditing();
        var desired = target == Choice.Source ? EditorMode.Fonte : EditorMode.Visual;
        if (Mode != desired) SetMode(desired);
        UpdateChrome();
        var previous = target == Choice.Source ? _sourcePlace : _writingPlace;
        var saved = SameNote(previous) && previous!.Surface == OnSurface ? previous : null;
        if (!SameNote(outgoing)) return;
        if (OnSurface && !ReadOnly)
        {
            // Source can select across several blocks. In that case keep its exact
            // selection for a return to Source without starting an unrelated edit.
            if (SameNote(_sourcePlace) && _sourcePlace is { Surface: false } src)
            {
                int Lf(int i) => i - src.Text.AsSpan(0, Math.Clamp(i, 0, src.Text.Length)).Count("\r\n".AsSpan());
                var start = Lf(src.SelectionStart);
                var end = Lf(src.SelectionEnd);
                if (start != end || saved?.Visual != null || src.Caret > 0)
                    _visual.ResumeSource(start, end, Lf(src.Caret));
            }
            else if (saved?.Visual is { } block)
                _visual.Resume(block);
        }
        else if (!OnSurface)
        {
            // Headless/desktop focus can move the caret. Apply the selection after focus.
            if (!OperatingSystem.IsAndroid()) Editor.Focus();
            if (outgoing!.Visual is { Start: >= 0 } v && !v.Block.Contains("{ia:", StringComparison.Ordinal))
            {
                var pos = v.Start;
                if (outgoing.Text.Contains('\r')) pos = SourceIndex(outgoing.Text, pos);
                int Absolute(int at) => pos + SourceIndex(outgoing.Text.AsSpan(pos), at);
                Editor.CaretIndex = Absolute(v.Caret);
                Editor.SelectionStart = Absolute(v.Selection);
                Editor.SelectionEnd = Absolute(v.EndSelection);
            }
            else if (saved != null)
            {
                Editor.CaretIndex = saved.Caret;
                Editor.SelectionStart = saved.SelectionStart;
                Editor.SelectionEnd = saved.SelectionEnd;
            }
        }
        var dest = OnSurface ? _visualScroll : _sourceScroll;
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsVisible || !SameNote(outgoing) || Selected != target || FindBar.IsVisible) return;
            dest.Offset = saved?.Offset ?? (dest == original ? outgoing.Offset : new Vector(0, fraction * Math.Max(0, dest.Extent.Height - dest.Viewport.Height)));
        }, DispatcherPriority.Loaded);
    }

    private static int SourceIndex(ReadOnlySpan<char> text, int lfOffset)
    {
        if (!text.Contains('\r')) return Math.Clamp(lfOffset, 0, text.Length);
        var i = 0;
        while (i < text.Length && lfOffset-- > 0)
            if (text[i++] == '\r' && i < text.Length && text[i] == '\n') i++;
        return i;
    }
}
