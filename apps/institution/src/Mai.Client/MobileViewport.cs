using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;

namespace Mai.Client;

public sealed partial class MainView
{
    private TopLevel? _window;
    private IInputPane? _keys;
    private IInsetsManager? _bars;

    // AdjustResize may already have shrunk the client area. Subtract only
    // actual overlap with a docked IME, never its height a second time.
    internal static Thickness ContentInsets(Size client,Thickness safe,Rect keyboard)
    {
        if (keyboard.Width<=0 || keyboard.Height<=0 || keyboard.Top<=0 ||
            keyboard.Top>=client.Height || keyboard.Bottom<client.Height-1 ||
            keyboard.Left>client.Width/2 || keyboard.Right<client.Width/2) return safe;
        return new Thickness(safe.Left,safe.Top,safe.Right,Math.Max(safe.Bottom,client.Height-keyboard.Top));
    }

    private void ViewportChanged(object? sender,EventArgs e)
    {
        if (_window==null) return;
        Padding=ContentInsets(_window.ClientSize,_bars?.SafeAreaPadding ?? default,
            _keys?.State==InputPaneState.Open ? _keys.OccludedRect : default);
    }

    private void StopViewport()
    {
        if (_window!=null) _window.SizeChanged-=ViewportChanged;
        if (_bars!=null) _bars.SafeAreaChanged-=ViewportChanged;
        if (_keys!=null) _keys.StateChanged-=ViewportChanged;
        _window=null;
        _keys=null;
        _bars=null;
    }

    private void StartViewport()
    {
        if (_disposed || !OperatingSystem.IsAndroid()) return;
        StopViewport();
        _window=TopLevel.GetTopLevel(this);
        if (_window==null) return;
        _keys=_window.InputPane;
        _bars=_window.InsetsManager;
        _window.SizeChanged+=ViewportChanged;
        if (_bars!=null) _bars.SafeAreaChanged+=ViewportChanged;
        if (_keys!=null) _keys.StateChanged+=ViewportChanged;
        ViewportChanged(null,EventArgs.Empty);
    }
}
