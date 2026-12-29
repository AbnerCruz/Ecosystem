using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    private readonly Button _newer=ActionButton("Newer","Mensagens seguintes");
    private long _boundary;
    private bool _placing;
    private int _placement;
    private string? _highlight;

    // This is a local bookmark, never a read receipt. Do not acknowledge a
    // search result, a hidden chat or an intermediate page as the newest item.
    private void ReachedEnd()
    {
        if (_pendingRead || _placing || _find.IsVisible || !_chat.IsVisible ||
            !_host.InForeground || _lines.Count==0) return;
        _state.Seen=Math.Max(_state.Seen,_lines[^1].Sequence);
        _follow=true;
        _jump.IsVisible=false;
    }

    internal bool Checkpoint()
    {
        if (!_ready || _disposed || _placing || !_chat.IsVisible || _find.IsVisible ||
            _lines.Count==0 || _history.Viewport.Height<=0) return Flush();
        var tail=AtBottom() && !_pendingRead;
        if (tail) ReachedEnd();
        var line=tail ? _lines[^1] : _lines.FirstOrDefault(l=>
            _byMessage.TryGetValue(l.Id,out var bubble) && bubble.TranslatePoint(default,_history) is {} p &&
            p.Y+bubble.Bounds.Height>2 && p.Y<_history.Viewport.Height);
        if (line==null) return Flush();
        if (!tail)
        {
            var last=_lines.LastOrDefault(l=>_byMessage.TryGetValue(l.Id,out var visible) &&
                visible.TranslatePoint(default,_history) is {} xy && xy.Y>=0 &&
                xy.Y+visible.Bounds.Height<=_history.Viewport.Height);
            if (last!=null) _state.Seen=Math.Max(_state.Seen,last.Sequence);
        }
        var top=tail ? 0 : _byMessage[line.Id].TranslatePoint(default,_history)?.Y ?? 0;
        return Flush(new Reading(line.Id,line.Sequence,_state.Seen,tail,top));
    }

    private void Place(string message,bool highlight,double top=10)
    {
        var ticket=++_placement;
        _placing=true;
        _follow=false;
        Dispatcher.UIThread.Post(()=>{
            if (ticket!=_placement) return;
            _placing=false;
            if (_disposed || !_byMessage.TryGetValue(message,out var bubble)) return;
            if (highlight)
            {
                _highlight=message;
                bubble.BorderBrush=Accent;
                bubble.BorderThickness=new(2);
            }
            if (bubble.TranslatePoint(default,_history) is {} p)
                _history.Offset=new(0,Math.Max(0,_history.Offset.Y+p.Y-(highlight ? 65 : Math.Clamp(top,-Math.Max(0,bubble.Bounds.Height-1),_history.Viewport.Height/2))));
            if (_find.IsVisible) return;
            if (AtBottom()) ReachedEnd();
            _jump.Content="Ir ao fim ↓";
            _jump.IsVisible=_pendingRead || !AtBottom();
        },DispatcherPriority.Loaded);
    }

    private void NewMessagesSeparator()
    {
        var mark=Label("Novas mensagens",13,Accent,true);
        mark.Name="Unread";
        mark.HorizontalAlignment=HorizontalAlignment.Center;
        mark.Margin=new(0,10);
        _messages.Children.Add(mark);
    }

    private async Task JumpAsync()
    {
        if (_busy || _sending) return;
        if (!_pendingRead) { ToEnd(); return; }
        await (_reading=LoadAsync(false,false,latest:true));
    }
}
