using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    private bool CanPickFile=>_host.SelectText!=null || TopLevel.GetTopLevel(this)?.StorageProvider.CanOpen==true;
    private bool HasPersonalMissions=>_inbox.Drafts.Plan(null)?.Missions.Length>0;

    private async Task ChooseSourceAsync()
    {
        if(!HasPersonalMissions) { await PickTextAsync(); return; }
        if(!_attach.IsEnabled || _disposed || !_host.InForeground || !_chat.IsVisible || !Flush()) return;
        var plan=_inbox.Drafts.Plan(null)!;
        var original=_state.Draft;
        var back=Icon("CancelExcerpt","Voltar à conversa",BackPath);
        back.Click+=(_,_)=>ClosePreview();
        var header=Row("Auto,*",back,Label("Adicionar ao rascunho",19,bold:true));
        header.Margin=new(6,10);
        var stack=new StackPanel {Margin=new(18,8),Spacing=12};
        var scroll=new ScrollViewer {Content=stack};
        var page=Column("Auto,*",header,scroll);
        _preview.Children.Add(page);
        _chat.IsVisible=false;
        _preview.IsVisible=true;
        bool Current()=>!_disposed && _host.InForeground && !_inbox.Ended.IsCancellationRequested &&
            _preview.Children.Contains(page) && _preview.IsVisible && _state.Pending==null && !_sending &&
            !_confirmedUnsaved && _state.Draft==original && ReferenceEquals(plan,_inbox.Drafts.Plan(null));
        if(CanPickFile)
        {
            var file=ActionButton("ChooseFile","Escolher arquivo");
            file.Click+=async (_,_)=>{ if(Current()) { ClosePreview(); await PickTextAsync(); } };
            stack.Children.Add(file);
        }
        const string source="Plano pessoal";
        stack.Children.Add(Label(source,17,bold:true));
        stack.Children.Add(Label("Escolha uma missão para conferir o texto.",15,Muted,wrap:true));
        foreach(var mission in plan.Missions)
        {
            var select=ActionButton("PickMission",mission.Title);
            select.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            select.Content=Row("*,Auto",Label(mission.Title,16,bold:true,wrap:true),Glyph("M9 5 L16 12 L9 19",Muted,16));
            select.HorizontalAlignment=HorizontalAlignment.Stretch;
            stack.Children.Add(select);
            select.Click+=(_,_)=>{
                if(!Current() || !stack.Children.Contains(select)) return;
                var block=source+"\n"+mission.Title+"\nCritério · "+mission.Acceptance;
                var next=(original.Length==0?"":original+"\n\n")+block;
                var audience=_destination;
                stack.Children.Clear();
                scroll.Offset=default;
                stack.Children.Add(Destination(audience));
                stack.Children.Add(Label("O grupo pode mudar. Confira antes de enviar.",14,Muted,wrap:true));
                stack.Children.Add(Label(block,16,wrap:true));
                var status=Label("",15,Muted,wrap:true);
                status.Name="ExcerptStatus";
                stack.Children.Add(status);
                if(original.Contains(block,StringComparison.Ordinal)) { status.Text="Já está no rascunho."; return; }
                if(!_state.FitsWith(next)) { status.Text="O texto excede o limite do rascunho."; return; }
                var add=ActionButton("CopyExcerpt","Copiar sem enviar",true);
                add.HorizontalAlignment=HorizontalAlignment.Stretch;
                stack.Children.Add(add);
                add.Click+=async (_,_)=>{
                    if(!Current() || !add.IsEnabled) return;
                    add.IsEnabled=false;
                    try
                    {
                        var fresh=await ReadAudienceAsync(_close.Token);
                        if(!Current()) return;
                        if(fresh!=audience)
                        {
                            stack.Children.Clear();
                            stack.Children.Add(Destination(fresh));
                            status.Text="Os participantes ou o título mudaram. Nada foi copiado.";
                            stack.Children.Add(status);
                            var again=ActionButton("ChooseAgain","Escolher novamente",true);
                            again.Click+=async (_,_)=>{ if(Current()) { ClosePreview(); await ChooseSourceAsync(); } };
                            stack.Children.Add(again);
                            return;
                        }
                        IncludeAudience(fresh);
                        ClosePreview();
                        _draft.Text=next;
                        _state.Insertion=new(source,original.Length,next.Length);
                        _draft.CaretIndex=next.Length;
                        Flush();
                        ControlsState();
                        _draft.Focus();
                    }
                    catch(RoomUnavailable) { if(Current()) await _host.LeaveDeniedRoomAsync(this,_room); }
                    catch(Exception ex) when(MainView.Denied(ex)) { if(!_disposed) await _host.ExitAsync(false); }
                    catch(Exception ex) when(ex is not OutOfMemoryException)
                    {
                        if(Current()) status.Text="Não foi possível conferir o destino. Tente novamente.";
                    }
                    finally { add.IsEnabled=true; }
                };
            };
        }
    }
}
