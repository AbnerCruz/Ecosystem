using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed record Bookmark(string Room,string Message,long Sequence,string At);
internal sealed record Request(MessagesInbox.Entry Entry,Bookmark Anchor,MessagesInbox.Work Run)
{
    internal string? Update { get; }=Fingerprint(Entry.Id,Anchor.Message,Run);
    internal static string? Fingerprint(string room,string message,MessagesInbox.Work work) =>
        work.State is "waiting" or "paused" or "completed" or "succeeded" or "cancelled" or "failed"
            ? Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new[]{room,message,work.AgentId,work.ExecutionId,work.State}))) : null;

    internal static bool Active(string state) => state is "queued" or "acquired" or "running" or "waiting" or "paused";
    internal static string Status(string state) => state switch
    {
        "paused"=>"Pausado", "queued"=>"Na fila", "acquired"=>"Em preparação", "running"=>"Em execução", "waiting"=>"Aguardando",
        "cancelled"=>"Cancelado", "completed" or "succeeded"=>"Processamento concluído", "failed"=>"Falhou", _=>"Estado indisponível"
    };
}

public sealed partial class MainView
{
    private readonly Button _all=ActionButton("All","Todas");
    private readonly Button _orders=ActionButton("Orders","Pedidos");
    private readonly Button _unsent=ActionButton("Drafts","Rascunhos");
    private readonly WrapPanel _filters=new() { Orientation=Orientation.Horizontal,Margin=new(10,0,10,4),IsVisible=false };
    private bool _draftsOnly;
    private bool _ordersOnly;
    private Request[] _requests=[];

    private void SelectOrders(bool orders,bool drafts=false)
    {
        StopSummaries();
        _draftsOnly=drafts;
        _ordersOnly=orders;
        _search.Text="";
        _search.PlaceholderText=orders ? "Buscar nos pedidos" : "Buscar conversas e pessoas";
        AutomationProperties.SetName(_search,_search.PlaceholderText);
        _list.ScrollToHome();
        Render();
        if (orders) _=ReadSummariesAsync();
    }

    private void ShowFilters()
    {
        if (_inbox==null) return;
        _orders.IsVisible=_ordersOnly || _inbox.CanReadWork && _entries.Count>0;
        _unsent.IsVisible=_draftsOnly || _entries.Any(room=>_inbox.Open(room).HasDraft);
        _filters.IsVisible=_orders.IsVisible || _unsent.IsVisible;
        _unsent.Background=_draftsOnly ? Tint : Brushes.Transparent;
        AutomationProperties.SetName(_unsent,"Rascunhos"+(_draftsOnly ? ", selecionado":""));
        var count=_requests.Count(r=>Request.Active(r.Run.State));
        var updates=_requests.Count(_inbox.Drafts.Unseen);
        var caption=count==0 ? "Pedidos" : $"Pedidos · {count}";
        _orders.Content=updates==0 ? caption : Row("Auto,Auto",Label(caption,14,Accent,true),
            new Border { Name="OrderUpdates",Width=8,Height=8,CornerRadius=new(4),Background=Accent,
                VerticalAlignment=VerticalAlignment.Center });
        _orders.Background=_ordersOnly ? Tint : Brushes.Transparent;
        _all.Background=_ordersOnly || _draftsOnly ? Brushes.Transparent : Tint;
        AutomationProperties.SetName(_orders,"Pedidos"+(count>0 ? $", {count} em aberto" : "")+(updates switch
            {0=>"",1=>", uma atualização não vista",_=>$", {updates} atualizações não vistas"})+(_ordersOnly ? ", selecionado":""));
        AutomationProperties.SetName(_all,"Todas as conversas"+(_ordersOnly || _draftsOnly ? "":", selecionado"));
    }

    // The service returns recent, currently authorized executions by trigger id.
    // Join only to known own messages from current conversations, never fetch
    // every room or infer the conversation from an agent/display name.
    private static async Task<Request[]> CurrentAsync(MessagesInbox inbox,
        IReadOnlyList<MessagesInbox.Entry> entries,CancellationToken ct)
    {
        var anchors=inbox.Drafts.Bookmarks;
        if (!inbox.CanReadWork || anchors.Length==0) return [];
        var live=await inbox.RecentWorkAsync(ct);
        if (live==null) return [];
        var rooms=entries.ToDictionary(e=>e.Id);
        return anchors.Where(a=>rooms.ContainsKey(a.Room) && live.ContainsKey(a.Message))
            .SelectMany(a=>live[a.Message].Select(w=>new Request(rooms[a.Room],a,w)))
            .OrderByDescending(r=>Request.Active(r.Run.State)).ThenByDescending(r=>r.Anchor.At,StringComparer.Ordinal)
            .ToArray();
    }

    private void RenderOrders()
    {
        var drafts=_inbox!.Drafts;
        foreach (var r in _requests.OrderByDescending(drafts.Unseen))
        {
            var unseen=drafts.Unseen(r);
            var status=Request.Status(r.Run.State);
            var name=r.Run.Agent;
            var label=name+" · "+status;
            var summary=_inbox!.Drafts.Snippet(r.Anchor.Message) ?? $"Pedido na mensagem {r.Anchor.Sequence}";
            var when=When(r.Anchor.At);
            if (!Matches(label+" "+r.Entry.Title+" "+summary,_search.Text ?? "")) continue;
            var card=ActionButton("Order",summary+". "+r.Entry.Title+". "+label+". "+(unseen ? "Atualização não vista. " : "")+when+". Ver na conversa");
            card.HorizontalAlignment=HorizontalAlignment.Stretch;
            card.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            card.Padding=new(18,14);
            var tone=r.Run.State=="failed" ? Error : Request.Active(r.Run.State) ? Accent : Muted;
            var prompt=Label(summary,16,bold:true,wrap:true);
            prompt.MaxLines=2;
            prompt.TextTrimming=TextTrimming.CharacterEllipsis;
            var state=Label(label,14,tone,true);
            var tag=Label("Novo",13,Accent,true);
            tag.Name="UnseenOrder";
            card.Content=new StackPanel { Spacing=5,Children={
                prompt,Row("*,Auto",Label(r.Entry.Title,14,Muted),Label(when,13,Muted)),
                unseen ? Row("*,Auto",state,tag) : state}};
            card.Click+=(_,_)=>OpenRoom(r.Entry,r);
            _rows.Children.Add(card);
        }
        if (_rows.Children.Count==0)
        {
            var discover=_requests.Length==0 && _inbox.CanReadWork && drafts.Bookmarks.Length==0;
            var empty=Label(discover ? "Toque em Todas e abra a conversa do pedido para conferir o andamento." :
                _requests.Length==0 ? "Não foi possível confirmar pedidos recentes neste aparelho." : "Nenhum resultado.",16,Muted,wrap:true);
            empty.Name=discover?"DiscoverRequests":"RequestStatus";
            empty.Margin=new(20,30);
            _rows.Children.Add(empty);
        }
        SummariesFooter();
    }

    private void OpenRoom(MessagesInbox.Entry entry,Request? request=null)
    {
        if (_inbox==null || _disposed || Content!=_home || !_entries.Contains(entry)) return;
        StopSummaries();
        _timer.Stop();
        _generation++;
        _thread=new ThreadView(this,_inbox,entry,request);
        Content=_thread;
    }
}
