using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView : UserControl, IDisposable
{
    private readonly MainView _host;
    private readonly string _room;
    private Request? _target;
    private readonly MessagesInbox _inbox;
    private readonly SharedConversation _state;
    private readonly CancellationTokenSource _close = new();
    private readonly StackPanel _messages = new() { Spacing=10,Margin=new(14,8) };
    private readonly List<Line> _lines=[];
    private readonly ScrollViewer _history;
    private readonly Button _older = ActionButton("Older","Mensagens anteriores");
    private readonly Button _jump = ActionButton("Jump","Novas mensagens ↓");
    private readonly Button _retry = ActionButton("Retry","Tentar novamente");
    private readonly Button _send = Icon("Send","Enviar",Send,true);
    private readonly TextBox _draft = Input("Draft","Mensagem");
    private readonly TextBox _find = Input("Find","Buscar texto ou pessoa");
    private readonly TextBlock _notice = Label("",14,Error,wrap:true);
    private readonly TextBlock _quoted = Label("",14,Accent);
    private readonly Grid _quote;
    private readonly TextBlock _empty = Label("Buscando mensagens…",15,Muted,wrap:true);
    private DateTimeOffset? _workChecked;
    private readonly Dictionary<string,List<MessagesInbox.Work>> _tasks = new();
    private bool _busy, _ready, _more, _disposed, _sending, _pendingRead;
    private readonly DispatcherTimer _save = new() { Interval=TimeSpan.FromMilliseconds(400) };
    private readonly Button _ask=ActionButton("AskReply","Pedir resposta");
    private ReplyPort? ReplyAccess()
    {
        if(!_inbox.CanReadWork || _inbox.Ended.IsCancellationRequested || _disposed) return null;
        var port=_host.ReplyRequests is {} resolver ? resolver(_inbox.BoundAccount,_room,_inbox.Ended) : _inbox.ReplyFor(_room);
        return port is {Revoked.CanBeCanceled:true,Revoked.IsCancellationRequested:false} &&
            port.Room==_room && port.Account==_inbox.BoundAccount && port.Target.Revision>0 &&
            MessagesInbox.KeyPart(port.Target.Agent) && Creation.Printable(port.Target.Name,200) ? port : null;
    }
    private readonly Button _resend = ActionButton("Resend","Reenviar",true);
    private string? _selected;
    private bool _follow;
    private bool _storageError, _confirmedUnsaved;
    private readonly Button _saveLocally=ActionButton("SaveLocal","Salvar no aparelho");
    private readonly Dictionary<string,Border> _byMessage=new(StringComparer.Ordinal);
    private readonly TextBlock _saving=Label("Enviando…",14,Muted);
    private readonly Grid _reader=new() { IsVisible=false, Background=Brushes.White };
    private CancellationTokenSource? _readingFile;
    private readonly Grid _chat;

    internal ThreadView(MainView host, MessagesInbox inbox, MessagesInbox.Entry entry, Request? target=null)
    {
        _host=host;
        _room=entry.Id;
        _destination=entry;
        _target=target;
        _inbox=inbox;
        _state=inbox.Open(entry);
        Background=Surface;
        var back=Icon("Back","Conversas",BackPath);
        back.Click+=(_,_)=>host.Back();
        var header=Row("Auto,*,Auto",back,InfoButton(entry),_findToggle);
        header.Margin=new(6,10,6,12);
        ResumeBar();
        _navigation=Row("Auto,*,Auto,Auto",_previousHit,_results,_nextHit,_finishSearch);
        var top=new Border { Background=Brushes.White, Child=Column("Auto,Auto,Auto,Auto,Auto",header,_resumeBar,_find,_matches,_navigation) };
        _older.HorizontalAlignment=_jump.HorizontalAlignment=HorizontalAlignment.Center;
        _older.IsVisible=_jump.IsVisible=_retry.IsVisible=_notice.IsVisible=false;
        _older.Click+=async (_,_)=>await UpdateAsync(older:true);
        _jump.Click+=async (_,_)=>await JumpAsync();
        _newer.HorizontalAlignment=HorizontalAlignment.Center;
        _newer.IsVisible=false;
        _newer.Click+=async (_,_)=>{ if (!_busy && !_sending) await (_reading=LoadAsync(false,false,next:true)); };
        _history=new ScrollViewer {Name="History",Content=new StackPanel {Children={_older,_empty,_messages,_newer}}};
        _empty.HorizontalAlignment=HorizontalAlignment.Center;
        _empty.Margin=new(14,26);
        _jump.Background=Tint;
        _jump.VerticalAlignment=VerticalAlignment.Bottom;
        _jump.Margin=new(0,0,0,8);
        _history.ScrollChanged+=(_,_)=>{
            if (_find.IsVisible || _placing || _pendingRead) return;
            if (AtBottom()) ReachedEnd();
            else if (!_disposed && !_find.IsVisible && _follow) ToEnd();
        };
        _history.AddHandler(PointerWheelChangedEvent,(_,_)=>_follow=false, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _history.AddHandler(PointerPressedEvent,(_,_)=>_follow=false,Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _history.KeyDown+=(_,_)=>_follow=false;
        _draft.AcceptsReturn=true;
        _draft.MaxLines=5;
        _draft.MaxLength=100000;
        _draft.TextWrapping=TextWrapping.Wrap;
        _save.Tick+=(_,_)=>Flush();
        _draft.IsEnabled=false;
        _draft.PropertyChanged+=(_,e)=>{
            if(e.Property!=TextBox.TextProperty || _disposed || !_ready || _state.Pending!=null) return;
            var next=_draft.Text??"";
            // Never delete edited prose on behalf of an old insertion.
            _state.Insertion=_state.Insertion?.AfterEdit(_state.Draft,next);
            _state.Draft=next;
            _save.Stop();
            _save.Start();
            ControlsState();
        };
        _draft.KeyDown+=async (_,e)=>{
            if (e.Key==Key.Enter && e.KeyModifiers==KeyModifiers.Control && _send.IsEnabled)
            { e.Handled=true; await ResolveOrSendAsync(); }
        };
        _saving.IsVisible=false;
        _resend.IsVisible=false;
        _resend.Click+=async (_,_)=>await ResolveOrSendAsync();
        _send.Click+=async (_,_)=>await UpdateAsync(send:true);
        _saveLocally.IsVisible=false;
        AutomationProperties.SetLiveSetting(_notice,AutomationLiveSetting.Polite);
        _saveLocally.Click+=(_,_)=>{ Flush(); ControlsState(); };
        _retry.Click+=async (_,_)=>await UpdateAsync();
        var unquote=Icon("Unquote","Remover citação",Close);
        unquote.Click+=(_,_)=>{ _state.Quote=null; ClearHighlight(); Flush(); ControlsState(); };
        _quote=ComposerChip(Reply,_quoted,unquote);
        _quote.IsVisible=false;
        _attach.Click+=async (_,_)=>await ChooseSourceAsync();
        _pdfChip=PdfBar();
        _textChip=TextBar();
        _attachmentBar=new Grid { Children={_pdfChip,_textChip} };
        var context=Column("Auto,Auto",_quote,_attachmentBar);
        context.ColumnDefinitions=new("*,0");
        _ask.IsVisible=false;
        _ask.Click+=async (_,_)=>{
            if (_ask.Tag is ReplyTarget target && _ask.IsEnabled && _ask.IsVisible && _state.Pending==null)
                await UpdateAsync(send:true,request:target);
        };
        _editor=Column("Auto,Auto,Auto",context,_ask,Row("Auto,*,Auto",_attach,_draft,new Grid {Children={_send,_resend}}));
        ConfigureSearch();
        var compose=Column("Auto,Auto",Row("*,Auto",new Grid { Children={_notice,_saving} },
            new Grid { Children={_retry,_saveLocally} }),_editor);
        var bottom=new Border {Background=Brushes.White,Padding=new(12,10,12,12),Child=compose};
        void ResizeContext()
        {
            var split=Bounds.Height<420 && _quote.IsVisible && _attachmentBar.IsVisible;
            context.ColumnSpacing=split ? 6 : 0;
            context.RowSpacing=!split && _quote.IsVisible && _attachmentBar.IsVisible ? 4 : 0;
            context.ColumnDefinitions[1].Width=split ? GridLength.Star : new GridLength(0);
            Grid.SetColumn(_attachmentBar,split ? 1 : 0);
            Grid.SetRow(_attachmentBar,split ? 0 : 1);
        }
        _quote.PropertyChanged+=(_,e)=>{ if(e.Property==IsVisibleProperty) ResizeContext(); };
        _attachmentBar.PropertyChanged+=(_,e)=>{ if(e.Property==IsVisibleProperty) ResizeContext(); };
        SizeChanged+=(_,e)=>{
            var compact=e.NewSize.Height<420;
            _draft.MaxLines=compact ? 2 : 5;
            _draft.MaxHeight=compact ? 68 : double.PositiveInfinity;
            header.Margin=compact ? new(6,2) : new(6,10,6,12);
            bottom.Padding=compact ? new(10,2) : new(12,10,12,12);
            _saveLocally.Content=compact ? "Salvar agora" : "Salvar no aparelho";
            ResizeContext();
        };
        _chat=Column("Auto,*,Auto",top,Column("*,Auto",_history,_jump),bottom);
        Content=new Grid { Children={_chat,_info,_details,_reader,_preview} };
        _send.IsEnabled=false;
        Loaded+=async (_,_)=>await UpdateAsync();
    }

    private static Grid ComposerChip(string icon,TextBlock caption,Button clear)
    {
        var symbol=Glyph(icon,Accent,16);
        symbol.Margin=new(8,0,0,0);
        var row=Row("Auto,*,Auto",symbol,caption,clear);
        row.ColumnSpacing=4;
        var chip=new Grid();
        chip.Children.Add(new Border { CornerRadius=new(14),Background=Surface,Child=row });
        return chip;
    }

    internal bool Flush(Reading? position=null)
    {
        _save.Stop();
        if (_disposed || !_ready) return true;
        try
        {
            _state.Start=_draft.SelectionStart;
            _state.End=_draft.SelectionEnd;
            _state.Flush(position);
            _confirmedUnsaved=false;
            if (_storageError) { _storageError=false; Notice(); ControlsState(); }
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _storageError=true;
            Notice();
            ControlsState();
            return false;
        }
    }

    private bool AtBottom() => _history.Extent.Height-_history.Viewport.Height-_history.Offset.Y < 32;
    private void ToEnd()
    {
        _jump.IsVisible=false;
        _follow=!_pendingRead;
        Dispatcher.UIThread.Post(()=>{if(!_disposed) { _history.ScrollToEnd(); ReachedEnd(); }},DispatcherPriority.Loaded);
    }

    internal void Suspend()
    {
        if(_photo!=null) ClosePreview();
        ResetPastWork();
        // A review resumes at the delivery, never inside a confirmation or command.
        var retry=false;
        if(_snapshot is {} data && _path.TryPeek(out var id) && data.Missions.Any(m=>m.Id==id) &&
            (_editing==null || _editing.Target==id && _editing.Op is (OrgOp.Submit or OrgOp.Accept or OrgOp.Return)))
        {
            if(RememberWork(id)) ResumeBar();
            else
            {
                retry=true;
                _orgNotice="Não foi possível salvar a retomada. Mantenha a missão aberta.";
            }
        }
        if(_board!=null && (retry || _missionPicker || _authorPicker && _editing?.Op==OrgOp.Submit))
        {
            // Keep unsaved input in memory until a fresh, authorized read on foreground.
            _board.IsVisible=false;
            if(retry)
            {
                _review?.Cancel();
                _review=null;
                _snapshot=null;
            }
        }
        else CloseBoard();
        CloseStars();
        ClearJumpContext();
        Checkpoint();
        ++_inspection;
        _offer=null;
        CloseDocument();
        if (_confirmation!=null) { _confirmation=null; RenderDetails(); }
    }

    internal bool DismissOverlay()
    {
        if (_preview.IsVisible) { ClosePreview(); return true; }
        if (_reader.IsVisible) { CloseDocument(); return true; }
        if (_details.IsVisible)
        {
            if (_confirmation!=null) { _confirmation=null; RenderDetails(); }
            else CloseDetails();
            return true;
        }
        if (_starPage!=null) { CloseStars(); return true; }
        if (_copies!=null) { CloseCopies(); return true; }
        if (_board!=null) { BoardBack(); return true; }
        if (_planner!=null) { _planner.Back(); return true; }
        if (_info.IsVisible) { CloseInfo(); return true; }
        if (_find.IsVisible) { CloseSearch(); return true; }
        if (_located!=null) { ReturnResults(); return true; }
        if (_selected!=null) { _selected=_highlight=null; Draw(); return true; }

        return false;
    }

    private void ControlsState()
    {
        UpdateAttach();
        var pending=_state.Pending!=null;
        _draft.IsEnabled=_ready;
        _draft.IsReadOnly=pending || _sending || _confirmedUnsaved;
        _navigation.IsEnabled=_findToggle.IsEnabled=_ready && !_sending;
        _send.IsEnabled=_ready && !_sending && !_storageError && (_state.Pdf!=null || !string.IsNullOrWhiteSpace(_state.Draft));
        _send.IsVisible=!pending;
        _resend.IsVisible=pending && _ready;
        var retry=_state.Pdf==null && _state.Quote!=null ? "Revisar" : "Resolver";
        _resend.Content=retry;
        AutomationProperties.SetName(_resend,retry);
        _resend.IsEnabled=_send.IsEnabled;
        ShowAttachment();
        _older.IsEnabled=_newer.IsEnabled=_jump.IsEnabled=_loadFiles.IsEnabled=_laterFiles.IsEnabled=!_busy;
        _infoButton.IsEnabled=_resumeBar.IsEnabled=_ready && !_sending;
        _quote.IsVisible=_ready && _state.Quote!=null;
        _quote.IsEnabled=!pending && !_sending;
        if (_state.Quote is {} q) _quoted.Text=(pending ? "Envio anterior" : "Só no rascunho")+" · "+q.Author+" · "+SharedConversation.Excerpt(q.Body);
        if (!_state.Fits) { _send.IsEnabled=false; Notice("Reduza o texto ou retire a citação."); }
        else if (_notice.Text=="Reduza o texto ou retire a citação.") Notice();
        var target=ReplyAccess()?.Target;
        _ask.Tag=target;
        _ask.IsVisible=target!=null && !pending && _state.Pdf==null && _state.Quote==null && _ready;
        _ask.IsEnabled=_send.IsEnabled && !_confirmedUnsaved;
        if(_ask.IsVisible)
        {
            var label=target!.Policy!=null ? "Perguntar à IA · "+target.Name : "Enviar e pedir resposta a "+target.Name;
            var caption=Label(label,15,Accent,true);
            _ask.HorizontalAlignment=HorizontalAlignment.Stretch;
            _ask.Background=Tint;
            _ask.Margin=new(0,0,0,6);
            _ask.Content=caption;
            AutomationProperties.SetName(_ask,label);
        }
        if(_ask.IsVisible != (_send.Content is TextBlock))
        {
            _send.Width=_ask.IsVisible ? 88 : 48;
            _send.Content=_ask.IsVisible ? Label("Só enviar",14,Brushes.White,true) : Glyph(Send,Brushes.White);
        }
        AutomationProperties.SetName(_send,target==null?"Enviar":"Enviar só a mensagem");
        UpdateReplies();
    }

    private void Notice(string? text=null,bool retry=false)
    {
        _saveLocally.IsVisible=_storageError;
        _notice.Text=_confirmedUnsaved ? "Mensagem enviada. Registro local pendente." :
            _storageError ? "Rascunho não salvo no aparelho." :
            _ready && _state.Pending!=null ? "Envio não confirmado" : text;
        _notice.IsVisible=!string.IsNullOrEmpty(_notice.Text);
        _retry.IsVisible=!_storageError && retry && (_state.Pending==null || !_ready);
    }

    // Foreground-only reads; a user send queued behind an outstanding read is frozen
    // until that read finishes. An ambiguous POST never triggers an automatic retry.
    private Task _reading=Task.CompletedTask;
    private async Task ResolveOrSendAsync()
    {
        if (_state.Pending is {} attempt && (_state.Quote==null || _state.Pdf!=null))
            ReviewAttempt(attempt,_state.Pdf);
        else await UpdateAsync(send:true,retryAttempt:_state.Pending);
    }

    internal async Task UpdateAsync(bool send=false,bool older=false,Outgoing? retryAttempt=null,ReplyTarget? request=null)
    {
        if (_disposed || _sending) return;
        if (_reader.IsVisible)
        {
            if (_verifyOpen!=null && _readingFile==null) await CheckDocumentAsync(_verifyOpen);
            else _host.Arm(false);
            return;
        }
        ClearJumpContext();
        if (send)
        {
            if (!_ready || !_send.IsEnabled) return;
            if (!ReferenceEquals(_state.Pending,retryAttempt)) return;
            if (!Flush()) return;
            _sending=true;
            _saving.IsVisible=send;
            _notice.IsVisible=_retry.IsVisible=false;
            ControlsState();
            try
            {
                await _reading;
                if (_disposed || !_ready) return;
                await LoadAsync(true,false,request:retryAttempt?.Request ?? request);
            }
            finally { _sending=false; _saving.IsVisible=false; if (!_disposed) ControlsState(); }
        }
        else if (!_busy) await (_reading=LoadAsync(false,older));
    }

    private async Task LoadAsync(bool send,bool older,bool latest=false,bool next=false,Star? star=null,Grid? origin=null,ReplyTarget? request=null)
    {
        var ct=_close.Token;
        _busy=true;
        var changed=false;
        var confirmed=false;
        var plain=false;
        try
        {
            if (send)
            {
                // Old attempts without a recipient snapshot need explicit review.
                if (_state.Pending!=null) _state.Audience??=string.Empty;
                if (!await CheckAudienceAsync(ct)) return;
                _state.Audience??=AudienceOf(_destination);
                var port=ReplyAccess();
                plain=port!=null && request==null;
                if(request!=null && port?.Target!=request)
                {
                    Notice("Pedido indisponível. O texto foi mantido.");
                    return;
                }
                await _state.SendAsync(ct,_host.Files,port,request);
                ct.ThrowIfCancellationRequested();
                confirmed=true;
                _draft.Text="";
                _confirmedUnsaved=true;
                Flush();
                CloseSearch();
                FinishSearch();
                ClearHighlight();
                Notice();
            }
            if (confirmed && _pendingRead) latest=true;
            var direction=older ? Direction.Older : _ready && !latest ? Direction.Newer : Direction.Latest;
            var edge=_lines.Count==0 ? 0 : older ? _lines[0].Sequence : _lines[^1].Sequence;
            var target=_ready ? null : _target;
            if (target!=null)
            {
                direction=Direction.Newer;
                edge=Math.Max(0,target.Anchor.Sequence-4);
            }
            var position=!_ready && target==null ? _inbox.Drafts.Position(_room) : null;
            if (position is { Tail:true } && _host.LastSequence(_room)<=position.Seen) position=null;
            if (position!=null)
            {
                direction=Direction.Newer;
                edge=Math.Max(0,position.Sequence-4);
            }
            // Reading far back must not drain thousands of intervening messages
            // on a timer. Paging forward and jumping to the end are explicit.
            if(star!=null) { direction=Direction.Newer; edge=Math.Max(0,star.Sequence-4); }
            var passive=star==null && _pendingRead && !next && !older && !latest;
            var page=passive ? await _state.RevalidateAsync(_lines[^1],ct) : await _state.ReadAsync(direction,edge,ct);
            ct.ThrowIfCancellationRequested();
            if(star!=null)
            {
                if(origin==null || !LiveStars(origin) || !_inbox.Drafts.Marked(star) ||
                    !page.Lines.Any(l=>l.Sequence==star.Sequence && l.Id==star.Message)) return;
                CloseInfo();
                _find.IsVisible=false;
                SearchIcon(false);
                _editor.IsVisible=true;
                ResetNavigation();
                _lines.Clear();
                _boundary=0;
                _selected=_highlight=star.Message;
                _follow=false;
            }
            if (target!=null && !page.Lines.Any(l=>l.Mine && l.Id==target.Anchor.Message && l.Sequence==target.Anchor.Sequence))
            {
                _target=null;
                throw new InvalidDataException();
            }
            if (position!=null && !page.Lines.Any(l=>l.Sequence==position.Sequence && l.Id==position.Message))
                throw new InvalidDataException();
            if (latest)
            {
                if (page.Lines.Count==0 || page.Lines[^1].Sequence<_lines[^1].Sequence) throw new InvalidDataException();
                _lines.Clear();
                ResetNavigation();
                _highlight=null;
                _boundary=0;
            }
            if (!_ready || older || latest || star!=null) _more=direction==Direction.Newer ? edge>0 : page.More;
            if (!older) _pendingRead=direction==Direction.Newer && page.More;
            _newer.IsVisible=_pendingRead;
            var wasAtEnd=AtBottom();
            var priorHeight=_history.Extent.Height;
            var priorOffset=_history.Offset;
            if (page.Lines.Count>0)
            {
                var ids=_lines.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
                if (page.Lines.Any(l=>!ids.Add(l.Id))) throw new InvalidDataException();
                if (older) _lines.InsertRange(0,page.Lines);
                else _lines.AddRange(page.Lines);
                _state.Last=_lines[^1];
                if (!_ready && target==null && _state.Seen>0 && _state.Last.Sequence>_state.Seen)
                    _boundary=_state.Seen+1;
                changed=true;
            }

            var redraw = !_ready || changed || older;
            if (redraw || _links.Count!=0 || _filesUnavailable) redraw|=await RefreshLinksAsync(ct);
            if (!_ready)
            {
                _draft.Text=_state.Draft;
                _draft.SelectionStart=_state.Start;
                _draft.SelectionEnd=_state.End;
            }
            _ready=true;
            if (_inbox.CanReadWork && _lines.Any(l=>l.Mine))
            {
                Dictionary<string,List<MessagesInbox.Work>>? result=null;
                _unreachable=true;
                try { result=await _inbox.RecentWorkAsync(ct); _unreachable=result==null; }
                catch (HttpRequestException e) when (e.StatusCode!=HttpStatusCode.Unauthorized) { }
                catch (Exception e) when (e is OperationCanceledException or InvalidDataException or System.Text.Json.JsonException) { }
                ct.ThrowIfCancellationRequested();
                if (result!=null)
                {
                    try { if (_inbox.Drafts.Track(_room,_lines,result) && HistoryForRoom()!=null) redraw=true; }
                    catch (Exception e) when (e is not OutOfMemoryException) { /* Optional index failure must not fail a sent message. */ }
                }
                if (_focus is {} shown && result?.TryGetValue(shown.Line.Id,out var current)==true &&
                    current.Any(w=>w.ExecutionId==shown.Execution && w.AgentId==shown.Agent))
                    _uncertain=false;
                ResetPastWork();
                _workChecked=result==null?null:DateTimeOffset.Now;
                var relevant=_lines.Where(x=>x.Mine && result?.ContainsKey(x.Id)==true)
                    .ToDictionary(l=>l.Id,l=>result![l.Id]);
                if (relevant.Count!=_tasks.Count || relevant.Any(x=>!_tasks.TryGetValue(x.Key,out var t) || !t.SequenceEqual(x.Value)))
                {
                    _tasks.Clear();
                    foreach(var pair in relevant) _tasks.Add(pair.Key,pair.Value);
                    if (_focus is {} focused && _confirmation is {} confirm &&
                        (!_tasks.TryGetValue(focused.Line.Id,out var keep) || !Allowed(keep,confirm))) _confirmation=null;
                    redraw=changed=true;
                }
            }
            var staleTarget=target!=null && (!_tasks.TryGetValue(target.Anchor.Message,out var runs) ||
                !runs.Any(w=>w.ExecutionId==target.Run.ExecutionId && w.AgentId==target.Run.AgentId));
            if (target!=null) _target=null;
            if (position!=null || target!=null || _pendingRead) _follow=false;
            if (redraw) Draw();
            if (_board!=null) await ReviewOrganizationAsync();
            if (_info.IsVisible && redraw) { RenderFiles(); _roomError.IsVisible=false; }
            if (_details.IsVisible && (redraw || _unreachable)) RenderDetails();
            if (_details.IsVisible && !_sending) await InspectQueueAsync();
            if (older) _follow=false;
            if (older)
                Dispatcher.UIThread.Post(()=>{if(!_disposed) _history.Offset=new(0,Math.Max(0,priorOffset.Y+_history.Extent.Height-priorHeight));},DispatcherPriority.Loaded);
            else if (star!=null) Place(star.Message,true);
            else if (target!=null) Place(target.Anchor.Message,true);
            else if (position!=null) Place(position.Message,false,position.Tail ? 10 : position.Top);
            else if (latest) ToEnd();
            else if (next || _pendingRead)
            {
                if (page.Lines.Count>0) Place(page.Lines[0].Id,false);
            }
            else if ((changed || confirmed) && (wasAtEnd || confirmed) && !_find.IsVisible) ToEnd();
            else if (page.Lines.Count!=0 && !_find.IsVisible)
            {
                _jump.Content="Novas mensagens ↓";
                _jump.IsVisible=true;
            }
            var missing=_unreachable && _inbox.CanReadWork &&
                _inbox.Drafts.Bookmarks.Any(b=>b.Room==_room && b.At=="");
            _retry.Content=missing?"Atualizar":"Tentar novamente";
            AutomationProperties.SetName(_retry,missing?"Atualizar andamento sem reenviar":"Tentar novamente");
            if(_filesUnavailable && !missing) Notice("Anexos indisponíveis.",retry:true);
            else Notice(missing ? "Mensagem enviada. Andamento indisponível." :
                staleTarget ? "Andamento não confirmado na consulta recente." : null,retry:missing);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            if(_disposed) return;
            if (e is RoomUnavailable) { await _host.LeaveDeniedRoomAsync(this,_room); return; }
            if (MainView.Denied(e) || e is HttpRequestException { StatusCode:HttpStatusCode.NotFound })
            {
                _state.Clear();
                _ready=false;
                await _host.ExitAsync(false);
                return;
            }
            if (_tasks.Count!=0 || _details.IsVisible) ForgetStatus();
            CloseBoard();
            if (_info.IsVisible) InfoError("Não foi possível atualizar as mensagens.");
            _empty.IsVisible=false;
            if(e is AudienceChanged)
            {
                Notice("O grupo mudou. Retire o arquivo e confira os participantes antes de anexar de novo.");
                return;
            }
            if (send && !confirmed && _state.Pending==null)
            {
                if (Flush()) Notice("Mensagem não enviada. Rascunho salvo.");
                return;
            }
            Notice(confirmed ? plain ? "Mensagem enviada. Não foi possível atualizar." : "Mensagem enviada. Não foi possível ler a resposta." :
                send ? "Envio não confirmado." : "Não foi possível atualizar.",retry:true);
        }
        finally
        {
            _busy=false;
            if (!_disposed)
            {
                ControlsState();
                _host.Arm(changed || _tasks.Values.SelectMany(x=>x).Any(x=>Request.Active(x.State)));
            }
        }
    }

    private readonly List<(Button Button,Button Mark,Line Line)> _replies=[];
    private void UpdateReplies()
    {
        var target = _selected ?? _replies.LastOrDefault(r=>!r.Line.Mine).Line?.Id;
        foreach (var (button,mark,line) in _replies)
        {
            mark.IsVisible=_ready && !_sending && line.Id==_selected;
            button.IsVisible = _ready && !_confirmedUnsaved && _state.Pending==null && !_sending && line.Id==target;
        }
    }

    private void Draw()
    {
        if (_disposed) return;
        ClearJumpContext();
        ResetPastWork();
        var history=HistoryForRoom();
        WatchPastWork(history);
        var known=history==null ? null : _inbox.Drafts.Bookmarks.Where(b=>b.Room==_room && b.At.Length>0)
            .ToDictionary(b=>b.Message);
        _messages.Children.Clear();
        _replies.Clear();
        _byMessage.Clear();
        _older.IsVisible=_more;
        string? day=null;
        foreach(var line in _lines)
        {
            if (_find.IsVisible && !Match(line)) continue;
            var parsed=DateTimeOffset.TryParse(line.At,out var at);
            var date=parsed ? at.LocalDateTime.ToString("dd/MM/yyyy") : "";
            if(day!=date && parsed)
            {
                day=date;
                var mark=Label(at.LocalDateTime.Date==DateTime.Today ? "Hoje" : date,13,Muted,true);
                mark.HorizontalAlignment=HorizontalAlignment.Center;
                mark.Margin=new(0,8);
                _messages.Children.Add(mark);
            }
            if (!_find.IsVisible && _boundary==line.Sequence) NewMessagesSeparator();
            var stamp=parsed ? at.LocalDateTime.ToString("HH:mm") : "";
            var caption=line.Mine ? "Você" : line.Author+(line.Agent ? " · Agente" : "");
            var body=new SelectableTextBlock {Text=line.Body,TextWrapping=TextWrapping.Wrap,
                FontSize=16,Foreground=Ink,Name="Body"};
            var time=Label(stamp,12,Muted);
            var details=new StackPanel { Spacing=6,
                Children={Row("*,Auto",Label(caption,13,Accent,true),time),body} };
            if (_links.TryGetValue(line.Id,out var pdf))
            {
                var image=PdfPart.Kind(pdf.Name)=="PNG";
                var heading=image?"Imagem":"PDF";
                if (line.Body==heading) body.IsVisible=false;
                else if (line.Body.StartsWith(heading+"\n\n",StringComparison.Ordinal))
                    body.Text=line.Body[(heading.Length+2)..];
                details.Children.Insert(1,PdfCard(pdf.Name,pdf.Length));
                details.Children.Add(image?ViewPicture(pdf,line.Author):ExportButton(pdf));
            }
            if (line.Document is {} file && _inbox.MentionsArtifacts && _inbox.CanReadWork)
            {
                var open=ActionButton("OpenDocument","Ver documento");
                open.Click+=async (_,_)=>await ReadDocumentAsync(file,line.Author);
                open.Padding=new(0,4);
                details.Children.Add(open);
            }
            if (line.Mine && _tasks.TryGetValue(line.Id,out var tasks))
                foreach(var task in tasks) Work(details,line,task);
            else if(line.Mine && history!=null && known?.GetValueOrDefault(line.Id) is {} anchor &&
                anchor.Sequence==line.Sequence) PastWork(details,history,anchor,line);
            var bubble = new Border { Child=details, Padding=new(14,11), CornerRadius=line.Mine ?
                new(18,18,4,18) : new(18,18,18,4), Background=line.Mine ? Tint : Brushes.White,
                MaxWidth=540, HorizontalAlignment=line.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left };
            if (_highlight==line.Id) { bubble.BorderBrush=Accent; bubble.BorderThickness=new(2); }
            _byMessage[line.Id]=bubble;
            if (_find.IsVisible && !string.IsNullOrWhiteSpace(_find.Text))
            {
                var locate=ActionButton("Locate","Ver na conversa");
                locate.Click+=(_,_)=>Locate(line.Id);
                details.Children.Add(locate);
            }
            var reply=Icon("Quote","Citar mensagem de "+caption,Reply);
            reply.Content=Glyph(Reply,Muted,16);
            reply.VerticalAlignment=VerticalAlignment.Bottom;
            void Cite()
            {
                if (!_ready || _state.Pending!=null || _sending || _confirmedUnsaved) return;
                if (_find.IsVisible) CloseSearch(line.Id);
                if (_located!=null)
                {
                    ResetNavigation();
                    ClearHighlight();
                    Place(line.Id,true);
                }
                _selected=null;
                IncludeAudience(_destination);
                _state.Quote=new(SharedConversation.Excerpt(line.Author),SharedConversation.Excerpt(line.Body));
                Flush();
                ControlsState();
                _draft.Focus();
            }
            reply.Click+=(_,_)=>Cite();
            var item=new MenuItem();
            var star=StarButton(line,item,time);
            _replies.Add((reply,star,line));
            bubble.Tapped+=(_,e)=>{
                if (e.Source is Visual v && v.GetSelfAndVisualAncestors().OfType<Button>().Any()) return;
                _selected=_selected==line.Id ? null : line.Id;
                UpdateReplies();
            };
            var cite=new MenuItem { Header="Citar mensagem" };
            cite.Click+=(_,_)=>Cite();
            bubble.ContextMenu=new ContextMenu { Items={item,cite} };
            var slot=new StackPanel { Width=48,VerticalAlignment=VerticalAlignment.Bottom,Children={star,reply} };
            _messages.Children.Add(line.Mine ? Row("Auto,*",slot,bubble) : Row("*,Auto",bubble,slot));
        }
        UpdateReplies();
        SearchSummary();
        _empty.IsVisible=_messages.Children.Count==0;
        _empty.Text=_find.IsVisible && !string.IsNullOrWhiteSpace(_find.Text)
            ? _more || _pendingRead ? "Sem resultados nesta parte da conversa." : "Nenhum resultado."
            : "Ainda não há mensagens.";
    }

    private Func<CancellationToken,Task<bool>>? _verifyOpen;
    private bool _readerFromInfo;

    private async Task CheckDocumentAsync(Func<CancellationToken,Task<bool>> verify)
    {
        using var active=CancellationTokenSource.CreateLinkedTokenSource(_close.Token);
        active.CancelAfter(TimeSpan.FromSeconds(15));
        _readingFile=active;
        try
        {
            if (!await verify(active.Token) ||
                active.IsCancellationRequested) throw new InvalidDataException();
        }
        catch (Exception e) when(e is not OutOfMemoryException)
        {
            if (_disposed || _readingFile!=active) return;
            CloseDocument();
            if (e is RoomUnavailable) { await _host.LeaveDeniedRoomAsync(this,_room); return; }
            if (e is UnauthorizedAccessException or HttpRequestException {StatusCode:HttpStatusCode.Unauthorized})
            {
                await _host.ExitAsync(false);
                return;
            }
            ClearJumpContext();
            if (e is HttpRequestException {StatusCode:HttpStatusCode.Forbidden or HttpStatusCode.NotFound})
                ForgetStatus();
            var error=Label("Não foi possível confirmar o acesso. Volte e tente novamente.",16,Muted,wrap:true);
            error.Name="DocumentError";
            error.Margin=new(20);
            AutomationProperties.SetLiveSetting(error,AutomationLiveSetting.Assertive);
            var back=Icon("CloseDocument","Voltar",BackPath);
            back.Click+=(_,_)=>CloseDocument();
            _readerFromInfo=_info.IsVisible;
            _info.IsVisible=_chat.IsVisible=_details.IsVisible=false;
            _reader.Children.Add(Column("Auto,*",Row("Auto,*",back,Label("Acesso interrompido",18,bold:true)),error));
            _reader.IsVisible=true;
            back.Focus();
        }
        finally
        {
            if (_readingFile==active)
            {
                _readingFile=null;
                _host.Arm(false,reading:true);
            }
        }
    }

    private static Border RequestSummary(string text)
    {
        var origin=Label(text,14,Muted,wrap:true);
        origin.Name="DocumentRequest";
        return new Border { Background=Surface,Padding=new(12),CornerRadius=new(12),
            Child=new StackPanel { Spacing=4,Children={ Label("Seu pedido",13,Accent,true),origin } } };
    }

    internal void CloseDocument()
    {
        _answerEnd.Dispose();
        _readingFile?.Cancel();
        _readingFile=null;
        _verifyOpen=null;
        if (_readerFromInfo) _info.IsVisible=true;
        _readerFromInfo=false;
        _reader.Children.Clear();
        _reader.IsVisible=false;
        if (_focus!=null) _details.IsVisible=true;
        _chat.IsVisible=!_preview.IsVisible && !_details.IsVisible && !_info.IsVisible;
        if (!_disposed) _host.Arm(true);
    }

    private Task ReadDocumentAsync(Reference file,string author) =>
        ShowReaderAsync(author,null,async token=>{
            var own=_lines.Where(l=>l.Mine && l.Sequence<file.Sequence).ToDictionary(l=>l.Id,l=>l.Body);
            return new Found(await _inbox.ReadDocumentAsync(file,own,token) ?? throw new InvalidDataException());
        });

    private async Task ShowReaderAsync(string author,Lookup? query,Func<CancellationToken,Task<Found>> read)
    {
        if (_reader.IsVisible || _readingFile!=null || !_ready || _disposed || _sending) return;
        using var active=CancellationTokenSource.CreateLinkedTokenSource(_close.Token);
        _readingFile=active;
        var back=Icon("CloseDocument",query!=null ? "Voltar ao pedido" : _info.IsVisible ? "Voltar aos documentos" : "Voltar à conversa",BackPath);
        back.Click+=(_,_)=>CloseDocument();
        bool text=query?.Text==true;
        var title=Label(text ? "Resposta" : "Documento",18,bold:true);
        var header=Row("Auto,*",back,title);
        header.Margin=new(6,10);
        var content=new StackPanel {Margin=new(20,10,20,24),Spacing=16};
        var progress=Label(query==null ? "Abrindo…" : text ? "Procurando resposta…" : "Procurando documento…",15,Muted,wrap:true);
        progress.Name="DocumentProgress";
        AutomationProperties.SetLiveSetting(progress,AutomationLiveSetting.Polite);
        content.Children.Add(progress);
        var actions=new StackPanel();
        _reader.Children.Add(Column("Auto,*,Auto",header,new ScrollViewer {Content=content},actions));
        _readerFromInfo=_info.IsVisible;
        _info.IsVisible=false;
        _chat.IsVisible=false;
        _reader.IsVisible=true;
        if (query!=null) _details.IsVisible=false;
        back.Focus();
        try
        {
            var result=await read(active.Token);
            if (_disposed || active.IsCancellationRequested) return;
            if (query!=null && !Selected(query)) { CloseDocument(); return; }
            if (result.Final is {} answer && query!=null)
            {
                content.Children.Clear();
                if(answer.Revoked.IsCancellationRequested) { CloseDocument(); RenderDetails(); return; }
                _verifyOpen=async ct=>await ReadFinalAsync(query,ct)==answer;
                var current=_verifyOpen;
                _answerEnd=answer.Revoked.Register(()=>Dispatcher.UIThread.Post(()=>{
                    if(_disposed || _verifyOpen!=current) return;
                    CloseDocument();
                    RenderDetails();
                }));
                _host.Arm(false,reading:true);
                LocateAnswer(actions,query,answer.Reply);
                content.Children.Add(Label(answer.Reply.Author+" · Agente",14,Muted,true,true));
                content.Children.Add(RequestSummary(SharedConversation.Excerpt(query.Prompt.Body)));
                content.Children.Add(new SelectableTextBlock {Name="AnswerText",Text=answer.Reply.Body,
                    FontSize=17,Foreground=Ink,TextWrapping=TextWrapping.Wrap});
                return;
            }
            if (result.Document is not {} document)
            {
                progress.Text=result.Next==null ?
                    text ? "Não há resposta confirmada para este pedido." : "Nenhum documento vinculado a este pedido." :
                    "Sem documento nesta parte da conversa.";
                if (query!=null)
                {
                    content.Children.Insert(0,RequestSummary(SharedConversation.Excerpt(query.Prompt.Body)));
                    if (result.Next!=null) SearchAction(actions,result.Next,true);
                    else
                    {
                        var chat=ActionButton("ReturnToChat","Voltar à conversa",true);
                        chat.HorizontalAlignment=HorizontalAlignment.Stretch;
                        chat.Margin=new(18,8,18,16);
                        chat.Click+=(_,_)=>{ if (Selected(query)) { CloseDocument(); CloseDetails(); } };
                        actions.Children.Add(chat);
                    }
                }
                return;
            }
            content.Children.Clear();
            title.Text="Documento";
            if (query!=null && result.Source is {} source) LocateAnswer(actions,query,source);
            _verifyOpen=async ct=>{
                var reference=document.Delivery.Reference;
                var own=_lines.Where(l=>l.Mine && l.Sequence<reference.Sequence).ToDictionary(l=>l.Id,l=>l.Body);
                var current=await _inbox.ReadDocumentAsync(reference,own,ct,
                    query==null ? null : (query.Prompt.Id,query.Work.ExecutionId,query.Work.AgentId));
                return current==document;
            };
            _host.Arm(false,reading:true);
            content.Children.Add(Label($"{author} · Versão {document.Delivery.Version}",14,Muted,true,true));
            content.Children.Add(RequestSummary(document.RequestText));
            content.Children.Add(new SelectableTextBlock { Name="DocumentText",Text=document.Delivery.Text,
                FontSize=17,Foreground=Ink,TextWrapping=TextWrapping.Wrap });
        }
        catch (Exception e) when(e is not OutOfMemoryException)
        {
            if (_disposed || active.IsCancellationRequested) return;
            if (e is RoomUnavailable) { await _host.LeaveDeniedRoomAsync(this,_room); return; }
            if (e is UnauthorizedAccessException or HttpRequestException {StatusCode:HttpStatusCode.Unauthorized})
            {
                await _host.ExitAsync(false);
                return;
            }
            content.Children.Clear();
            bool denied=e is HttpRequestException {StatusCode:HttpStatusCode.Forbidden or HttpStatusCode.NotFound};
            ClearJumpContext();
            if (denied) ForgetStatus();
            var reason=text ? denied ? "Resposta indisponível para esta conta." :
                e is HttpRequestException or OperationCanceledException ? "Falha de conexão ao buscar a resposta." :
                "Não foi possível verificar a resposta." :
                denied ? "Documento indisponível para esta conta." :
                e is HttpRequestException or OperationCanceledException ? "Falha de conexão ao buscar o documento." :
                "Não foi possível verificar o documento.";
            var error=Label(reason,16,Muted,wrap:true);
            error.Name="DocumentError";
            content.Children.Add(error);
            if (!denied && query!=null)
            {
                content.Children.Insert(0,RequestSummary(SharedConversation.Excerpt(query.Prompt.Body)));
                SearchAction(actions,query,false);
            }
        }
        finally { if (ReferenceEquals(_readingFile,active)) _readingFile=null; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed=true;
        _pastRevocation.Dispose();
        ResetPastWork();
        CloseDocument();
        CloseDetails();
        CloseInfo();
        ClosePreview();
        _save.Stop();
        _close.Cancel();
        _close.Dispose();
        _messages.Children.Clear();
        _replies.Clear();
        _byMessage.Clear();
        _lines.Clear();
        _tasks.Clear();
    }
}
