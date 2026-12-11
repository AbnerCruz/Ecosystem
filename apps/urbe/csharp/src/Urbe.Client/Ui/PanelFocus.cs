using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Urbe.Client.Ui;

/// <summary>
/// Keyboard focus for panels that open over a screen (Inspetor semântico, Tabela de dados): remember who had the focus when the
/// panel opened, give it back when the panel closes, and never leave the focus on nothing (a focused control that was rebuilt or
/// hidden). Headless-tested (<c>InspectorTableKeyboardFocusUiTests</c>); not a screen-reader or device check.
/// </summary>
internal static class PanelFocus
{
    /// <summary>The element that has the keyboard focus now, or null.</summary>
    public static IInputElement? Current(Visual from) => TopLevel.GetTopLevel(from)?.FocusManager?.GetFocusedElement();

    /// <summary>True when <paramref name="element"/> is the panel or lives inside it.</summary>
    public static bool Inside(Visual panel, IInputElement? element) => element is Visual v && (ReferenceEquals(v, panel) || panel.IsVisualAncestorOf(v));

    private static bool Usable(IInputElement? e) =>
        e is Visual { IsEffectivelyVisible: true } v && TopLevel.GetTopLevel(v) is not null && e.Focusable && e is InputElement { IsEffectivelyEnabled: true };

    /// <summary>
    /// After <paramref name="panel"/> closed: the invoker if it can still take the focus; else the first focusable control of the
    /// screen under the panel (its siblings, topmost first). Skipped when the person (or another panel) already moved the focus.
    /// </summary>
    public static void Return(Visual panel, IInputElement? invoker)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (panel.IsEffectivelyVisible) return;
            var now = Current(panel);
            if (now is not null && !Inside(panel, now) && Usable(now)) return;   // already somewhere real
            if (Usable(invoker) && !Inside(panel, invoker) && invoker!.Focus()) return;
            if (panel.GetVisualParent() is Visual parent)
                foreach (var sibling in parent.GetVisualChildren().Reverse())
                {
                    if (ReferenceEquals(sibling, panel) || !sibling.IsEffectivelyVisible) continue;
                    var target = sibling is InputElement { Focusable: true } self ? self
                        : sibling.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(x => Usable(x));
                    if (target is not null && target.Focus()) return;
                }
        }, DispatcherPriority.Input);
    }
}
