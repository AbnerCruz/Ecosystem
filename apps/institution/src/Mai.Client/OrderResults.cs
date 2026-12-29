using System.Net;
using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class ThreadView
{
    // A completed execution need not have sent an attachment. No probing on
    // render or poll. Searching uses a separate cursor, never the read marker.
    private sealed record Lookup(Line Prompt,MessagesInbox.Work Work,bool Text,long Before=0);
    private sealed record Found(Document? Document,Lookup? Next=null,Answer? Final=null,Line? Source=null);

    private void ResultAction(StackPanel actions,Line prompt,MessagesInbox.Work work)
    {
        if (!_inbox.CanReadWork || !prompt.Mine || work.State!="completed") return;
        bool text;
        try { text=ReplySession(Address(prompt,work))!=null; }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            var retry=ActionButton("RetryReceipts","Consultar resposta novamente");
            retry.Click+=(_,_)=>{ if(!_disposed && _host.InForeground && _details.IsVisible) RenderDetails(); };
            actions.Children.Add(retry);
            text=false;
        }
        if (!text && !_inbox.MentionsArtifacts) return;
        var find=ActionButton("FindResult",text ? "Buscar resposta" : "Buscar documento",true);
        find.HorizontalAlignment=HorizontalAlignment.Stretch;
        find.Click+=async (_,_)=>await LookUpAsync(new(prompt,work,text));
        actions.Children.Add(find);
    }

    private bool Selected(Lookup query)=>(_details.IsVisible || _reader.IsVisible) && _focus is {} focus &&
        focus.Line==query.Prompt && focus.Execution==query.Work.ExecutionId && focus.Agent==query.Work.AgentId &&
        _tasks.TryGetValue(query.Prompt.Id,out var tasks) && tasks.Contains(query.Work);

    private async Task LookUpAsync(Lookup query)
    {
        if (_disposed || _sending || !_host.InForeground || !Selected(query)) return;
        if (_reader.IsVisible) CloseDocument();
        await ShowReaderAsync(query.Work.Agent,query,ct=>FindResultAsync(query,ct));
    }

    private async Task RequireCurrentAsync(Lookup query,CancellationToken ct)
    {
        var live=await _inbox.RecentWorkAsync(ct);
        if (live==null || !live.TryGetValue(query.Prompt.Id,out var jobs) || !jobs.Contains(query.Work))
            throw new HttpRequestException("work unavailable",null,HttpStatusCode.Forbidden);
    }

    private async Task<Found> FindResultAsync(Lookup query,CancellationToken ct)
    {
        var (prompt,work,text,before)=query;
        await RequireCurrentAsync(query,ct);
        var origin=await _state.ReadAsync(Direction.Newer,prompt.Sequence-1,ct,1);
        if (origin.Lines is not [var original] || !original.Mine || original.Id!=prompt.Id ||
            original.Body!=prompt.Body || original.Sender!=prompt.Sender) throw new InvalidDataException();
        if (!origin.More) return new(null);
        if (text && before==0 && await ReadFinalAsync(query,ct) is {} answer)
            return new(null,Final:answer);
        if (!_inbox.MentionsArtifacts) return new(null);

        var page=await _state.ReadAsync(before==0 ? Direction.Latest : Direction.Older,before,ct);
        if (page.Lines.Count==0) throw new InvalidDataException();
        var candidates=0;
        long edge=0;
        foreach (var reply in page.Lines.AsEnumerable().Reverse())
        {
            ct.ThrowIfCancellationRequested();
            if (reply.Sequence<=prompt.Sequence) return new(null);
            if (reply.Document is {} file && reply.Sender==work.AgentId)
            {
                // v1 exposes execution provenance only on the protected file.
                // Read at most three matching-agent candidates per gesture.
                if (++candidates>3) return new(null,query with {Before=edge});
                var document=await _inbox.ReadDocumentAsync(file,new Dictionary<string,string>
                    { [prompt.Id]=prompt.Body },ct,(prompt.Id,work.ExecutionId,work.AgentId));
                if (document!=null) return new(document,Source:reply);
            }
            edge=reply.Sequence;
        }
        return new(null,page.More && edge>prompt.Sequence+1 ? query with {Before=edge} : null);
    }

    private void SearchAction(StackPanel panel,Lookup query,bool next)
    {
        var button=ActionButton(next ? "MoreResults" : "RetryResult",next ? "Buscar nas anteriores" : "Tentar novamente",true);
        button.HorizontalAlignment=HorizontalAlignment.Stretch;
        button.Margin=new(18,8,18,16);
        button.Click+=async (_,_)=>await LookUpAsync(query);
        panel.Children.Add(button);
    }
}
