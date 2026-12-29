using Institution.Core;
using Institution.Core.Application;
using Mai.Client;

namespace Mai.Local;

// Disposable host only. Uses the same ledger projection as the proposed receipt port.
// The account binding and admitted policy come from the host, never from a chat.
internal sealed class LocalReplies(Platform host,Actor actor,MessagesBinding account,
    MessageWorkerProfile policy,Func<bool> current) : IFinalReplies
{
    public bool Supports(QueueTarget target) =>
        target.Binding==account && actor.Kind=="human" && !actor.IsOwner &&
        actor.PrincipalId==account.PrincipalId && account.PrincipalId==policy.Participant &&
        target.Room==policy.Conversation && target.Agent==policy.Agent;

    public Task<FinalReceipt?> LocateAsync(QueueTarget target,CancellationToken token) =>
        Task.Run(()=>
        {
            try
            {
                var row=host.ReadOwnFinal(actor,policy,target.Room,target.Message,target.Execution,target.Agent,_=>{
                    if(!Supports(target) || !current() || policy.Expires<=host.Clock.Now)
                        throw new UnauthorizedAccessException();
                },token);
                return row==null?null:new FinalReceipt(target,row.Message,row.Sequence,row.PromptHash,row.ReplyHash);
            }
            catch(Exception e) when(e is UnauthorizedAccessException or DomainException)
            { throw new HttpRequestException("Reply unavailable",null,System.Net.HttpStatusCode.Forbidden); }
        },token);
}
