using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    private Planner? _planner;

    private void OpenPlan()
    {
        if (_planner!=null || _disposed || !_info.IsVisible || !_host.InForeground || !_ready ||
            !_inbox.Entries.Any(row=>row.Id==_room)) return;
        _planner=new Planner(_inbox.Drafts,_room,()=>!_disposed && _host.InForeground &&
            _info.IsVisible && _inbox.Entries.Any(row=>row.Id==_room),ClosePlan);
        _info.Children[0].IsVisible=false;
        _info.Children.Add(_planner);
        _planner.Start();
    }

    private void ClosePlan()
    {
        if (_planner==null) return;
        _info.Children.Remove(_planner);
        _planner=null;
        _info.Children[0].IsVisible=true;
    }

    private readonly Grid _info=new() { Background=Surface,IsVisible=false };
    private readonly StackPanel _files=new() { Spacing=6 };
    private readonly Button _pin=ActionButton("Pin","Fixar conversa");
    private readonly TextBlock _roomError=Label("",14,Error,wrap:true);
    private readonly Button _loadFiles=ActionButton("MoreFiles","Buscar nas mensagens anteriores");
    private readonly Button _laterFiles=ActionButton("LaterFiles","Buscar nas mensagens seguintes");
    private readonly Button _infoButton=ActionButton("RoomInfo","Dados da conversa");

    private readonly ContentControl _roomHeading=new();
    private readonly TextBlock _roomMembers=Label("",16,wrap:true);

    private void UpdateRoomLabels(MessagesInbox.Entry entry)
    {
        _roomHeading.Content=Row("Auto,*",Avatar(entry.Title),Label(entry.Title,21,bold:true,wrap:true));
        _roomMembers.Text=entry.Participants;
        _infoButton.Content=Row("*,Auto",new StackPanel {Spacing=2,VerticalAlignment=VerticalAlignment.Center,
            Children={Label(entry.Title,18,bold:true),Label(entry.Participants,13,Muted)}},Glyph("M6 9 L12 15 L18 9",Muted,12));
        AutomationProperties.SetName(_infoButton,"Dados de "+entry.Title);
    }

    private Button InfoButton(MessagesInbox.Entry entry)
    {
        _infoButton.IsEnabled=false;
        _infoButton.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        _infoButton.HorizontalAlignment=HorizontalAlignment.Stretch;
        _infoButton.Padding=new(0);
        UpdateRoomLabels(entry);
        _infoButton.Click+=(_,_)=>{
            if (!_ready || _sending || _disposed) return;
            Checkpoint();
            _chat.IsVisible=false;
            _info.IsVisible=true;
            OrganizationEntry();
            UpdatePin();
            RenderFiles();
        };
        var back=Icon("InfoBack","Voltar à conversa",BackPath);
        back.Click+=(_,_)=>CloseInfo();
        var head=Row("Auto,*",back,Label("Conversa",20,bold:true));
        head.Margin=new(6,10);
        var stack=new StackPanel { Spacing=16,Margin=new(18,20) };
        stack.Children.Add(_roomHeading);
        _pin.HorizontalAlignment=HorizontalAlignment.Left;
        _pin.Click+=(_,_)=>{
            try { _inbox.Drafts.TogglePin(_room); UpdatePin(); _roomError.IsVisible=false; }
            catch (Exception e) when (e is not OutOfMemoryException) { InfoError("Não foi possível salvar neste aparelho."); }
        };
        _roomError.IsVisible=false;
        stack.Children.Add(new Border { Background=Brushes.White,CornerRadius=new(18),Padding=new(16,14,16,4),
            Child=new StackPanel { Spacing=6,Children={Label("Participantes",14,Muted,true),
                _roomMembers,_pin} } });
        var work=ActionButton("WorkPlan","Plano pessoal");
        work.Background=Brushes.White;
        work.HorizontalAlignment=HorizontalAlignment.Stretch;
        work.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        work.Content=Row("*,Auto",Label("Plano pessoal",16,bold:true),Glyph("M9 5 L16 12 L9 19",Muted,16));
        work.Click+=(_,_)=>OpenPlan();
        stack.Children.Add(_managementEntry);
        _showStars.Click+=async (_,_)=>await ShowStars();
        stack.Children.Add(_showStars);
        stack.Children.Add(work);
        var copies=ActionButton("PersonalFiles","Cópias pessoais");
        copies.Click+=(_,_)=>PersonalFiles();
        stack.Children.Add(copies);
        stack.Children.Add(_roomError);
        stack.Children.Add(_files);
        _loadFiles.Click+=async (_,_)=>await UpdateAsync(older:true);
        _laterFiles.Click+=async (_,_)=>{ if (!_busy && !_sending) await (_reading=LoadAsync(false,false,next:true)); };
        _info.Children.Add(Column("Auto,*",new Border { Background=Brushes.White,Child=head },new ScrollViewer { Content=stack }));
        return _infoButton;
    }

    private void UpdatePin()
    {
        StarEntry();
        var text=_inbox.Drafts.Pinned(_room) ? "Desafixar conversa" : "Fixar conversa";
        _pin.Content=Row("Auto,Auto",Glyph(PinPath,Accent,16),Label(text,15,Accent,true));
        AutomationProperties.SetName(_pin,text);
    }

    private void InfoError(string reason)
    {
        _roomError.Text=reason;
        _roomError.IsVisible=true;
    }

    private void CloseInfo()
    {
        CloseStars();
        CloseCopies();
        CloseBoard();
        ClosePlan();
        _info.IsVisible=false;
        _roomError.IsVisible=false;
        _chat.IsVisible=true;
        if(!_disposed) ResumeBar();
        _files.Children.Clear();
    }

    // Index only real references present in authenticated pages. Reading the
    // document remains a separate, explicit, re-authorized operation.
    private void RenderFiles()
    {
        _files.Children.Clear();
        if (!_inbox.MentionsArtifacts || !_inbox.CanReadWork) return;
        _files.Children.Add(Label("Documentos",17,bold:true));
        foreach (var line in _lines.AsEnumerable().Reverse())
        {
            if (line.Document is not {} file) continue;
            var author=line.Author+" · "+When(line.At);
            var excerpt=SharedConversation.Excerpt(line.Body);
            var card=ActionButton("RoomDocument","Abrir documento. "+author+". "+excerpt);
            card.Content=Row("Auto,*",Glyph("M6 3 H14 L19 8 V21 H6 Z M14 3 V8 H19 M9 12 H16 M9 16 H14",Accent),
                new StackPanel { Spacing=5,Children={Label(excerpt,16,bold:true),Label(author,14,Muted)} });
            card.Background=Brushes.White;
            card.Padding=new(15);
            card.HorizontalAlignment=HorizontalAlignment.Stretch;
            card.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            card.Click+=async (_,_)=>await ReadDocumentAsync(file,line.Author);
            _files.Children.Add(card);
        }
        if (_files.Children.Count==1)
            _files.Children.Add(Label("Nenhum documento nas mensagens carregadas.",15,Muted,wrap:true));
        if (_more) _files.Children.Add(_loadFiles);
        if (_pendingRead) _files.Children.Add(_laterFiles);
    }
}
