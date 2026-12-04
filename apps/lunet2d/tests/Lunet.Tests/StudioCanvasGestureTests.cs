using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Lunet.Client.Views;

namespace Lunet.Tests;

public sealed class StudioCanvasGestureTests
{
    private static readonly PointerPointProperties Pressed =
        new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
    private static readonly PointerPointProperties Released =
        new(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased);

    [Fact]
    public void PinchBeforeTouchSlopDoesNotEditAndRemainingFingerKeepsPanning()
        => InCanvas((window, canvas, edits) =>
        {
            using var first = Touch();
            using var second = Touch();
            Press(window, canvas, first, new(90, 90));
            Move(window, canvas, first, new(93, 90));
            Press(window, canvas, second, new(140, 90));
            Move(window, canvas, second, new(180, 90));
            Assert.True(canvas.Zoom > 1);
            Release(window, canvas, second, new(180, 90));
            var pan = canvas.Pan;
            Move(window, canvas, first, new(125, 110));
            Assert.Equal(pan + new Vector(32, 20), canvas.Pan);
            Release(window, canvas, first, new(125, 110));
            Assert.Empty(edits);
        });

    [Fact]
    public void TapCommitsOneEditAndCaptureLossCancelsAnActiveStroke()
        => InCanvas((window, canvas, edits) =>
        {
            using var pointer = Touch();
            var start = new Point(90, 90);
            Press(window, canvas, pointer, start);
            Assert.Empty(edits);
            Release(window, canvas, pointer, start);
            Assert.Equal(["first", "commit"], edits);
            edits.Clear();

            Press(window, canvas, pointer, start);
            Move(window, canvas, pointer, new(115, 90));
            pointer.Capture(null);
            Assert.Equal(["first", "continue", "cancel"], edits);
        });

    private static Pointer Touch() => new(Pointer.GetNextFreeId(), PointerType.Touch, true);

    private static void Press(Window window, ZoomCanvas canvas, IPointer pointer, Point point) =>
        canvas.RaiseEvent(new PointerPressedEventArgs(canvas, pointer, window, point, 0, Pressed, KeyModifiers.None));

    private static void Move(Window window, ZoomCanvas canvas, IPointer pointer, Point point) =>
        canvas.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, canvas, pointer, window, point, 0, Pressed, KeyModifiers.None));

    private static void Release(Window window, ZoomCanvas canvas, IPointer pointer, Point point) =>
        canvas.RaiseEvent(new PointerReleasedEventArgs(canvas, pointer, window, point, 0, Released, KeyModifiers.None, MouseButton.Left));

    private static void InCanvas(Action<Window, ZoomCanvas, List<string>> test)
        => UiSession.Run(() =>
        {
            var canvas = new TestCanvas();
            var window = new Window { Width = 240, Height = 240, Content = canvas };
            var edits = new List<string>();
            canvas.Paint += (_, _, first) => edits.Add(first ? "first" : "continue");
            canvas.StrokeEnded += () => edits.Add("commit");
            canvas.StrokeCancelled += () => edits.Add("cancel");
            window.Show();
            try
            {
                window.UpdateLayout();
                test(window, canvas, edits);
            }
            finally { window.Close(); }
        });

    private sealed class TestCanvas : ZoomCanvas
    {
        protected override (double Width, double Height) ContentSize => (16, 16);
        protected override (int X, int Y) Cells => (16, 16);
        protected override void RenderContent(DrawingContext context, Rect area) { }
    }
}
