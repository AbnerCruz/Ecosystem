using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Mai.Context;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed record MissionIntent(string Room,string Scope,Guid Key,string Title)
{
    internal bool Valid=>!string.IsNullOrWhiteSpace(Room) && Scope is {Length:64} &&
        Scope.All(char.IsAsciiHexDigit) && Key!=Guid.Empty && Title!=null && Creation.Printable(Title,100);
}

internal sealed partial class DraftBook
{
    private MissionIntent[] _pendingMissions=[];
    internal bool HasPendingMissions=>_pendingMissions.Length!=0;
    internal MissionIntent? PendingMission(string room,string scope)=>
        _listed.Contains(room) ? _pendingMissions.SingleOrDefault(m=>m.Room==room && m.Scope==scope) : null;

    // Persist the immutable request before dispatch. Only its own receipt can clear it.
    internal void ChangeMission(MissionIntent request,bool clear)
    {
        if(_items==null || !_listed.Contains(request.Room) || !request.Valid ||
            PendingMission(request.Room,request.Scope)!=(clear ? request : null)) throw new InvalidOperationException();
        var prior=_pendingMissions;
        _pendingMissions=clear ? prior.Where(m=>m!=request).ToArray() : [..prior,request];
        try { Write(_items,Bookmarks,_positions,_pins); }
        catch { _pendingMissions=prior; throw; }
    }
}

internal sealed class OpenMission(string room,string organization,IOpenMissionSession commands,CancellationToken ended)
{
    internal string Room=>room;
    internal string Organization=>organization;
    private readonly string scope=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {organization,commands.Policy})));
    internal MissionIntent? Pending(DraftBook drafts)=>drafts.PendingMission(room,scope);

    internal async Task<string?> ConfirmAsync(DraftBook drafts,MissionIntent? shown,string title,CancellationToken ct)
    {
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(ct,commands.Ended,ended);
        pending.Token.ThrowIfCancellationRequested();
        var request=Pending(drafts);
        if(request!=shown) throw new InvalidOperationException();
        if(request==null)
        {
            request=new(room,scope,Guid.NewGuid(),title);
            try { drafts.ChangeMission(request,false); }
            catch(Exception e) when(e is not OutOfMemoryException) { return null; }
        }
        else if(request.Title!=title) throw new InvalidOperationException();
        pending.Token.ThrowIfCancellationRequested();
        var id=await commands.CreateAsync(room,request.Key,title,pending.Token);
        var work=await commands.ReadAsync(room,pending.Token);
        pending.Token.ThrowIfCancellationRequested();
        work.Validate();
        if(work.Viewer!=commands.Viewer || work.Room!=room || work.OrganizationId!=organization ||
            !work.Missions.Any(m=>m.Id==id)) throw new InvalidDataException();
        pending.Token.ThrowIfCancellationRequested();
        drafts.ChangeMission(request,true);
        return id;
    }
}

internal sealed partial class ThreadView
{
    private void OpenMissionForm(StackPanel body,OrgView data,OpenMission proposal)
    {
        var start=ActionButton("OrgCreateMission","Nova missão",true);
        var title=Input("OrgName","Objetivo da missão");
        title.MaxLength=100;
        var status=Label("Sem responsável. A criação não inicia uma execução.",14,Muted,wrap:true);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var submit=ActionButton("OrgSave","Criar missão",true);
        var cancel=ActionButton("OrgDismiss","Cancelar");
        var form=new StackPanel{Spacing=8,Children={title,status,Row("Auto,*",cancel,submit)}};
        start.HorizontalAlignment=submit.HorizontalAlignment=HorizontalAlignment.Stretch;
        body.Children.Add(start);
        body.Children.Add(form);
        var restored=proposal.Pending(_inbox.Drafts);
        void Show(bool visible)
        {
            start.IsVisible=!visible;
            form.IsVisible=visible;
            if(restored is not { Title:var pending }) return;
            title.Text=pending;
            title.IsReadOnly=true;
            status.Text="A missão pode já ter sido criada. Vamos repetir o mesmo pedido para confirmar.";
            cancel.IsVisible=false;
            submit.Content="Retomar criação";
            AutomationProperties.SetName(submit,"Retomar criação de "+pending);
        }
        Show(restored!=null);
        start.Click+=(_,_)=>{ Show(true); title.Focus(); };
        cancel.Click+=(_,_)=>Show(false);
        submit.Click+=async (_,_)=>{
            if(_orgSave!=null || !ReferenceEquals(data,_snapshot) || !_host.InForeground ||
                !submit.IsEffectivelyVisible || !SupportsManagement()) return;
            var name=title.Text?.Trim()??"";
            if(!Creation.Printable(name,100)) { status.Text="Informe um objetivo de até 100 caracteres."; return; }
            using var pending=CancellationTokenSource.CreateLinkedTokenSource(_close.Token);
            _orgSave=pending;
            pending.CancelAfter(TimeSpan.FromSeconds(12));
            submit.IsEnabled=cancel.IsEnabled=title.IsEnabled=false;
            status.Text="Confirmando criação…";
            string? id=null;
            bool unsaved=false;
            try
            {
                id=await proposal.ConfirmAsync(_inbox.Drafts,restored,name,pending.Token);
                unsaved=id==null;
            }
            catch(Exception e) when(e is not OutOfMemoryException) { /* Reload live rights before offering a retry. */ }
            finally
            {
                if(_orgSave==pending)
                {
                    _orgSave=null;
                    if(ReferenceEquals(data,_snapshot) && _host.InForeground)
                    {
                        if(unsaved)
                        {
                            status.Text="Não foi possível salvar o pedido neste aparelho. Nada foi enviado.";
                            submit.IsEnabled=cancel.IsEnabled=title.IsEnabled=true;
                        }
                        else
                        {
                            if(id!=null) _path.Push(id);
                            await NavigateAsync();
                        }
                    }
                }
            }
        };
    }
}
