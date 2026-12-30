using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

// Optional host capability. v1 doesn't expose the final-send receipt. Neither
// a message reference, free text, sender name nor correlation id is a receipt.
internal sealed record FinalReceipt(QueueTarget Target,string Message,long Sequence,
    string PromptHash,string ReplyHash)
{
    internal static string Hash(string body)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
}

internal interface IFinalReplies
{
    bool Supports(QueueTarget target);
    Task<FinalReceipt?> LocateAsync(QueueTarget target,CancellationToken token);
}

// Only the reviewed host may resolve an independently authorized receipt source.
// The factory returns the current session, never a login or an HTTP credential.
internal sealed record FinalReplySession(MessagesBinding Account,IFinalReplies Source,CancellationToken Revoked);
internal delegate FinalReplySession? FinalReplyFactory(MessagesBinding account,CancellationToken ended);

public sealed partial class MainView
{
    internal FinalReplyFactory? FinalReplies {get;init;}
}

internal sealed partial class ThreadView
{
    // A verified jump annotates only the currently rendered row. The excerpt
    // never enters drafts, search indexes or the next refresh of this thread.
    private TextBlock? _jumpContext;

    private void ClearJumpContext()
    {
        if (_jumpContext?.Parent is StackPanel panel)
        {
            if (FileAction(panel) is {} open) AutomationProperties.SetName(open,"Ver documento");
            panel.Children.Remove(_jumpContext);
        }
        _jumpContext=null;
    }

    private static Button? FileAction(StackPanel panel) =>
        panel.Children.OfType<Button>().FirstOrDefault(b=>b.Name=="OpenDocument");

    private void LocateAnswer(StackPanel actions,Lookup query,Line reply)
    {
        var locate=ActionButton("LocateAnswer","Ver na conversa");
        locate.HorizontalAlignment=HorizontalAlignment.Stretch;
        locate.Margin=new(18,8,18,16);
        locate.Click+=async (_,_)=>{
            if (_disposed || !_host.InForeground || !Selected(query) || !_reader.IsVisible ||
                _readingFile!=null || _verifyOpen is not {} verify) return;
            locate.IsEnabled=false;
            Page? window=null;
            Dictionary<string,FileLink>? links=null;
            // A result may be months beyond the current history window. Fetch
            // one bounded window without acknowledging intermediate pages.
            await CheckDocumentAsync(async ct=>{
                await _reading.WaitAsync(ct);
                if (!_lines.Contains(reply))
                {
                    window=await _state.ReadAsync(Direction.Newer,Math.Max(0,reply.Sequence-4),ct);
                    if (!window.Lines.Contains(reply)) return false;
                    links=await ReadLinksAsync(window.Lines,ct);
                }
                return await verify(ct);
            });
            if (_disposed || !_host.InForeground || _verifyOpen!=verify || !Selected(query)) return;
            CloseDocument();
            CloseDetails();
            if (window!=null)
            {
                _lines.Clear();
                _lines.AddRange(window.Lines);
                _state.Last=_lines[^1];
                _tasks.Clear();
                _links=links!;
                _more=_lines[0].Sequence>1;
                _newer.IsVisible=_pendingRead=window.More;
                _boundary=0;
                _host.Arm(true);
            }
            if (_find.IsVisible) CloseSearch(reply.Id);
            else
            {
                _highlight=null;
                _selected=reply.Id;
                Draw();
                Place(reply.Id,true);
            }
            if (_byMessage.TryGetValue(reply.Id,out var bubble) && bubble.Child is StackPanel panel)
            {
                var hint=Label("Em resposta a “"+SharedConversation.Excerpt(query.Prompt.Body)+"”",13,Muted,wrap:true);
                hint.Name="ReplyContext";
                AutomationProperties.SetLiveSetting(hint,AutomationLiveSetting.Polite);
                panel.Children.Insert(1,hint);
                _jumpContext=hint;
                if (FileAction(panel) is {} open)
                {
                    AutomationProperties.SetName(open,"Ver documento. "+hint.Text);
                    open.Focus();
                }
                else if (_replies.FirstOrDefault(x=>x.Line==reply).Button is {} cite) cite.Focus();
            }
        };
        actions.Children.Add(locate);
    }

