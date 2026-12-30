using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using static Mai.Client.Elements;

namespace Mai.Client;

// Proposed read port only. No default binding or fallback to a global query.
internal sealed record PastStatus(Bookmark Anchor,string State);
internal sealed record PastWorkPort(MessagesBinding Account,string Room,CancellationToken Revoked,
    Func<Bookmark,CancellationToken,Task<PastStatus?>> Read);

public sealed partial class MainView
{
    internal PastWorkPort? PastWork {get;init;}
}

internal sealed partial class ThreadView
{
    private PastWorkPort? HistoryForRoom()=>_inbox.CanReadWork && !_inbox.Ended.IsCancellationRequested &&
        _host.PastWork is { Revoked.CanBeCanceled:true, Revoked.IsCancellationRequested:false } port &&
        port.Account==_inbox.BoundAccount && port.Room==_room && _inbox.Entries.Any(e=>e.Id==_room) ? port : null;

    private CancellationTokenRegistration _pastRevocation;
    private void WatchPastWork(PastWorkPort? port)
    {
        _pastRevocation.Dispose();
        if(port!=null)
            _pastRevocation=port.Revoked.Register(()=>Dispatcher.UIThread.Post(()=>{
                if(!_disposed) Draw();
            }));
    }

    private Action? _resetPast;
    private void ResetPastWork() { _resetPast?.Invoke(); _resetPast=null; }

    private void PastWork(StackPanel panel,PastWorkPort port,Bookmark anchor)
    {
        const string action="Consultar andamento";
        var check=ActionButton("PastWork",action);
        check.Click+=async (_,_)=>{
            if(_disposed || !_host.InForeground || !check.IsEffectivelyVisible || HistoryForRoom()!=port) return;
            ResetPastWork();
            var read=CancellationTokenSource.CreateLinkedTokenSource(_close.Token,_inbox.Ended,port.Revoked);
            var token=read.Token;
            _resetPast=()=>{
                read.Cancel();
                read.Dispose();
                check.IsEnabled=true;
                check.Content=action;
                AutomationProperties.SetName(check,action);
            };
            check.IsEnabled=false;
            check.Content="Consultando…";
            string text="Andamento indisponível";
            try
            {
                var found=await port.Read(anchor,token);
                if(found?.Anchor==anchor) text=Request.Status(found.State)+" · "+DateTimeOffset.Now.ToString("HH:mm");
            }
            catch(Exception e) when(e is not OutOfMemoryException) { }
            if(token.IsCancellationRequested || _disposed || !_host.InForeground || HistoryForRoom()!=port) return;
            check.Content=text;
            AutomationProperties.SetName(check,text+". "+action);
            check.IsEnabled=true;
        };
        panel.Children.Add(check);
    }
}
