using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Client;

namespace Mai.Local;

// Only the disposable host compiles this adapter. Binding and grants are provided
// independently by that host. Bytes and message share one transaction. The
// ordinary participant API transmits no binary data or private filesystem paths.
internal sealed class LocalFiles : IConversationFiles
{
    private readonly Platform host;
    private readonly Actor actor;
    private readonly string room;
    private readonly Func<MessagesBinding,bool> current;
    internal LocalFiles(Platform host,Actor actor,string room,Func<MessagesBinding,bool> current)
    {
        this.host=host;
        this.actor=actor;
        this.room=room;
        this.current=current;
        host.Db.Write((c,tx)=>Db.Exec(c,tx,"""
            CREATE TABLE IF NOT EXISTS mai_local_files(
                owner TEXT NOT NULL,request TEXT NOT NULL,room TEXT NOT NULL,name TEXT NOT NULL,
                hash TEXT NOT NULL,bytes BLOB NOT NULL, PRIMARY KEY(owner,request));
            CREATE TABLE IF NOT EXISTS mai_file_audience(
                owner TEXT NOT NULL,request TEXT NOT NULL,revision TEXT NOT NULL,members TEXT NOT NULL,
                PRIMARY KEY(owner,request),FOREIGN KEY(owner,request) REFERENCES mai_local_files(owner,request) ON DELETE CASCADE);
            """));
    }
    public bool Supports(MessagesBinding b,string chat)=>!actor.IsOwner && actor.Kind=="human" &&
        actor.PrincipalId==b.PrincipalId && room==chat && current(b);

    private void Require(Ctx x,MessagesBinding b,string chat)
    {
        if(!Supports(b,chat) || Db.Scalar(x.C,x.Tx,"""
            SELECT 1 FROM participants p WHERE p.conversation_id=$r AND p.principal_id=$p AND
            NOT EXISTS (SELECT 1 FROM participants a JOIN agents g ON a.principal_id=g.id WHERE a.conversation_id=$r)
            """,("$r",room),("$p",actor.PrincipalId))==null) throw new UnauthorizedAccessException();
        Authz.EnsureActive(x.C,x.Tx,actor);
    }

    // Local proposal v2. Stable IDs never leave the adapter. Labels and revision
    // are read from the same snapshot, including for namesakes.
    private (FileAudience View,string Members) Audience(Ctx x,MessagesBinding b,string chat)
    {
        Require(x,b,chat);
        var rows=Db.Rows(x.C,x.Tx,"""
            SELECT p.id,p.name FROM participants r JOIN principals p ON r.principal_id=p.id
            WHERE r.conversation_id=$r ORDER BY p.id
            """,("$r",room));
        var members=System.Text.Json.JsonSerializer.Serialize(rows.Select(r=>r["id"]));
        var revision=Ids.Sha256(System.Text.Json.JsonSerializer.Serialize(new {room,actor.PrincipalId,rows}));
        return (new(revision,string.Join(", ",rows.Select(r=>r["name"]))),members);
    }

    public Task<FileAudience> AudienceAsync(MessagesBinding b,string chat,CancellationToken ct)=>Task.Run(()=>
        host.Db.Write((c,t)=>Audience(new Ctx(host,actor,c,t),b,chat).View),ct);

