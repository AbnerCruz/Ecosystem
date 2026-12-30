using Institution.Core;
using Institution.Core.Application;
using Mai.Client;

internal sealed partial class Fixture
{
    private readonly CancellationTokenSource historyEnd=new();
    internal void EndHistory()=>historyEnd.Cancel();
    internal int Lookups;
    internal PastWorkPort HistoryPort()
    {
        var room=requestRoom!;
        return new(Bound(me,"fixture"),room,historyEnd.Token,(anchor,token)=>Task.Run(()=>{
            Lookups++;
            var page=db.ReadOwnWorkV1(me,receiptWorker!,anchor.Room,x=>Check(x.Actor==me && !Revoked,"current"),
                token,exact:(anchor.Message,anchor.Sequence));
            return page.Items.SingleOrDefault() is {} row ? new PastStatus(anchor,row.State,new(Bound(me,"fixture"),room,row.Message,row.Execution,receiptWorker!.Agent)) : null;
        },token));
    }

    internal void MoveWorkWindow()
    {
        for(int i=1;i<=101;i++)
            db.ExecuteMessages(me,"messages.send",new(){["conversation_id"]=requestRoom,["body"]="Outra consulta "+i},
                Guid.NewGuid().ToString("N"),x=>Check(x.Actor==me && !Revoked,"participant"));
    }

    internal void HistoryWindow(string original)
    {
        var room=requestRoom!;
        var worker=receiptWorker!;
        var first=SentWork(original);
        var ids=new List<string>{first.Message};
        void Validate(Ctx x)=>Check(x.Actor==me && !Revoked,"current participant");
        string Send(string text)=>db.ExecuteMessages(me,"messages.send",new(){["conversation_id"]=room,["body"]=text},
            Guid.NewGuid().ToString("N"),Validate)!["id"]!.ToString();
        for(int i=0;i<106;i++)
        {
            if(i==6)
                for(int n=0;n<100;n++) db.Execute(peer,"messages.send",new(){
                    ["conversation_id"]=room,["body"]="Nota de participante "+n});
            ids.Add(Send("Consulta "+i));
        }
        var recent=db.ExecuteMessages(me,"executions.list",new(){["limit"]=100},null,Validate,true)!.AsArray();
        Check(recent.Count==100 && !recent.Any(r=>r!["id"]!.ToString()==first.Run),"outside recent window");
        var reads=0;
        string? inserted=null;
        var page=db.ReadOwnWorkV1(me,worker,room,x=>{
            Validate(x);
            // Commit in another connection while the first read transaction is open.
            if(++reads==2) inserted=Task.Run(()=>Send("Nova entrada")).GetAwaiter().GetResult();
        },default);
        Check(inserted!=null && page.Items.Length==100 && page.Next!=null,"bounded snapshot");
        var gap=db.ReadOwnWorkV1(me,worker,room,Validate,default,page.Next);
        Check(gap.Items.Length==0 && gap.Next!=null,"empty bounded window still has a cursor");
        var next=db.ReadOwnWorkV1(me,worker,room,Validate,default,gap.Next);
        var rows=page.Items.Concat(next.Items).ToArray();
        Check(next.Next==null && rows.Select(r=>r.Message).SequenceEqual(ids.AsEnumerable().Reverse()) &&
            rows.Select(r=>r.Execution).Distinct().Count()==ids.Count,"stable order without gaps or duplicates");
        Check(db.ReadOwnWorkV1(me,worker,room,Validate,default).Items.First().Message==inserted,"refresh only");
        var exact=(first.Message,first.Sequence);
        var oldest=db.ReadOwnWorkV1(me,worker,room,Validate,default,exact:exact);
        Check(oldest.Next==null && oldest.Items.Single()==rows.Last() && rows.Last().Execution==first.Run,"exact receipt");
        Check(db.ReadOwnWorkV1(me,worker,room,Validate,default,exact:(first.Message,first.Sequence+1)).Items.Length==0,
            "no neighboring message");
        DenyHistory(()=>db.ReadOwnWorkV1(me,worker,chat,Validate,default,page.Next));
        DenyHistory(()=>db.ReadOwnWorkV1(peer,worker,room,Validate,default,exact:exact));
        DenyHistory(()=>db.ReadOwnWorkV1(me,worker,room,Validate,default,page.Next,exact));
        Check(Queued==108 && Lookups==0,"no implicit lookup or execution");
    }

    private static void DenyHistory(Action access)
    {
        try { access(); throw new Exception("unauthorized history"); }
        catch(UnauthorizedAccessException) {}
    }

    internal void RevokeHistory()
    {
        var checks=0;
        DenyHistory(()=>db.ReadOwnWorkV1(me,receiptWorker!,requestRoom!,_=>{
            if(++checks==2) WithdrawWork();
        },default));
        Check(checks>=3,"new snapshot after grant change");
    }
}
