using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

// A host must explicitly supply this capability for the authenticated participant.
// Message membership, a cancel grant, and a model being available are not a pause grant.
internal sealed record QueueTarget(MessagesBinding Binding,string Room,string Message,string Execution,string Agent);
internal sealed record QueueOffer(QueueTarget Target,string State,long Revision,string Policy,bool CanCancelPaused);
internal interface IQueueControl
{
    Task<QueueOffer?> InspectAsync(QueueTarget target,CancellationToken token);
    Task ChangeAsync(QueueOffer offer,CancellationToken token,bool cancel=false);
}

public sealed partial class MainView
{
    internal IQueueControl? QueueControl { get; init; }
}

internal sealed partial class ThreadView
{
    private long _inspection;
    private bool _checkQueue;
    private QueueOffer? _offer;

    private async Task InspectQueueAsync()
    {
        if (_host.QueueControl is not {} queue || _focus is not {} focus || !_host.InForeground || _sending) return;
        var version=++_inspection;
        var token=_close.Token;
        var target=new QueueTarget(_inbox.BoundAccount,_room,focus.Line.Id,focus.Execution,focus.Agent);
        QueueOffer? result=null;
        try { result=await queue.InspectAsync(target,token); }
        catch(Exception ex) when(ex is not OutOfMemoryException) { }
        if (_disposed || version!=_inspection || _focus!=focus || token.IsCancellationRequested) return;
        if (_confirmation?.State=="paused" && _offer!=result) _confirmation=null;
        _offer=result is {Revision:>0,State:"queued" or "paused"} && result.Target==target ? result : null;
        if (_offer!=null && _focus is {} current &&
            _tasks.GetValueOrDefault(current.Line.Id)?.Any(w=>w.ExecutionId==current.Execution && w.State==_offer.State)==true)
            _checkQueue=false;
        RenderDetails();
    }

    private void QueueButton(StackPanel actions,MessagesInbox.Work work)
    {
        if (_host.QueueControl is not {} queue || _focus is not {} target || _confirmation!=null) return;
        if (_checkQueue)
        {
            var note=Label("Confira o estado atual antes de tentar outra vez.",14,Muted,wrap:true);
            AutomationProperties.SetLiveSetting(note,AutomationLiveSetting.Polite);
            actions.Children.Add(note);
        }
        if (_offer is not {} offer || offer.Target.Execution!=work.ExecutionId ||
            offer.Target.Agent!=work.AgentId || offer.Target.Message!=target.Line.Id || work.State!=offer.State) return;
        var pause=offer.State=="queued";
        var title=pause ? "Pausar na fila" : "Voltar à fila";
        actions.Children.Add(Label(pause?"A pausa vale só para este pedido antes de começar.":
            "Pedido pausado antes de iniciar. Voltar à fila mantém o mesmo pedido.",14,Muted,wrap:true));
        var button=ActionButton(pause ? "PauseTask" : "ResumeTask",title,true);
        var icon=pause ? "M8 5 V19 M16 5 V19" : "M7 4 L19 12 L7 20 Z";
        button.Content=Row("Auto,Auto",Glyph(icon,Avalonia.Media.Brushes.White,16),Label(title,15,Avalonia.Media.Brushes.White,true));
        button.HorizontalAlignment=HorizontalAlignment.Stretch;
        button.Click+=async (_,_)=>{
            if (_disposed || _sending || _offer!=offer || _focus!=target || !_host.InForeground) return;
            var token=_close.Token;
            var inspection=++_inspection;
            _offer=null;
            _sending=true;
            _checkQueue=false;
            RenderDetails();
            ControlsState();
            try
            {
                await _reading;
                token.ThrowIfCancellationRequested();
                if (_focus!=target || !_host.InForeground || _inspection!=inspection) return;
                var live=await queue.InspectAsync(offer.Target,token);
                if (_focus!=target || !_host.InForeground || _inspection!=inspection) return;
                if (live==offer) await queue.ChangeAsync(offer,token);
                else _checkQueue=true;
            }
            catch(Exception ex) when(ex is not OutOfMemoryException) { _checkQueue=true; }
            finally
            {
                if (!_disposed && _host.InForeground) await LoadAsync(false,false);
                _sending=false;
                if (!_disposed)
                {
                    ControlsState();
                    RenderDetails();
                    await InspectQueueAsync();
                }
            }
        };
        actions.Children.Add(button);
    }
}