    public Task<JsonNode> SendAsync(MessagesBinding b,string chat,string body,PdfPart pdf,string key,CancellationToken ct)
    {
        return Task.Run(()=>{
            if (!Guid.TryParseExact(key,"N",out _) || !pdf.Valid()) throw new InvalidDataException();
            pdf=pdf with { Bytes=pdf.Bytes.ToArray() };
            if (!pdf.Valid()) throw new InvalidDataException();
            var intent="mai-pdf:"+key; // preserve the existing idempotency namespace
            var receipt=host.ExecuteMessages(actor,"messages.send",new(){["conversation_id"]=chat,["body"]=body},intent,x=>{
                ct.ThrowIfCancellationRequested();
                Require(x,b,chat);
                if(x.Tx==null) throw new InvalidOperationException();
                var prior=Db.Row(x.C,x.Tx,"SELECT room,name,hash FROM mai_local_files WHERE owner=$p AND request=$k",
                    ("$p",actor.PrincipalId),("$k",intent));
                if(prior==null)
                {
                    if(Db.Scalar(x.C,x.Tx,"SELECT 1 FROM idempotency WHERE principal_id=$p AND key=$k",
                        ("$p",actor.PrincipalId),("$k",intent))!=null) throw new InvalidDataException();
                    // A legacy draft may only recover an existing receipt.
                    if(pdf.Revision==null) throw new AudienceChanged();
                    var snapshot=Audience(x,b,chat);
                    if(snapshot.View.Revision!=pdf.Revision) throw new AudienceChanged();
                    Db.Exec(x.C,x.Tx,"INSERT INTO mai_local_files VALUES ($p,$k,$r,$n,$h,$b)",
                        ("$p",actor.PrincipalId),("$k",intent),("$r",room),("$n",pdf.Name),("$h",pdf.Hash),("$b",pdf.Bytes));
                    Db.Exec(x.C,x.Tx,"INSERT INTO mai_file_audience VALUES($p,$k,$v,$members)",
                        ("$p",actor.PrincipalId),("$k",intent),("$v",pdf.Revision),("$members",snapshot.Members));
                    ct.ThrowIfCancellationRequested();
                }
                else if(Db.Scalar(x.C,x.Tx,"SELECT 1 FROM idempotency WHERE principal_id=$p AND key=$k",
                    ("$p",actor.PrincipalId),("$k",intent))==null ||
                    (string)prior["room"]! != room || (string)prior["name"]! != pdf.Name || (string)prior["hash"]! != pdf.Hash)
                    throw new InvalidDataException();
            }) as JsonObject ?? throw new InvalidDataException();
            // Reconcile the canonical message receipt with its committed attachment, including on replay.
            receipt["file_sha256"]=host.Db.Read(c=>{
                var x=new Ctx(host,actor,c,null);
                Require(x,b,chat);
                var row=Db.Row(c,null,"SELECT f.name,f.hash,f.bytes "+ReceiptJoin+
                    " AND a.revision IS $revision AND f.owner=$reader AND f.request=$k AND m.body=$body AND m.seq=$seq",
                    ("$r",room),("$m",receipt["id"]!.ToString()),("$k",intent),
                    ("$reader",actor.PrincipalId),("$revision",pdf.Revision),("$body",body),("$seq",receipt["seq"]!.GetValue<long>())) ?? throw new InvalidDataException();
                var saved=new PdfPart((string)row["name"]!,(byte[])row["bytes"]!,(string)row["hash"]!);
                if (!saved.Valid() || saved.Name!=pdf.Name || saved.Hash!=pdf.Hash ||
                    !saved.Bytes.AsSpan().SequenceEqual(pdf.Bytes)) throw new InvalidDataException();
                ct.ThrowIfCancellationRequested();
                Require(x,b,chat);
                return saved.Hash;
            });
            return (JsonNode)receipt;
        },ct);
    }

    private const string ReceiptJoin="""
         FROM mai_local_files f JOIN idempotency i ON i.principal_id=f.owner AND i.key=f.request
         JOIN messages m ON m.id=json_extract(i.result,'$.id') AND m.sender_id=f.owner AND m.conversation_id=f.room
         LEFT JOIN mai_file_audience a ON a.owner=f.owner AND a.request=f.request
         WHERE EXISTS(SELECT 1 FROM participants r WHERE r.conversation_id=f.room AND r.principal_id=$reader)
           AND json_extract(i.result,'$.seq')=m.seq AND json_extract(i.result,'$.conversation_id')=f.room
           AND i.command='messages.send' AND f.room=$r AND m.id=$m
        """;

    // A legacy sender may match an exact receipt above. No link or bytes
    // are disclosed without an original membership snapshot.
    private const string Join=ReceiptJoin+" AND EXISTS(SELECT 1 FROM json_each(a.members) WHERE value=$reader)";

    public Task<FileLink[]> ListAsync(MessagesBinding b,string chat,string[] ids,CancellationToken ct)=>Task.Run(()=>
        host.Db.Read(c=>{
            if(ids.Length>100) throw new InvalidDataException();
            var x=new Ctx(host,actor,c,null);
            Require(x,b,chat);
            var links=new List<FileLink>();
            foreach(var id in ids)
            {
                ct.ThrowIfCancellationRequested();
                var row=Db.Row(c,null,"SELECT f.owner,f.name,f.hash,length(f.bytes) AS size "+Join,("$reader",actor.PrincipalId),("$r",room),("$m",id));
                if (row!=null) links.Add(new(room,id,(string)row["owner"]!,(string)row["name"]!,
                    (string)row["hash"]!,Convert.ToInt32(row["size"])));
            }
            Require(x,b,chat);
            return links.ToArray();
        }),ct);

    public Task<PdfPart> ReadAsync(MessagesBinding b,FileLink link,CancellationToken ct)=>Task.Run(()=>
        host.Db.Read(c=>{
            var x=new Ctx(host,actor,c,null);
            ct.ThrowIfCancellationRequested();
            Require(x,b,link.Room);
            var row=Db.Row(c,null,"SELECT f.* "+Join,("$reader",actor.PrincipalId),("$r",room),("$m",link.Message)) ?? throw new UnauthorizedAccessException();
            var file=new PdfPart((string)row["name"]!,(byte[])row["bytes"]!,(string)row["hash"]!);
            if (!file.Valid() || file.Hash!=link.Hash || file.Name!=link.Name || file.Bytes.Length!=link.Length ||
                (string)row["owner"]! !=link.Sender) throw new InvalidDataException();
            ct.ThrowIfCancellationRequested();
            Require(x,b,link.Room);
            return file;
        }),ct);
}
