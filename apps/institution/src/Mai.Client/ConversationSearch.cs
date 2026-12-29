using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    private readonly Button _findToggle=Icon("FindToggle","Buscar nesta conversa",Search);
    private readonly TextBlock _matches=Label("",13,Muted,wrap:true);
    private readonly Grid _editor;
    private Reading? _returnTo;

    private void ConfigureSearch()
    {
        _find.IsVisible=_matches.IsVisible=false;
        _matches.Name="MatchCount";
        _matches.Margin=new(16,0,16,8);
        _find.Margin=new(14,0,14,8);
        _find.MaxLength=120;
        _findToggle.Click+=(_,_)=>{
            if (_find.IsVisible) { CloseSearch(); return; }
            if (!_ready || _sending || !Checkpoint()) return;
            _returnTo=_inbox.Drafts.Position(_room);
            _follow=false;
            _jump.IsVisible=false;
            _editor.IsVisible=false;
            _find.IsVisible=true;
            _selected=null;
            SearchIcon(true);
            Draw();
            _find.Focus();
        };
        _find.PropertyChanged+=(_,e)=>{
            if (e.Property!=TextBox.TextProperty || !_find.IsVisible) return;
            Draw();
            _history.ScrollToHome();
        };
    }

    private void SearchIcon(bool active)
    {
        string name=active ? "Fechar busca" : "Buscar nesta conversa";
        _findToggle.Content=Glyph(active ? Close : Search);
        AutomationProperties.SetName(_findToggle,name);
        ToolTip.SetTip(_findToggle,name);
    }

    private void SearchSummary()
    {
        var filtered=_find.IsVisible && !string.IsNullOrWhiteSpace(_find.Text);
        _older.Content=filtered ? "Buscar nas anteriores" : "Mensagens anteriores";
        _newer.Content=filtered ? "Buscar nas seguintes" : "Mensagens seguintes";
        _matches.IsVisible=filtered && _byMessage.Count>0;
        if (!_matches.IsVisible) return;
        var count=_byMessage.Count;
        _matches.Text=(count==1 ? "1 resultado" : $"{count} resultados")+
            (_more || _pendingRead ? " nas mensagens carregadas" : "");
    }

    // Searching must not acknowledge unread messages or replace the reading
    // position merely because a filtered list happens to fit on the screen.
    private void CloseSearch(string? locate=null)
    {
        if (!_find.IsVisible) return;
        _find.IsVisible=false;
        _find.Text="";
        SearchIcon(false);
        _editor.IsVisible=true;
        _highlight=null;
        _selected=locate;
        var origin=_returnTo;
        _returnTo=null;
        Draw();
        if (locate!=null) Place(locate,true);
        else if (origin!=null) Place(origin.Message,false,origin.Top);
        else ToEnd();
    }
}
