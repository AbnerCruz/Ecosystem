using Avalonia.Automation;
using Avalonia.Controls;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    private readonly Button _findToggle=Icon("FindToggle","Buscar nesta conversa",Search);
    private readonly TextBlock _matches=Label("",13,Muted,wrap:true);
    private readonly Grid _editor;
    private Reading? _returnTo;

    private readonly Button _previousHit=Icon("PreviousHit","Resultado anterior","M5 15 L12 8 L19 15");
    private readonly Button _nextHit=Icon("NextHit","Resultado seguinte","M5 9 L12 16 L19 9");
    private readonly Button _results=ActionButton("ReturnResults","Resultados");
    private readonly Button _finishSearch=Icon("FinishSearch","Encerrar busca",Close);
    private readonly Grid _navigation;
    private string? _located;

    private readonly List<string> _hits=[];

    private bool Match(Line line)=>Matches(line.Author+" "+line.Body,_find.Text??"");

    private void Locate(string id)
    {
        if (!_find.IsVisible || string.IsNullOrWhiteSpace(_find.Text) || !_byMessage.ContainsKey(id)) return;
        _located=id;
        CloseSearch(id);
    }

    private void Navigate(int delta)
    {
        if (_located==null || _disposed) return;
        int index=_hits.IndexOf(_located);
        if (index<0) { ResetNavigation(); return; }
        index+=delta;
        if(index<0 || index>=_hits.Count) return;
        _results.Content=$"Resultados · {index+1} de {_hits.Count}";
        AutomationProperties.SetName(_results,$"Voltar aos resultados da busca, {index+1} de {_hits.Count} nas mensagens carregadas");
        _previousHit.IsEnabled=index>0;
        _nextHit.IsEnabled=index+1<_hits.Count;
        if(delta==0) return;
        _selected=_located=_hits[index];
        ClearHighlight();
        UpdateReplies();
        Place(_located,true);
    }

    private void ClearHighlight()
    {
        if (_highlight is {} id && _byMessage.TryGetValue(id,out var previous))
            previous.BorderThickness=default;
        _highlight=null;
    }

    private void FinishSearch()
    {
        if(_located==null) return;
        ResetNavigation();
        _selected=null;
        ClearHighlight();
        UpdateReplies();
    }

    private void ResetNavigation()
    {
        _navigation.IsVisible=false;
        _hits.Clear();
        _returnTo=null;
        _find.Text="";
        _located=null;
    }

    private void ReturnResults()
    {
        if (_located is not {} id || _disposed || _sending || !Flush()) return;
        _located=_selected=_highlight=null;
        _navigation.IsVisible=_jump.IsVisible=_editor.IsVisible=_follow=false;
        _find.IsVisible=true;
        SearchIcon(true);
        Draw();
        Place(id,false,12);
    }

    private void ConfigureSearch()
    {
        _find.IsVisible=_matches.IsVisible=false;
        _navigation.IsVisible=false;
        _results.Padding=new(2,4);
        AutomationProperties.SetLiveSetting(_results,AutomationLiveSetting.Polite);
        _previousHit.Click+=(_,_)=>Navigate(-1);
        _nextHit.Click+=(_,_)=>Navigate(1);
        _results.Click+=(_,_)=>ReturnResults();
        _finishSearch.Click+=(_,_)=>FinishSearch();
        _matches.Name="MatchCount";
        _matches.Margin=new(16,0,16,8);
        _find.Margin=new(14,0,14,8);
        _find.MaxLength=120;
        _findToggle.Click+=(_,_)=>{
            if (_find.IsVisible) { CloseSearch(); return; }
            if (_located!=null) { ReturnResults(); _find.Focus(); return; }
            if (!_ready || _sending || !Checkpoint()) return;
            ClearHighlight();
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
        _navigation.IsVisible=_located!=null;
        _hits.Clear();
        if (_located!=null)
        {
            foreach(var line in _lines) if(Match(line)) _hits.Add(line.Id);
            Navigate(0);
        }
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
        SearchIcon(false);
        _editor.IsVisible=true;
        _highlight=null;
        _selected=locate;
        var origin=_returnTo;
        if(_located==null) ResetNavigation();
        Draw();
        if (locate!=null) Place(locate,true);
        else if (origin!=null) Place(origin.Message,false,origin.Top);
        else ToEnd();
    }
}
