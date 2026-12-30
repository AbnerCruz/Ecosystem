using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

// Local pointers are independent of execution bookmarks and shared conversation state.
internal sealed record Star(string Room,string Message,long Sequence);
internal sealed partial class DraftBook
{
    private HashSet<Star> _stars=[];
    internal bool Marked(Star mark)=>_listed.Contains(mark.Room) && _stars.Contains(mark);
    internal Star[] Stars(string room)=>_listed.Contains(room)
        ? _stars.Where(s=>s.Room==room).OrderByDescending(s=>s.Sequence).ToArray() : [];

    internal bool Toggle(Star mark)
    {
        if(_items==null || !_listed.Contains(mark.Room)) return false;
        var before=_stars;
        _stars=new(before);
        if(!_stars.Add(mark)) _stars.Remove(mark);
        try { Write(_items,Bookmarks,_positions,_pins); return true; }
        catch(Exception ex) when(ex is not OutOfMemoryException) { _stars=before; return false; }
    }
}

internal sealed partial class ThreadView
{
    private const string StarPath="M12 2 L15 9 L22 9 L16.5 14 L18.5 21 L12 17 L5.5 21 L7.5 14 L2 9 L9 9 Z";
    private readonly Button _showStars=ActionButton("ShowStars","Mensagens marcadas");
    private Grid? _starPage;

    private void StarEntry()
    {
        _showStars.IsVisible=_inbox.Drafts.Stars(_room).Length>0;
        _showStars.HorizontalAlignment=_showStars.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        _showStars.Background=Brushes.White;
        _showStars.Content=Row("Auto,*,Auto",Glyph(StarPath,Accent,18),
            Label("Mensagens marcadas",16,bold:true),Glyph("M9 5 L16 12 L9 19",Muted,16));
    }

    private Button StarButton(Line line,MenuItem item,TextBlock stamp)
    {
        var mark=new Star(_room,line.Id,line.Sequence);
        var time=stamp.Text;
        var button=Icon("MarkMessage","Marcar mensagem",StarPath);
        void Refresh()
        {
            var marked=_inbox.Drafts.Marked(mark);
            var label=marked?"Desmarcar mensagem":"Marcar mensagem neste aparelho";
            stamp.Text=marked?"★  "+time:time;
            item.Header=label;
            AutomationProperties.SetName(button,label);
            ToolTip.SetTip(button,label);
            var icon=(Avalonia.Controls.Shapes.Path)Glyph(StarPath,Accent,18);
            if(marked) icon.Fill=Accent;
            button.Content=icon;
        }
        void Toggle()
        {
            if(_disposed || !_ready || !_host.InForeground || !_chat.IsVisible || !_lines.Contains(line)) return;
            const string failure="Não foi possível salvar a marca.";
            if(!_inbox.Drafts.Toggle(mark)) { Notice(failure); return; }
            if(_notice.Text==failure) Notice();
            Refresh();
        }
        item.Click+=(_,_)=>Toggle();
        button.Click+=(_,_)=>Toggle();
        Refresh();
        return button;
    }

    private void CloseStars()
    {
        if(_starPage==null) return;
        _info.Children.Remove(_starPage);
        _starPage=null;
        _info.Children[0].IsVisible=true;
        StarEntry();
    }

    private bool LiveStars(Grid page)=>!_disposed && _starPage==page && _host.InForeground &&
        _info.IsVisible && !_inbox.Ended.IsCancellationRequested && _inbox.Entries.Any(e=>e.Id==_room);

    private async Task ShowStars()
    {
        if(_starPage!=null || _disposed || !_host.InForeground || !_info.IsVisible || !_ready) return;
        var page=_starPage=new Grid {Background=Surface};
        _info.Children[0].IsVisible=false;
        _info.Children.Add(page);
        var back=Icon("StarsBack","Voltar aos dados da conversa",BackPath);
        back.Click+=(_,_)=>CloseStars();
        var header=Row("Auto,*",back,Label("Mensagens marcadas",20,bold:true));
        header.Margin=new(6,8);
        var cards=new StackPanel {Spacing=10};
        var note=Label("Só neste aparelho",14,Muted,wrap:true);
        AutomationProperties.SetLiveSetting(note,AutomationLiveSetting.Polite);
        var more=ActionButton("MoreStars","Ver mais");
        page.Children.Add(Column("Auto,*",header,new ScrollViewer {Content=new StackPanel
            {Spacing=12,Margin=new(16),Children={note,cards,more}}}));
        var marks=_inbox.Drafts.Stars(_room);
        var index=0;
        async Task Read()
        {
            more.IsVisible=false;
            note.Text="Carregando…";
            try
            {
                // Read excerpts only on request. Never scan intervening history.
                var end=Math.Min(index+6,marks.Length);
                for(;index<end;index++)
                {
                    var mark=marks[index];
                    if(!LiveStars(page)) return;
                    var batch=await _state.ReadAsync(Direction.Newer,mark.Sequence-1,_close.Token,1);
                    if(!LiveStars(page)) return;
                    if(!_inbox.Drafts.Marked(mark)) continue;
                    var open=ActionButton("OpenStar","Ver na conversa");
                    open.HorizontalAlignment=open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    open.Background=Brushes.White;
                    if(batch.Lines is [var line] && line.Id==mark.Message && line.Sequence==mark.Sequence)
                    {
                        var excerpt=SharedConversation.Excerpt(line.Body);
                        var author=(line.Mine?"Você":line.Author)+" · "+When(line.At);
                        open.Content=new StackPanel {Spacing=6,Children={Label(author,13,Accent,true),Label(excerpt,16,wrap:true)}};
                        AutomationProperties.SetName(open,"Ver na conversa. "+author+". "+excerpt);
                        open.Click+=async (_,_)=>{
                            if(!LiveStars(page)) return;
                            await _reading;
                            if(!LiveStars(page) || _busy || !_inbox.Drafts.Marked(mark)) return;
                            note.Text="Abrindo…";
                            await (_reading=LoadAsync(false,false,star:mark,origin:page));
                            if(LiveStars(page)) note.Text="Não foi possível abrir a mensagem. Tente novamente.";
                        };
                    }
                    else { open.IsEnabled=false; open.Content="Mensagem indisponível"; }
                    var remove=Icon("RemoveStar","Desmarcar mensagem",StarPath);
                    var filled=(Avalonia.Controls.Shapes.Path)Glyph(StarPath,Accent,18);
                    filled.Fill=Accent;
                    remove.Content=filled;
                    var row=Row("*,Auto",open,remove);
                    remove.Click+=(_,_)=>{
                        if(!LiveStars(page) || !_inbox.Drafts.Marked(mark)) return;
                        if(!_inbox.Drafts.Toggle(mark)) { note.Text="Não foi possível remover a marca."; return; }
                        cards.Children.Remove(row);
                        Draw();
                        if(_inbox.Drafts.Stars(_room).Length==0) CloseStars();
                    };
                    cards.Children.Add(row);
                }
                note.Text="Só neste aparelho";
                more.Content="Ver mais";
                more.IsVisible=index<marks.Length;
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {
                if(!LiveStars(page)) return;
                if(e is RoomUnavailable) { CloseStars(); await _host.LeaveDeniedRoomAsync(this,_room); return; }
                if(MainView.Denied(e)) { CloseStars(); await _host.ExitAsync(false); return; }
                note.Text="Não foi possível ler as mensagens.";
                more.Content="Tentar novamente";
                more.IsVisible=true;
            }
        }
        more.Click+=async (_,_)=>await Read();
        await Read();
    }
}