    private CancellationTokenRegistration _answerEnd;
    private sealed record Answer(FinalReceipt Receipt,Line Reply,CancellationToken Revoked);

    private FinalReplySession? ReplySession(QueueTarget target)
    {
        if(_inbox.Ended.IsCancellationRequested || !_inbox.CanReadWork ||
            target.Binding!=_inbox.BoundAccount || !_inbox.Entries.Any(e=>e.Id==target.Room)) return null;
        var session=_host.FinalReplies?.Invoke(target.Binding,_inbox.Ended);
        return session!=null && session.Account==target.Binding && session.Revoked.CanBeCanceled &&
            !session.Revoked.IsCancellationRequested && session.Source.Supports(target) ? session : null;
    }

    private async Task<FinalReceipt?> LocateReceipt(QueueTarget target,CancellationToken token,
        FinalReplySession expected)
    {
        try
        {
            var session=ReplySession(target);
            if(session!=expected || session==null) throw new UnauthorizedAccessException();
            using var life=CancellationTokenSource.CreateLinkedTokenSource(token,_inbox.Ended,session.Revoked);
            life.CancelAfter(TimeSpan.FromSeconds(10));
            var found=await session.Source.LocateAsync(target,life.Token).WaitAsync(life.Token);
            if(session.Revoked.IsCancellationRequested || ReplySession(target)!=session)
                throw new UnauthorizedAccessException();
            return found;
        }
        catch(Exception e) when(e is UnauthorizedAccessException or HttpRequestException {StatusCode:HttpStatusCode.Unauthorized})
        {
            // Loss of receipt authority does not revoke the independent chat session.
            throw new HttpRequestException("Receipt unavailable",null,HttpStatusCode.Forbidden);
        }
    }
    private QueueTarget Address(Line prompt,MessagesInbox.Work run) =>
        new(_inbox.BoundAccount,_room,prompt.Id,run.ExecutionId,run.AgentId);

    private Task<Answer?> ReadFinalAsync(Lookup query,CancellationToken token) =>
        ReadFinalAsync(query.Prompt,Address(query.Prompt,query.Work),()=>RequireCurrentAsync(query,token),token);

    private async Task<Answer?> ReadFinalAsync(Line prompt,QueueTarget target,Func<Task> revalidate,CancellationToken token)
    {
        if(!prompt.Mine || target.Message!=prompt.Id || target.Room!=_room || target.Binding!=_inbox.BoundAccount)
            throw new UnauthorizedAccessException();
        FinalReplySession? session;
        try { session=ReplySession(target); }
        catch(Exception e) when(e is not OutOfMemoryException) { throw new HttpRequestException("Receipt unavailable",e); }
        if(session==null) throw new HttpRequestException("Receipt unavailable",null,HttpStatusCode.Forbidden);
        var receipt=await LocateReceipt(target,token,session);
        if (receipt==null) return null;
        if (receipt.Target!=target || receipt.Sequence<=prompt.Sequence || receipt.Sequence>=int.MaxValue ||
            receipt.PromptHash!=FinalReceipt.Hash(prompt.Body)) throw new InvalidDataException();

        // Read only the exact row through the normal participant channel. Recheck
        // both grants and the host receipt after the potentially slow transfer.
        var page=await _state.ReadAsync(Direction.Newer,receipt.Sequence-1,token,1);
        if (page.Lines is not [{Agent:true, Mine:false, Plain:true} reply] ||
            reply.Id!=receipt.Message || reply.Sender!=target.Agent || reply.Sequence!=receipt.Sequence ||
            FinalReceipt.Hash(reply.Body)!=receipt.ReplyHash) throw new InvalidDataException();
        await revalidate();
        if (await LocateReceipt(target,token,session)!=receipt)
            throw new HttpRequestException("Receipt withdrawn",null,HttpStatusCode.Forbidden);
        token.ThrowIfCancellationRequested();
        return new(receipt,reply,session.Revoked);
    }
}
