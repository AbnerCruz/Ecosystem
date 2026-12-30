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
    internal bool Remember(string room,MissionLocation? location,Dictionary<string,ReviewDraft>? reviews=null)
    {
        if(_items==null || !_listed.Contains(room)) return false;
        var previous=_locations;
        _locations=new(previous);
        if(location==null) _locations.Remove(room);
        else _locations[room]=location;
        // SaveReviews serializes the whole journal, including the staged location.
        if(reviews!=null)
        {
            if(SaveReviews(room,reviews)) return true;
            _locations=previous;
            return false;
        }
        try { Write(_items,Bookmarks,_positions,_pins); return true; }
        catch(Exception e) when(e is not OutOfMemoryException) { _locations=previous; return false; }
    }
}

internal sealed partial class ThreadView
{
    private readonly Grid _resumeBar=new(){IsVisible=false};
    private bool _directBoard;
    private void ResumeBar()
    {
        _resumeBar.Children.Clear();
        _resumeBar.IsVisible=false;
        if(!SupportsManagement()) return;
        var point=_inbox.Drafts.Location(_room);
        var label=point==null?"Missões e equipe":point.Result?"Retomar resultado":point.Guidance?"Retomar orientações":point.Activity?"Retomar atividade":point.Resources?"Retomar recursos":"Retomar missão";
        var resume=ActionButton(point==null?"ConversationWork":"ResumeMission",label);
        resume.MinHeight=44;
        resume.HorizontalAlignment=HorizontalAlignment.Stretch;
        resume.HorizontalContentAlignment=HorizontalAlignment.Left;
        if(point==null)
        {
            resume.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            resume.Content=Row("*,Auto",Label(label,15,Accent,true),Glyph("M9 5 L16 12 L9 19",Accent,16));
        }
        var clear=Icon("ForgetMission","Remover atalho da conversa",Close);
        clear.Click+=(_,_)=>{
            if(_inbox.Drafts.Remember(_room,null)) ResumeBar();
            else Notice("Não foi possível remover o atalho.");
        };
        async Task OpenWork(MissionLocation? destination)
        {
            if(!_ready || _sending || _disposed || !_host.InForeground || _board!=null ||
                !_chat.IsVisible || _inbox.Drafts.Location(_room)!=point) return;
            if(!SupportsManagement()) { ResumeBar(); Notice("Gestão indisponível nesta sessão."); return; }
            if(!Checkpoint()) return;
            _chat.IsVisible=false;
            _info.IsVisible=true;
            OrganizationEntry();
            UpdatePin();
            RenderFiles();
            _directBoard=destination==null;
            if(destination==null) { await OpenOrganization(); return; }
            _path.Push(destination.Id);
            _resultView=destination.Result;
            _resultPosition=destination.Position;
            _guidance=destination.Guidance;
            _resources=destination.Resources && _host.Organization is IMissionResources;
            _timeline=destination.Activity && _host.Organization is IMissionHistory;
            await OpenOrganization();
        }
        resume.Click+=async (_,_)=>await OpenWork(point);
        if(point==null) _resumeBar.Children.Add(resume);
        else
        {
            var list=ActionButton("ConversationWork","Missões");
            list.MinHeight=44;
            Avalonia.Automation.AutomationProperties.SetName(list,"Ver missões e equipe");
            list.Click+=async (_,_)=>await OpenWork(null);
            _resumeBar.Children.Add(Row("*,Auto,Auto",resume,list,clear));
        }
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

    private bool RememberWork(string id)
    {
        var point=new MissionLocation(id,_resources,_timeline,_guidance,_resultView,_resultView?_resultPosition:null);
        if(!_inbox.Drafts.Remember(_room,point,_draftsChanged?_reviewDrafts:null)) return false;
        _draftsChanged=false;
        return true;
    }

    private Button ConversationShortcut(OrgView? data,OrgMission? active)
    {
        var chat=Icon("OrgChat","Voltar à conversa e guardar atalho","M4 4 H20 V17 H10 L4 21 Z M8 9 H16 M8 13 H13");
        chat.IsVisible=active!=null;
        chat.Click+=(_,_)=>{
            if(active==null || data==null || !ReferenceEquals(data,_snapshot) || !_host.InForeground || _orgSave!=null) return;
            if(!RememberWork(active.Id))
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
