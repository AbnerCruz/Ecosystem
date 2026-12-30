using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    // v1 exposes the room id and display labels, not a membership revision.
    // This is a UI change detector only. The service still authorizes delivery.
    private static string AudienceOf(MessagesInbox.Entry room) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(room)));

    private async Task<MessagesInbox.Entry> ReadAudienceAsync(CancellationToken token)
    {
        var rooms=await _inbox.ListAsync(token);
        token.ThrowIfCancellationRequested();
        var room=rooms.SingleOrDefault(r=>r.Id==_room) ?? throw new RoomUnavailable();
        if (_destination!=room)
        {
            _destination=room;
            UpdateRoomLabels(room);
        }
        return room;
    }

    private static StackPanel Destination(MessagesInbox.Entry room,bool stale=false)
    {
        var title=Label(room.Title,17,bold:true,wrap:true);
        title.Name="Destination";
        var names=Label(room.Participants,14,Muted,wrap:true);
        names.Name="Recipients";
        var container=new StackPanel { Spacing=4,Children={title,names} };
        if(stale) container.Children.Add(Label("Última lista conhecida. A Mai vai conferir antes de enviar.",14,Muted,wrap:true));
        return container;
    }

    // Adding another excerpt cannot confirm a different audience for the first.
    // A mixed or unknown destination requires explicit review, even after restart.
    private void IncludeAudience(MessagesInbox.Entry room)
    {
        var stamp=AudienceOf(room);
        if (_state.Audience==null && _state.Quote==null && _state.Pdf==null)
            _state.Audience=stamp;
        else if (_state.Audience!=stamp)
            _state.Audience=string.Empty;
    }

    private async Task<bool> CheckAudienceAsync(CancellationToken token)
    {
        if (_state.Audience==null && _state.Pdf==null && _state.Quote==null) return true;
        var current=await ReadAudienceAsync(token);
        if (!_host.InForeground || !_chat.IsVisible) return false;
        var stamp=AudienceOf(current);
        var quote=_state.Quote;
        var legacy=quote!=null && _state.Pending!=null;
        if (quote==null && _state.Audience==stamp) return true;

        var back=Icon("CloseAudience","Voltar sem confirmar",BackPath);
        back.Click+=(_,_)=>ClosePreview();
        var action=ActionButton("ConfirmAudience",legacy ? "Encerrar tentativa sem reenviar" :
            quote!=null ? "Retirar citação e voltar" : "Confirmar e voltar ao rascunho",true);
        action.HorizontalAlignment=HorizontalAlignment.Stretch;
        var head=Row("Auto,*",back,Label("Confira o destino",20,bold:true));
        head.Margin=new(6,10);
        var content=new StackPanel {Margin=new(18,8),Spacing=16,Children={
            Label(legacy ? "O envio anterior pode ter chegado. Confira o histórico. Encerrar retira a citação e mantém o texto no rascunho." :
                quote!=null ? "A citação é só para o rascunho. Retire-a antes de enviar sua resposta." :
                "Confira os participantes antes de continuar.",16,wrap:true),
            Destination(current),Label("Nomes iguais podem ser de pessoas diferentes. O grupo pode mudar até o envio.",14,Muted,wrap:true),action}};
        action.Click+=(_,_)=>{
            if (_disposed || !_host.InForeground || !_preview.IsVisible || _sending || _destination!=current || _state.Quote!=quote) return;
            var pending=_state.Pending;
            var prior=_state.Audience;
            if (legacy) _state.Pending=null;
            _state.Quote=null;
            // Removing a local reference never consents to a changed audience.
            _state.Audience=quote==null ? stamp : prior??string.Empty;
            ClosePreview();
            if (!Flush())
            {
                _state.Pending=pending;
                _state.Quote=quote;
                _state.Audience=prior;
            }
            else
            {
                if (quote!=null) ClearHighlight();
                Notice();
            }
            ControlsState();
        };
        _preview.Children.Add(Column("Auto,*",head,new ScrollViewer {Content=content}));
        _chat.IsVisible=false;
        _preview.IsVisible=true;
        back.Focus();
        return false; // Confirmation saves the choice. Only a new tap may send.
    }
}
