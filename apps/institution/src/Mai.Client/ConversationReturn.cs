using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

// Keep only a destination in private session storage. Reload content through the host.
internal sealed record MissionLocation(string Id,bool Resources,bool Activity,bool Guidance=false,bool Result=false,ResultPosition? Position=null);
internal sealed record ResultPosition(long Version,int Item,long Round);

internal sealed partial class DraftBook
{
    private Dictionary<string,MissionLocation> _locations=new();
    internal MissionLocation? Location(string room)=>_listed.Contains(room)?_locations.GetValueOrDefault(room):null;
    internal bool Remember(string room,MissionLocation? location)
    {
        if(_items==null || !_listed.Contains(room)) return false;
        var previous=_locations;
        _locations=new(previous);
        if(location==null) _locations.Remove(room);
        else _locations[room]=location;
        try { Write(_items,Bookmarks,_positions,_pins); return true; }
        catch(Exception e) when(e is not OutOfMemoryException) { _locations=previous; return false; }
    }
}

internal sealed partial class ThreadView
{
    private readonly Grid _resumeBar=new(){IsVisible=false};
    private void ResumeBar()
    {
        _resumeBar.Children.Clear();
        _resumeBar.IsVisible=false;
        if(_inbox.Drafts.Location(_room) is not {} point ||
            !SupportsManagement()) return;
        var label=point.Result?"Retomar resultado":point.Guidance?"Retomar orientações":point.Activity?"Retomar atividade":point.Resources?"Retomar recursos":"Retomar missão";
        var resume=ActionButton("ResumeMission",label);
        resume.HorizontalAlignment=HorizontalAlignment.Stretch;
        resume.HorizontalContentAlignment=HorizontalAlignment.Left;
        var clear=Icon("ForgetMission","Remover atalho da conversa",Close);
        clear.Click+=(_,_)=>{
            if(_inbox.Drafts.Remember(_room,null)) ResumeBar();
            else Notice("Não foi possível remover o atalho.");
        };
        resume.Click+=async (_,_)=>{
            if(!_ready || _sending || _disposed || !_host.InForeground || _board!=null ||
                !_chat.IsVisible || _inbox.Drafts.Location(_room)!=point) return;
            Checkpoint();
            _chat.IsVisible=false;
            _info.IsVisible=true;
            OrganizationEntry();
            UpdatePin();
            RenderFiles();
            _path.Push(point.Id);
            _resultView=point.Result;
            _resultPosition=point.Position;
            _guidance=point.Guidance;
            _resources=point.Resources && _host.Organization is IMissionResources;
            _timeline=point.Activity && _host.Organization is IMissionHistory;
            await OpenOrganization();
        };
        _resumeBar.Children.Add(Row("*,Auto",resume,clear));
        _resumeBar.Background=Tint;
        _resumeBar.IsVisible=true;
    }

    private async Task OpenOrganization()
    {
        _info.Children[0].IsVisible=false;
        _board=new Grid{Background=Surface};
        _info.Children.Add(_board);
        if(_host.Organization is ContextConsultation query)
        {
            var current=_board;
            _contextEnd=query.Revoked.Register(()=>Avalonia.Threading.Dispatcher.UIThread.Post(()=>{
                if(_disposed || _board!=current) return;
                CloseBoard();
                OrganizationEntry(resolve:false);
                ResumeBar();
            }));
        }
        await ReviewOrganizationAsync();
    }

    private Button ConversationShortcut(OrgView? data,OrgMission? active)
    {
        var chat=Icon("OrgChat","Voltar à conversa e guardar atalho","M4 4 H20 V17 H10 L4 21 Z M8 9 H16 M8 13 H13");
        chat.IsVisible=active!=null;
        chat.Click+=(_,_)=>{
            if(active==null || data==null || !ReferenceEquals(data,_snapshot) || !_host.InForeground || _orgSave!=null) return;
            StoreReviewDrafts();
            if(_draftsChanged || !_inbox.Drafts.Remember(_room,new(active.Id,_resources,_timeline,_guidance,_resultView,_resultView?_resultPosition:null)))
            {
                _orgNotice="Não foi possível salvar neste aparelho. Mantenha a missão aberta.";
                DrawBoard(data);
                return;
            }
            var browsers=_browsers.ToArray();
            CloseInfo();
            foreach(var (key,value) in browsers) _browsers[key]=value;
            ResumeBar();
        };
        return chat;
    }
}
