using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using static Mai.Client.Elements;

namespace Mai.Client;

// Proposed read port only. No default binding or fallback to a global query.
internal sealed record PastStatus(Bookmark Anchor,string State,QueueTarget? Target=null);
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

    private void PastWork(StackPanel panel,PastWorkPort port,Bookmark anchor,Line prompt)
    {
        const string action="Consultar andamento";
        var check=ActionButton("PastWork",action);
        check.Click+=async (_,_)=>{
            if(_disposed || !_host.InForeground || !check.IsEffectivelyVisible || HistoryForRoom()!=port) return;
            ResetPastWork();
            var read=CancellationTokenSource.CreateLinkedTokenSource(_close.Token,_inbox.Ended,port.Revoked);
            var token=read.Token;
            Control? annotation=null;
            CancellationTokenRegistration watch=default;
            _resetPast=()=>{
                watch.Dispose();
                if(annotation?.Parent is StackPanel parent) parent.Children.Remove(annotation);
                read.Cancel();
                read.Dispose();
                check.IsEnabled=true;
                check.Content=action;
                AutomationProperties.SetName(check,action);
            };
            check.IsEnabled=false;
            check.Content="Consultando…";
            string text="Andamento indisponível";
            Answer? answer=null;
            try
            {
                var found=await port.Read(anchor,token);
                if(found?.Anchor==anchor)
                {
                    text=Request.Status(found.State)+" · "+DateTimeOffset.Now.ToString("HH:mm");
                    if(found is {State:"completed",Target:{} target} && target.Binding==port.Account &&
                        target.Room==port.Room && target.Message==anchor.Message && ReplySession(target)!=null)
                    {
                        await _state.RevalidateAsync(prompt,token);
                        answer=await ReadFinalAsync(prompt,target,async ()=>{
                            if(HistoryForRoom()!=port || await port.Read(anchor,token)!=found)
                                throw new UnauthorizedAccessException();
                        },token);
                    }
                }
            }
            catch(Exception e) when(e is not OutOfMemoryException) { text="Andamento indisponível"; }
            if(token.IsCancellationRequested || _disposed || !_host.InForeground || HistoryForRoom()!=port) return;
            if(answer!=null && !answer.Revoked.IsCancellationRequested)
            {
                watch=answer.Revoked.Register(()=>Dispatcher.UIThread.Post(()=>{
                    if(!token.IsCancellationRequested) ResetPastWork();
                }));
                var reply=answer.Reply;
                if(_byMessage.TryGetValue(reply.Id,out var bubble) && bubble.Child is StackPanel details &&
                    _lines.Any(l=>l.Id==reply.Id && l.Sender==reply.Sender && l.Sequence==reply.Sequence &&
                        l.Agent && !l.Mine && l.Plain && l.Body==reply.Body))
                {
                    var hint=Label("Em resposta a “"+SharedConversation.Excerpt(prompt.Body)+"”",13,Muted,wrap:true);
                    hint.Name="PastAnswer";
                    AutomationProperties.SetLiveSetting(hint,AutomationLiveSetting.Polite);
                    annotation=hint;
                    details.Children.Insert(1,hint);
                    Place(reply.Id,false,65);
                }
                else
                {
                    var body=new SelectableTextBlock {Text=reply.Body,
                        TextWrapping=Avalonia.Media.TextWrapping.Wrap,Foreground=Ink,FontSize=16};
                    annotation=new StackPanel {Name="PastAnswer",Children={Label(reply.Author+" · Agente",13,Accent,true),body}};
                    panel.Children.Add(annotation);
                }
            }
            check.Content=text;
            AutomationProperties.SetName(check,text+". "+action);
            check.IsEnabled=true;
        };
        panel.Children.Add(check);
    }
}
