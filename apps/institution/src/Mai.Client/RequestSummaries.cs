using System.Net;
using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

public sealed partial class MainView
{
    // Only on opening the requests filter, then by explicit page. Never add a
    // transcript download to login, a background poll or a keystroke.
    private CancellationTokenSource? _readingSummaries;
    private bool _summariesFailed;
    private IEnumerable<Request> MissingTitles() => _requests
        .Where(r=>_inbox!.Drafts.Snippet(r.Anchor.Message)==null)
        .DistinctBy(r=>r.Anchor.Message);

    private void StopSummaries()
    {
        var active=_readingSummaries;
        _readingSummaries=null;
        _summariesFailed=false;
        active?.Cancel();
    }

    private void SummariesFooter()
    {
        if (!MissingTitles().Any()) return;
        if (_readingSummaries!=null)
        {
            var loading=Label("Lendo pedidos…",14,Muted);
            loading.Margin=new(20,10);
            _rows.Children.Add(loading);
            return;
        }
        var more=ActionButton("MoreSummaries",_summariesFailed ? "Tentar ler os pedidos de novo" : "Ler mais resumos");
        more.HorizontalAlignment=HorizontalAlignment.Center;
        more.Click+=async (_,_)=>await ReadSummariesAsync();
        _rows.Children.Add(more);
    }

    private async Task ReadSummariesAsync()
    {
        if (!_ordersOnly || !InForeground || Content!=_home || _readingSummaries!=null || _inbox is not {} inbox) return;
        var page=MissingTitles().Take(4).ToArray();
        if (page.Length==0) return;
        using var active=CancellationTokenSource.CreateLinkedTokenSource(_end.Token,inbox.Ended);
        _readingSummaries=active;
        var token=active.Token;
        _summariesFailed=false;
        Render();
        try
        {
            var titles=new List<(Request Order,string Text)>();
            foreach (var r in page)
            {
                token.ThrowIfCancellationRequested();
                if (!_requests.Contains(r)) continue;
                var a=r.Anchor;
                if (a.Room!=r.Entry.Id || a.Sequence<1) throw new InvalidDataException();
                var result=await inbox.Open(r.Entry).ReadAsync(Direction.Newer,a.Sequence-1,token,1);
                if (result.Lines is not [{Mine:true} line] || line.Id!=a.Message || line.Sequence!=a.Sequence)
                    throw new InvalidDataException();
                titles.Add((r,SharedConversation.Excerpt(line.Body)));
            }
            // Check the grant again once for the entire batch. An old local
            // pointer or a message belonging to a peer is never sufficient.
            var live=await CurrentAsync(inbox,_entries,token);
            token.ThrowIfCancellationRequested();
            if (!_requests.SequenceEqual(live))
            {
                _requests=live;
                return;
            }
            foreach(var item in titles)
                inbox.Drafts.Remember(item.Order.Anchor,item.Text);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (token.IsCancellationRequested) return;
            if (Denied(ex) || ex is HttpRequestException { StatusCode:HttpStatusCode.NotFound })
                await ExitAsync(false);
            else _summariesFailed=true;
        }
        finally
        {
            if (ReferenceEquals(_readingSummaries,active))
            {
                _readingSummaries=null;
                if (_ordersOnly && !_disposed && Content==_home) Render();
            }
        }
    }
}
