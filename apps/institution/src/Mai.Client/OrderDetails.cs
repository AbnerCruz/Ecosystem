using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    private readonly Grid _details = new() { IsVisible=false, Background=Surface };
    private (Line Line,string Execution,string Agent)? _focus;
    private MessagesInbox.Work? _confirmation;
    private bool _uncertain, _unreachable;

    private bool Allowed(IEnumerable<MessagesInbox.Work> current,MessagesInbox.Work expected) =>
        (expected.State=="paused"
            ? _offer is { CanCancelPaused:true, State:"paused" } q && q.Target.Execution==expected.ExecutionId &&
                q.Target.Agent==expected.AgentId && q.Target.Message==_focus?.Line.Id
            : expected.CanCancel && Request.Active(expected.State)) && current.Contains(expected) &&
        current.Count(w=>w.AgentId==expected.AgentId)==1;

    private void Work(StackPanel panel,Line line,MessagesInbox.Work work)
    {
        var text=work.Agent+" · "+Request.Status(work.State);
        var open=ActionButton("OrderDetails","Detalhes do pedido. "+text);
        open.HorizontalAlignment=HorizontalAlignment.Stretch;
        open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        open.Padding=new(0,4);
        var label=Label(text,14,Accent,true,true);
        label.Name="Progress";
        open.Content=Row("*,Auto",label,Glyph("M9 5 L16 12 L9 19",Accent,14));
        async Task Open(bool lookup)
        {
            if (_disposed || _sending || _reader.IsVisible || _details.IsVisible ||
                !_host.InForeground || !_tasks.TryGetValue(line.Id,out var current) || !current.Contains(work)) return;
            _offer=null;
            _checkQueue=false;
            _focus=(line,work.ExecutionId,work.AgentId);
            _confirmation=null;
            _uncertain=false;
            _chat.IsVisible=false;
            _details.IsVisible=true;
            RenderDetails();
            if(lookup) await LookUpAsync(new(line,work,true));
            else await InspectQueueAsync();
        }
        open.Click+=async (_,_)=>await Open(false);
        panel.Children.Add(open);
        if(work.State=="completed")
        {
            try { if(ReplySession(Address(line,work))==null) return; }
            catch(Exception ex) when(ex is not OutOfMemoryException) { return; }
            var reply=ActionButton("DirectReply","Consultar resposta");
            reply.Click+=async (_,_)=>await Open(true);
            panel.Children.Add(reply);
        }
    }

    private void CloseDetails()
    {
        ++_inspection;
        _offer=null;
        _focus=null;
        _confirmation=null;
        _uncertain=false;
        _details.Children.Clear();
        _details.IsVisible=false;
        _chat.IsVisible=true;
    }

    private void RenderDetails()
    {
        if (_disposed || _focus is not {} target) return;
        _details.Children.Clear();
        var back=Icon("DetailBack","Voltar à conversa",BackPath);
        back.Click+=(_,_)=>CloseDetails();
        var top=Row("Auto,*",back,Label("Pedido",20,bold:true));
        top.Margin=new(6,10);
        var stack=new StackPanel { Spacing=16,Margin=new(18,22) };
        var actions=new StackPanel { Spacing=6,Margin=new(18,8,18,16) };
        _details.Children.Add(Column("Auto,*,Auto",new Border { Background=Brushes.White,Child=top },
            new ScrollViewer {Content=stack},actions));

        var work=_tasks.GetValueOrDefault(target.Line.Id)?.SingleOrDefault(w=>
            w.ExecutionId==target.Execution && w.AgentId==target.Agent);
        if (work!=null)
        {
            var status=Label(Request.Status(work.State),16,work.State=="failed" ? Error : Accent,true,true);
            status.Name="RunState";
            status.Loaded+=(_,_)=>{
                if (!_disposed && _host.InForeground && !_uncertain && !_unreachable && !_sending &&
                    _focus==target && status.IsEffectivelyVisible && target.Line.Mine &&
                    _tasks.GetValueOrDefault(target.Line.Id)?.Contains(work)==true)
                    _inbox.Drafts.MarkViewed(_room,target.Line.Id,work);
            };
            AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
            stack.Children.Add(Row("Auto,*",Avatar(work.Agent),new StackPanel { Spacing=3,Children={
                Label(work.Agent,19,bold:true),status }}));
            if (!_unreachable && !_uncertain && !_sending && _workChecked is {} seen)
            {
                // Only the status was observed. The request timestamp is not agent activity.
                var info=Label("Consulta em "+seen.ToString("dd/MM · HH:mm")+
                    (work.State=="waiting"?"\nMotivo da espera indisponível nesta conversa.":""),14,Muted,wrap:true);
                info.Name="WorkChecked";
                stack.Children.Add(info);
            }
        }
        var stamp=DateTimeOffset.TryParse(target.Line.At,out var at) ?
            at.ToLocalTime().ToString("dd/MM/yyyy · HH:mm") : "";
        stack.Children.Add(new Border { Background=Brushes.White,CornerRadius=new(18),Padding=new(16),
            Child=new StackPanel {Spacing=10,Children={Label("Você · "+stamp,14,Muted,true),
                new SelectableTextBlock { Name="RequestText",Text=target.Line.Body,FontSize=17,
                    Foreground=Ink,TextWrapping=TextWrapping.Wrap }}}});
        if (_sending)
        {
            actions.Children.Add(Label("Conferindo pedido…",15,Muted));
            return;
        }
        if (_uncertain || work==null)
        {
            var info=Label(_uncertain ? "Cancelamento sem confirmação." :
                _unreachable ? "Não foi possível atualizar o pedido." : "Pedido indisponível.",15,Muted,wrap:true);
            info.Name="Unconfirmed";
            AutomationProperties.SetLiveSetting(info,AutomationLiveSetting.Polite);
            actions.Children.Add(info);
            if (_uncertain || _unreachable)
            {
                var check=ActionButton("CheckStatus","Conferir andamento");
                check.Click+=async (_,_)=>await UpdateAsync();
                actions.Children.Add(check);
            }
            return;
        }
        if (work.State is "completed" or "succeeded")
        {
            ResultAction(actions,target.Line,work);
            if(!actions.Children.OfType<Button>().Any(b=>b.Name=="FindResult"))
                actions.Children.Add(Label("Resultado sem confirmação nesta conversa.",15,Muted,wrap:true));
            return;
        }
        if (!Allowed(_tasks[target.Line.Id],work)) { QueueButton(actions,work); return; }
        var confirm=_confirmation==work;
        if (confirm)
        {
            actions.Children.Add(Label("Cancelar este pedido de "+work.Agent+"?",17,bold:true,wrap:true));
            var keep=ActionButton("Keep","Manter pedido");
            keep.HorizontalAlignment=HorizontalAlignment.Stretch;
            keep.Click+=(_,_)=>{_confirmation=null; RenderDetails();};
            actions.Children.Add(keep);
        }
        var cancel=ActionButton(confirm ? "ConfirmCancel" : "Cancel",confirm ? "Confirmar cancelamento" : "Cancelar pedido");
        cancel.HorizontalAlignment=HorizontalAlignment.Stretch;
        cancel.Foreground=Error;
        cancel.Click+=async (_,_)=>{
            if (_disposed || _sending || _focus!=target) return;
            if (!confirm) { _confirmation=work; RenderDetails(); }
            else if (_confirmation==work) await CancelAsync(target.Line,work);
        };
        actions.Children.Add(cancel);
        QueueButton(actions,work);
    }

    private async Task CancelAsync(Line line,MessagesInbox.Work work)
    {
        var ct=_close.Token;
        var paused=work.State=="paused" ? _offer : null;
        var ticket=_inspection;
        _sending=true;
        _confirmation=null;
        RenderDetails();
        ControlsState();
        try
        {
            await _reading;
            if (_disposed || _focus?.Execution!=work.ExecutionId) return;
            // The status and grant must still belong to this exact request.
            // A changed state needs fresh consent. No state read can mutate the job.
            var now=await _inbox.RecentWorkAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (_focus?.Execution!=work.ExecutionId) return;
            if (now?.TryGetValue(line.Id,out var runs)==true && Allowed(runs,work))
            {
                _uncertain=true;
                try
                {
                    if (work.State=="paused")
                    {
                        if (paused!=null && paused==_offer && ticket==_inspection && _host.InForeground &&
                            _host.QueueControl is {} control)
                            await control.ChangeAsync(paused,ct,cancel:true);
                    }
                    else await _inbox.CancelOwnAsync(line.Id,work,ct);
                }
                catch (InvalidOperationException) when (paused!=null) { /* Authority changed. Read back the same job. */ }
                catch (HttpRequestException e) when (e.StatusCode!=HttpStatusCode.Unauthorized) { }
                catch (Exception e) when (e is InvalidDataException or OperationCanceledException or System.Text.Json.JsonException) { }
                ct.ThrowIfCancellationRequested();
            }
            await LoadAsync(false,false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when(ex is not OutOfMemoryException)
        {
            if (_disposed) return;
            if (MainView.Denied(ex)) await _host.ExitAsync(false);
            else { ForgetStatus(); _host.Arm(true); }
        }
        finally
        {
            _sending=false;
            if (!_disposed) { ControlsState(); RenderDetails(); await InspectQueueAsync(); }
        }
    }

    private void ForgetStatus()
    {
        _confirmation=null;
        _unreachable=true;
        _tasks.Clear();
        Draw();
        RenderDetails();
    }
}
