using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ecosystem.Identity.Client;
using Mai.Client;
using static Fixture;

public static class Program
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<MaiApp>().UseSkia().WithInterFont()
        .With(new FontManagerOptions { DefaultFamilyName = "avares://Avalonia.Fonts.Inter/Assets#Inter" })
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing=false });

    private sealed class Device : IRefreshTokenStore,IPrivateDraftStore
    {
        private string? token;
        private string? drafts;
        internal string? Journal;
        public string? Load()=>token;
        public void Save(string? value) { token=value; if(value==null) { drafts=null; if(Journal!=null) File.Delete(Journal); } }
        public string? ReadDrafts()=>Journal==null ? drafts : File.Exists(Journal) ? File.ReadAllText(Journal) : null;
        internal bool EmptyDrafts=>drafts==null || System.Text.Json.Nodes.JsonNode.Parse(drafts)!["Items"]!.AsObject().Count==0;
        internal bool FailWrite, FailClear, FailReceipt;
        public void WriteDrafts(string? json)
        {
            if(FailReceipt && json!=null && System.Text.Json.Nodes.JsonNode.Parse(json)!["PendingRoom"]?["Room"]!=null)
                throw new IOException();
            if (FailWrite || (FailClear && (json==null || System.Text.Json.Nodes.JsonNode.Parse(json)!["Items"]!.AsObject().Count==0))) throw new IOException();
            if(Journal==null) drafts=json;
            else if(json==null) File.Delete(Journal);
            else File.WriteAllText(Journal,json);
        }
    }

    public static void Main(string[] args)
    {
        if(args is ["--mai-reply-unix",var socket]) { using var lab=new Fixture(solo:true); lab.CheckMaiReplyHttp(new Device(),socket).GetAwaiter().GetResult(); return; }
        if(args is ["--mai-unix-policy"]) { using var lab=new Fixture(solo:true); lab.CheckUnixPolicy().GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--mai-reply-cost") { using var lab=new Fixture(solo:true); lab.CheckReplyCost().GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--mai-reply-http") { using var lab=new Fixture(solo:true); lab.CheckMaiReplyHttp(new Device()).GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--review-return") { using var lab=new Fixture(solo:true); lab.ReviewJourney().GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--loopback-reply") { using var lab=new Fixture(solo:true,cancellation:true); lab.CheckLoopbackReply().GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--receipt-http") { using var lab=new Fixture(cancellation:true); lab.ReceiptHttp().GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--evidence-scope") { using var lab=new Fixture(); lab.CheckEvidenceScope().GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--http-create") { using var lab=new Fixture(); lab.CheckHttpCreation().GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--context-http") { using var lab=new Fixture(); lab.CheckContextHttp().GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--context-domain") { using var lab=new Fixture(); lab.CheckContext().GetAwaiter().GetResult(); return; }
        if(args.FirstOrDefault()=="--context-read") { ContextReadChecks.Run(); return; }
        using var session=HeadlessUnitTestSession.StartNew(typeof(Program),AvaloniaTestIsolationLevel.PerAssembly);
        var run=session.Dispatch<bool>(()=>Journey(args.FirstOrDefault()),CancellationToken.None);
        if(!run.Wait(TimeSpan.FromSeconds(35)) || !run.Result) throw new TimeoutException();
    }

    private static async Task<bool> Journey(string? scenario)
    {
        if (scenario=="--private-start")
        {
            var opens=0;
            var visits=0;
            Task<Uri> Browser(Uri _, CancellationToken token)
            {
                visits++;
                throw new InvalidOperationException();
            }
            var shell=new Window { Width=360,Height=704,CanResize=false };
            using var failed=new MainView("fixture", () => {
                opens++;
                throw new SessionException("no_private_storage");
            },Browser);
            shell.Content=failed;
            shell.Show();
            for(int i=0;i<6;i++){AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); await Task.Delay(8);}
            failed.SetActive(false);
            failed.SetActive(true);
            Check(failed.IsLoaded && failed.GetLogicalDescendants().OfType<TextBlock>().Any(t =>
                t.IsEffectivelyVisible && t.Text=="Armazenamento protegido indisponível. Feche e reabra a Mai.") &&
                !failed.GetLogicalDescendants().OfType<Button>().Any(b=>b.IsEffectivelyVisible) &&
                opens==1 && visits==0,"protected store failure contained");
            if(Environment.GetEnvironmentVariable("MAI_FRAMES") is {} dir)
            {
                using var image=shell.CaptureRenderedFrame();
                image!.Save(Path.Combine(dir,"352-storage.png"),PngBitmapEncoderOptions.Default);
            }
            using var reopened=new MainView("fixture",()=>new Device(),Browser);
            shell.Content=reopened;
            for(int i=0;i<6;i++){AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); await Task.Delay(8);}
            Check(reopened.GetLogicalDescendants().OfType<Button>().Count(b=>b.IsEffectivelyVisible && b.Name=="Connect")==1 &&
                visits==0,"reopened with private store, explicit login only");
            shell.Close();
            Console.WriteLine("PASS 360dp private storage unavailable, resume without login, reopen with clean store, one explicit login action, no browser");
            return true;
        }
        bool personal=scenario is "--mine" or "--refine";
        using var lab=new Fixture(solo:scenario is "--mai-reply-ui" or "--s2-start" or "--explicit-reply" or "--first-answer" or "--first-room" or "--solo-plan" or "--solo-export",empty:personal || scenario is "--start-draft" or "--start" or "--versions",cancellation:scenario is "--s2-start" or "--explicit-reply" or "--first-answer" or "--late-answer" or "--work-history" or "--first-status" or "--reply-session" or "--tasks" or "--summaries" or "--hold" or "--pause-copy" or "--stop-held" or "--again", control:scenario is "--hold" or "--pause-copy" or "--stop-held" or "--again");
        if(personal) lab.AllowOwnDraft();
        string myImage="";
        var store=new Device();
        var window=new Window { Width=390,Height=796,CanResize=false };
        var saved=new MemoryStream();
        Action? onPicker=null;
        int saveRequests=0;
        bool chooseDestination=false;
        string copyPath=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".mai");
        if(personal || scenario is "--solo-copy" or "--solo-export" or "--solo-plan" or "--start-draft" or "--quote-destination" or "--first-list" or "--undo-text") store.Journal=copyPath;
        string Samples(string file)=>Path.Combine(Environment.GetEnvironmentVariable("MAI_SAMPLES")??".",file+".png");
        byte[]? composition=null;
        byte[] sample=Fixture.PdfSample();
        if(scenario is "--board" or "--manage" or "--focus" or "--brief" or "--teams" or "--roster" or "--unit-profile" or "--roles" or "--planning" or "--impact" or "--agenda" or "--timeline" or "--children" or "--flow" or "--resources" or "--switch" or "--archive" or "--guard" or "--deliver" or "--review" or "--variants" or "--steps" or "--visual" or "--proof" or "--restrict" or "--my-files" or "--host-binding") lab.PrepareBoard();
        ManagementFactory? selected=null;
        bool adapterReady=scenario!="--host-binding";
        CancellationToken sessionEnd=default;
        FinalReplyFactory? replies=null;
        if(scenario=="--mai-reply-ui") lab.PrepareHttpReply();
        if(scenario=="--work-history") lab.Invite();
        if(scenario=="--late-answer") { lab.Invite(answers:true); store.Journal=copyPath; }
        if(scenario is "--s2-start" or "--explicit-reply" or "--first-answer")
        {
            store.Journal=copyPath;
            lab.PrepareContact(supportsTools:scenario!="--s2-start");
            replies=(binding,end)=>lab.Receipts is {} receipts ? new(binding,receipts,end) : null;
        }
        if(scenario=="--private-image") { store.Journal=copyPath; await lab.SeedImage(Samples("343-incerta")); lab.LinkOffline=true; }
        if(scenario=="--first-room") { store.Journal=copyPath; lab.PrepareOpening(); }
        MainView Open()=>new(lab.Instance,store,lab.Browser,lab) {
            RoomOpeningV1=scenario!="--mai-reply-ui",
            MaiReplies=scenario=="--mai-reply-ui",
            ReplyRequests=scenario is "--s2-start" or "--explicit-reply" or "--first-answer"?lab.RequestPort:null,
            PastWork=scenario is "--work-history" or "--late-answer"?lab.HistoryPort():null,
            Management=scenario is "--paged-work" or "--agent-evidence" or "--handover" or "--context-tools" or "--management-host" or "--candidates" or "--team-choice" or "--assign-human" or "--progress-status" or "--approval-status" or "--agent-directory" or "--agent-state" or "--cycle-status" or "--agent-options" or "--agent-workload" or "--rename-open" or "--guidance" or "--result-review" ? (b,end)=>selected?.Invoke(b,end) : scenario is "--open-mission" or "--resume-open"?lab.CreationBoard:scenario is "--work-status" or "--mission-file"?lab.ReadOnlyBoard:(_,ended)=>{ sessionEnd=ended; return adapterReady?lab.Board:null; },
            FinalReplies=replies ?? (lab.Receipts is {} receipts ? (binding,ended)=>new(binding,receipts,ended) : null),
            QueueControl=scenario is "--hold" or "--pause-copy" or "--stop-held" or "--again" ? lab : null,
            Files=scenario is "--private-image" or "--pdf" or "--pdf-recovery" or "--mobile" ? lab : null,
            SelectPersonalFile=()=>{ onPicker?.Invoke(); return Task.FromResult<Stream?>(File.OpenRead(copyPath)); },
            SaveTarget=scenario=="--solo-plan"?()=>Task.FromResult<Stream?>(Planner.NewDocument(copyPath+".md")):scenario=="--solo-export"?()=>{
                saveRequests++;
                return Task.FromResult<Stream?>(!chooseDestination?null:saveRequests==3?
                    File.OpenRead(copyPath+".empty"):Planner.NewDocument(copyPath+".md"));
            }:scenario=="--mission-file"?()=>{ saveRequests++; return Task.FromResult<Stream?>(chooseDestination?File.Create(copyPath):null); }:()=>Task.FromResult<Stream?>(scenario is "--copies" or "--my-files"?File.Create(copyPath):scenario=="--visual"?saved=new MemoryStream():saved),
            SelectReviewFile=personal?zip=>{ Check(!zip,"capture only"); onPicker?.Invoke(); return Task.FromResult<Stream?>(File.OpenRead(Samples(myImage))); }:scenario=="--visual"?zip=>Task.FromResult<Stream?>(zip?
                new MemoryStream(composition!):File.OpenRead(Samples("61-gestao"))):null,
            SelectText=scenario=="--private-image"?async ct=>{
                await using var file=File.OpenRead(Samples("343-incerta"));
                return new TextAttachment("Retorno.png","",await PdfPart.LoadAsync("Retorno.png",file,ct));
            }:scenario=="--undo-text"?async ct=>{
                await using var file=File.OpenRead(copyPath+".md");
                return await TextAttachment.ReadAsync("Passeio.md",file,ct);
            }:scenario is "--mission-file" or "--result-review"?async ct=>{
                onPicker?.Invoke();
                return await TextAttachment.ReadAsync("Notas.md",new MemoryStream("Notas pessoais da edição"u8.ToArray()),ct);
            }:scenario is "--pdf" or "--pdf-recovery" or "--mobile" ? async ct=>new TextAttachment("Mapa.pdf","PDF · 1 KB",
                await PdfPart.LoadAsync("Mapa.pdf",new MemoryStream(sample),ct)) : scenario is "--file" or "--recipient" or "--quote-destination" ? async ct=>await TextAttachment.ReadAsync("Lista.md",
                new MemoryStream("# Trilha\nÁgua e lanche"u8.ToArray()),ct) : null };
        var view=scenario=="--first-room"?new MainView(null,store,lab.Browser,lab):Open();
        window.Content=view;
        window.Show();
        IEnumerable<T> Named<T>(string name) where T:Control =>
            view.GetLogicalDescendants().OfType<T>().Where(x=>x.Name==name && x.IsEffectivelyVisible);
        T Get<T>(string name) where T:Control=>Named<T>(name).First();
        bool Has(string name)=>Named<Control>(name).Any();
        bool Body(string text)=>Named<SelectableTextBlock>("Body").Any(x=>x.Text==text);
        async Task Wait(Func<bool> predicate,string description)
        {
            for(int n=0;n<120;n++)
            {
                Dispatcher.UIThread.RunJobs();
                if(predicate()) return;
                await Task.Delay(8);
            }
            throw new Exception("Timed out: "+description+" visible "+string.Join(",",view.GetLogicalDescendants().OfType<Control>().Where(c=>c.IsEffectivelyVisible && c.Name!=null).Select(c=>c.Name).Distinct()));
        }
        void Tap(string name,int n=0)
        {
            var button=Named<Button>(name).ElementAt(n);
            Check(button.IsEnabled,"disabled "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Shot(string name)
        {
            if(Environment.GetEnvironmentVariable("MAI_FRAMES") is not {} dir) return;
            Directory.CreateDirectory(dir);
            for(int n=0;n<6;n++){AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); await Task.Delay(8);}
            using var frame=window.CaptureRenderedFrame();
            frame!.Save(Path.Combine(dir,name+".png"),PngBitmapEncoderOptions.Default);
        }
        if(scenario=="--mai-reply-ui")
        {
            window.Width=360; window.Height=704;
            await Wait(()=>Has("Connect"),"sign in");
            Tap("Connect"); await Wait(()=>Has("Conversation"),"direct room");
            Tap("Conversation"); await Wait(()=>Has("AskReply") && Get<TextBox>("Draft").IsEnabled,"verified offer");
            Check(Get<Button>("AskReply").Content is TextBlock { Text:"Perguntar à IA · Agenda" } &&
                Get<Button>("Send").Content is TextBlock { Text:"Só enviar" },"separate explicit actions");
            Get<TextBox>("Draft").Text="Mensagem sem pedido";
            Tap("Send"); await Wait(()=>Body("Mensagem sem pedido") && Get<TextBox>("Draft").IsEnabled,"plain");
            Check(lab.Queued==0,"plain post does not run a model");
            const string question="Qual o primeiro compromisso?";
            Get<TextBox>("Draft").Text=question;
            await Shot("356-ia-escolha");
            Tap("AskReply"); await Wait(()=>Has("OrderDetails") && Body(question),"one order");
            await Task.Run(()=>lab.FinishTextOnly(question));
            view.SetActive(false); view.SetActive(true);
            await Wait(()=>Body("Café na praça às 8h."),"visible answer");
            await Shot("357-ia-resposta");
            Check(lab.ReceiptCount==1 && lab.Queued==0,"one final receipt");
            Console.WriteLine("PASS Mai UI 360dp: synthetic account, explicit HTTP, plain message, one scripted reply shown");
            view.Dispose(); window.Close(); return true;
        }
        if(scenario=="--first-room")
        {
            window.Width=360; window.Height=704;
            await Shot("329-sem-perfil");
            Check(!Has("Connect") && !Has("NewRoom") && lab.Rooms==0,"no profile, no action");
            view.Dispose(); view=Open(); window.Content=view;
            await Wait(()=>Has("Connect"),"eligible device");
            Tap("Connect"); await Wait(()=>Has("EmptyNewRoom") && Get<Button>("Reload").IsEnabled,"empty");
            await Shot("330-primeira");
            lab.ContactOffline=true; Tap("EmptyNewRoom");
            await Wait(()=>Has("ReloadContacts"),"offline retry");
            Check(!Has("CreateRoom") && lab.RoomKeys.Count==0,"offline no dispatch");
            lab.ContactOffline=false; Tap("ReloadContacts");
            await Wait(()=>Has("PickPerson"),"contacts");
            Tap("PickPerson"); lab.DropCreation=true; Tap("CreateRoom");
            bool Info(string value)=>Has("CreationState") && Get<TextBlock>("CreationState").Text==value;
            await Wait(()=>Info("Criação sem confirmação."),"lost receipt");
            Check(lab.Rooms==1 && lab.RoomKeys.Count==1,"created once");
            lab.DenyOpening(); Tap("CreateRoom");
            await Wait(()=>Info("Criação indisponível. Confira seu acesso."),"replay after grant revoked");
            Check(lab.Rooms==1 && !Has("Draft") && store.Load()!=null,"no receipt from revoked grant");
            lab.AllowRoom(); lab.DropListAfterCreate=true; store.FailReceipt=true; Tap("CreateRoom");
            await Wait(()=>Get<Button>("CreateRoom").Content?.ToString()=="Salvar recibo","storage warning");
            await Shot("333-salvar");
            store.FailReceipt=false; Tap("CreateRoom");
            Check(Info("Recibo salvo. Confira o acesso para abrir.") && lab.RoomKeys.Count==3,"local only retry");
            Tap("CreateRoom");
            await Wait(()=>Info("Conversa criada. Não foi possível confirmar o acesso."),"receipt before list failure");
            Check(lab.RoomKeys.Count==3 && lab.RoomKeys.Distinct().Count()==1 && lab.Rooms==1,"one intent");
            await Shot("331-recibo");
            view.SetActive(false); view.Dispose();
            var token=store.Load(); store=new Device{Journal=copyPath}; store.Save(token);
            lab.CreationEnabled=false; lab.RosterUnavailable=false;
            view=Open(); window.Content=view;
            await Wait(()=>Has("NewRoom") && Get<Button>("NewRoom").IsEnabled,"read-only resume");
            Tap("NewRoom"); await Wait(()=>Has("CreateRoom") && Get<Button>("CreateRoom").IsEnabled,"receipt");
            Check(Get<Button>("CreateRoom").Content?.ToString()=="Abrir conversa" && !Has("PickPerson"),"no new creation");
            Tap("CreateRoom"); await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"authorized room");
            Get<TextBox>("Draft").Text="Vamos organizar o roteiro?"; Tap("Send");
            await Wait(()=>Body("Vamos organizar o roteiro?"),"first send");
            Check(lab.RoomKeys.Count==3 && lab.Rooms==1 && lab.Keys.Count==1 && lab.Queued==0,"no new write or agent");
            await Shot("332-aberta");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp first-room: missing profile, empty account, offline contacts, lost ACK, revoked grant refused, same key, list offline, restart without creation, one room, one message, zero jobs");
            return true;
        }
        await Wait(()=>Has("Connect"),"first access");
        if(scenario is "--s2-start" or "--explicit-reply" or "--first-answer")
        {
            window.Width=360; window.Height=704;
            if(scenario=="--s2-start")
            {
                lab.BindingUnavailable=true;
                Tap("Connect"); await Wait(()=>Has("LeaveWaiting"),"unverified first session");
                Check(store.Load()==null && !Has("Conversation") && lab.Visits==1,"no token persisted before binding");
                await Shot("353-pending");
                Tap("LeaveWaiting"); await Wait(()=>Has("Connect"),"abandon initial login");
                Check(lab.Visits==1 && store.Load()==null && !Has("Reconnect"),"no automatic browser");
                lab.BindingUnavailable=false;
            }
            Tap("Connect"); await Wait(()=>Has("EmptyNewRoom") && Get<Button>("Reload").IsEnabled,"empty");
            Tap("EmptyNewRoom"); await Wait(()=>Has("PickPerson"),"agent contact");
            Tap("PickPerson"); Tap("CreateRoom");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"direct");
            async Task Send(string body)
            {
                Get<TextBox>("Draft").Text=body; Tap(Has("AskReply")?"AskReply":"Send");
                await Wait(()=>Body(body) && Get<TextBox>("Draft").IsEnabled,"submitted");
            }
            if(scenario=="--s2-start")
            {
                const string promptS2="Qual o primeiro compromisso?";
                lab.ApproveLocal();
                Get<TextBox>("Draft").Text=promptS2;
                await Wait(()=>Has("AskReply") && Get<Button>("AskReply").IsEnabled,"explicit text request");
                Tap("AskReply");
                await Wait(()=>Body(promptS2) && Has("OrderDetails"),"submitted once");
                await Task.Run(()=>lab.FinishTextOnly(promptS2));
                view.SetActive(false); view.SetActive(true);
                await Wait(()=>Has("DirectReply") && Body("Café na praça às 8h."),"receipt");
                await Shot("354-text-only");
                Get<TextBox>("Draft").Text="Rascunho particular";
                view.SetActive(false); view.Dispose();
                lab.Offline=true;
                view=Open(); window.Content=view;
                await Wait(()=>Has("LeaveWaiting"),"offline restore");
                Tap("LeaveWaiting"); await Wait(()=>Has("KeepWaiting"),"warn about data loss");
                Check(store.ReadDrafts()!=null && !Has("Draft") && !Has("Conversation") && lab.Visits==2,"private until binding");
                await Shot("355-exit");
                Tap("KeepWaiting");
                Check(store.Load()!=null && store.ReadDrafts()!=null && Has("Reconnect"),"preserve on cancel");
                lab.Offline=false; Tap("Reconnect");
                await Wait(()=>Has("Conversation"),"restore without new login");
                Tap("Conversation"); await Wait(()=>Has("Draft") && Get<TextBox>("Draft").Text=="Rascunho particular","same room draft");
                view.SetActive(false); view.Dispose(); lab.Offline=true;
                view=Open(); window.Content=view;
                await Wait(()=>Has("LeaveWaiting"),"offline again");
                Tap("LeaveWaiting"); Tap("ConfirmWaitingExit");
                await Wait(()=>Has("Connect"),"offline exit");
                Check(store.Load()==null && store.ReadDrafts()==null && lab.Visits==2 && lab.Keys.Count==1 && lab.Queued==0,"exit without replay");
                Console.WriteLine("PASS S2 360dp: initial 503, cancel, explicit login, text-only SQLite reply + one receipt, offline reopen, cancel logout, draft restored, confirmed offline exit, no replay");
                view.Dispose(); window.Close(); return true;
            }
            if(scenario=="--explicit-reply")
            {
                const string same="Qual o primeiro compromisso?";
                lab.ApproveLocal();
                Get<TextBox>("Draft").Text=same;
                await Wait(()=>Has("AskReply") && Get<Button>("AskReply").IsEnabled,"separate actions");
                await Shot("349-escolha"); Tap("Send");
                await Wait(()=>Body(same) && Get<TextBox>("Draft").IsEnabled,"plain delivered");
                lab.CheckPlain(same);
                Get<TextBox>("Draft").Text=same;
                lab.LoseRequest=true; Tap("AskReply");
                await Wait(()=>Has("Resend") && Get<Button>("Resend").IsEnabled,"uncertain request");
                Check(lab.InitialMatch && lab.Queued==1,"single admission and matching receipts");
                view.SetActive(false); view.Dispose();
                var priorReplySession=store.Load(); store=new Device{Journal=copyPath}; store.Save(priorReplySession);
                lab.RequestPortHidden=true;
                view=Open(); window.Content=view;
                await Wait(()=>Has("Conversation"),"restart"); Tap("Conversation");
                await Wait(()=>Has("Resend") && Get<Button>("Resend").IsEnabled,"pending");
                Tap("Resend");
                Check(!Has("RetryText") && Get<Button>("EndTextAttempt").IsEnabled,"no downgrade without capability");
                view.Back(); lab.RequestPortHidden=false; Tap("Resend");
                await Shot("350-retomar"); Tap("RetryText");
                await Wait(()=>!Has("Resend") && Has("OrderDetails"),"same job");
                await Task.Run(()=>lab.FinishExplicit(same));
                view.SetActive(false); view.SetActive(true);
                await Wait(()=>Has("DirectReply") && Body("Café na praça às 8h."),"one answer");
                Tap("DirectReply"); await Wait(()=>Has("AnswerText"),"verified");
                await Shot("351-resposta");
                lab.RevokeRequest(same);
                Console.WriteLine("PASS explicit reply 360dp + SQLite: identical plain and request, no automatic wake, intent conflicts, lost ACK, restart without capability, concurrent retry, single execution and final receipt, rollback and revocation");
                view.Dispose(); window.Close(); return true;
            }
            await Send("Olá");
            Check(!Has("OrderDetails"),"membership alone is not execution");
            lab.ApproveLocal();
            const string prompt="Qual o primeiro compromisso?";
            await Send(prompt);
            await Wait(()=>Has("OrderDetails"),"queued");
            Get<TextBox>("Draft").Text="Conferir o endereço";
            await Shot("334-fila");
            view.SetActive(false); view.Dispose();
            await Task.Run(()=>lab.InterruptAnswer(prompt));
            var token=store.Load(); store=new Device{Journal=copyPath}; store.Save(token);
            view=Open(); window.Content=view;
            await Wait(()=>Has("Conversation"),"restart"); Tap("Conversation");
            await Wait(()=>Has("DirectReply") && Body("Café na praça às 8h."),"completed");
            Tap("DirectReply"); await Wait(()=>Has("AnswerText"),"exact receipt");
            Check(Get<SelectableTextBlock>("AnswerText").Text=="Café na praça às 8h." &&
                Get<TextBlock>("DocumentRequest").Text==prompt,"same answer");
            Tap("LocateAnswer"); await Wait(()=>Has("ReplyContext"),"linked");
            Check(Get<TextBlock>("ReplyContext").Text!.Contains(prompt) &&
                Get<TextBox>("Draft").Text=="Conferir o endereço","draft and origin");
            await Shot("335-vinculo");
            await Send("Desconsiderar"); Tap("OrderDetails",1); Tap("Cancel"); Tap("ConfirmCancel");
            await Wait(()=>lab.Cancelled==1 && Has("RunState") && Get<TextBlock>("RunState").Text=="Cancelado","cancelled");
            Check(!lab.Claim() && lab.CancelEffects==1,"cancel before dispatch");
            view.Dispose(); window.Close();
            await Task.Run(lab.CheckStops);
            Console.WriteLine("PASS first-answer 360dp SQLite scripted adapter: no wake before binding, one execution, interruption after delivery, new Platform and worker, wrong pin refused, one answer and receipt, restored draft, cancellation, empty output and revoked scope parked");
            return true;
        }
        if(scenario=="--exit-scope")
        {
            window.Width=360; window.Height=704;
            Tap("Connect"); await Wait(()=>Has("Conversation"),"roster");
            Tap("Conversation"); await Wait(()=>Get<TextBox>("Draft").IsEnabled,"chat");
            view.Back(); Tap("Account"); Tap("Logout");
            await Wait(()=>Has("Connect") && store.Load()==null,"reading alone requires no confirmation");
            Tap("Connect"); await Wait(()=>Has("Conversation"),"new login");
            Tap("Conversation"); await Wait(()=>Get<TextBox>("Draft").IsEnabled,"chat");
            Get<TextBox>("Draft").Text="Privado da primeira sessão";
            view.Back(); Tap("Account"); Tap("Logout");
            Check(Has("ConfirmLogout") && !view.GetLogicalDescendants().OfType<TextBlock>().Any(b=>b.Text?.Contains("Privado")==true),"no draft body");
            await Shot("274-rascunho");
            var previousRevocations=lab.Revocations;
            // A different installation session takes over the same device slot.
            var next=System.Text.Json.Nodes.JsonNode.Parse(store.Load()!)!;
            next["Session"]=Guid.NewGuid();
            next["Binding"]!["Subject"]="outra-conta";
            var replacement=next.ToJsonString();
            store.Save(replacement);
            store.WriteDrafts("outro diário");
            Tap("ConfirmLogout");
            await Wait(()=>!Has("Connect") && view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("Reabra a Mai")==true),"old view closed");
            Check(store.Load()==replacement && store.ReadDrafts()=="outro diário" && lab.Revocations==previousRevocations,
                "new session and journal untouched");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp empty exit, draft warning, changed account slot protected, no send");
            return true;
        }
        if(scenario=="--solo-copy")
        {
            window.Width=360; window.Height=704;
            Tap("Connect"); await Wait(()=>Has("Conversation"),"connected");
            Tap("Account"); Tap("SoloPlan"); Get<TextBox>("PlanName").Text="Privado"; Tap("SavePlan");
            Tap("NewMission"); Get<TextBox>("MissionTitle").Text="Organizar fotos";
            Get<TextBox>("Acceptance").Text="Conferir legendas"; Tap("SaveMission");
            view.Back(); view.Back();
            await Wait(()=>Has("Conversation"),"rooms");
            Get<TextBox>("Search").Text="roteiro"; Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"composer");
            const string initialDraft="Para amanhã";
            Get<TextBox>("Draft").Text=initialDraft;
            Tap("Attach"); await Shot("264-escolha"); Tap("PickMission"); view.Back();
            Check(Get<TextBox>("Draft").Text==initialDraft,"cancel");
            Tap("Attach"); Tap("PickMission"); lab.AddParticipant(); Tap("CopyExcerpt");
            await Wait(()=>Get<TextBlock>("ExcerptStatus").Text!.Contains("mudaram"),"changed group");
            Check(!Has("CopyExcerpt") && Get<TextBlock>("Recipients").Text!.Contains("Lia"),"fresh recipients");
            await Shot("265-mudanca"); Tap("ChooseAgain"); view.Back();
            Check(Get<TextBox>("Draft").Text==initialDraft,"changed roster");
            Tap("Attach"); Tap("PickMission"); await Shot("266-confirmar");
            lab.Offline=true; Tap("CopyExcerpt");
            await Wait(()=>Get<TextBlock>("ExcerptStatus").Text!.Contains("novamente"),"offline");
            lab.Offline=false; Tap("CopyExcerpt");
            await Wait(()=>Has("RemoveText"),"inserted"); await Shot("267-rascunho");
            const string expected=initialDraft+"\n\nPlano pessoal\nOrganizar fotos\nCritério · Conferir legendas";
            Check(Get<TextBox>("Draft").Text==expected && lab.Keys.Count==0,"only chosen text");
            Tap("Attach"); Tap("PickMission"); Check(!Has("CopyExcerpt"),"duplicate"); view.Back();
            view.SetActive(false); view.Dispose();
            var session=store.Load(); store=new Device {Journal=copyPath}; store.Save(session);
            view=Open(); window.Content=view;
            await Wait(()=>Has("Drafts"),"restart"); Tap("Drafts"); Tap("Conversation");
            await Wait(()=>Has("RemoveText"),"undo after restart");
            var savedPlan=System.Text.Json.Nodes.JsonNode.Parse(store.ReadDrafts()!)!;
            var account=System.Text.Json.JsonSerializer.Deserialize<MessagesBinding>(savedPlan["Account"]!.ToJsonString())!;
            var other=account with {Subject="outra",PrincipalId="outra"};
            var book=new DraftBook(store,other,savedPlan["Session"]!.GetValue<Guid>());
            using(var otherInbox=new MessagesInbox(other,_=>throw new InvalidOperationException(),lab){Drafts=book})
            {
                try { book.Restore(otherInbox,[]); throw new Exception("cross-account restore"); }
                catch(UnauthorizedAccessException) { Check(book.Plan(null)==null,"isolated account"); }
            }
            Check(Get<TextBox>("Draft").Text==expected,"restart text");
            Tap("RemoveText"); Check(Get<TextBox>("Draft").Text==initialDraft,"undo");
            Tap("Attach"); Tap("PickMission"); lab.Revoked=true; Tap("CopyExcerpt");
            await Wait(()=>Has("Connect") && !File.Exists(copyPath),"revoked clears local session");
            lab.Revoked=false; Tap("Connect"); await Wait(()=>Has("Conversation"),"fresh login");
            Tap("Account"); Tap("SoloPlan");
            Check(Has("PlanName") && lab.Keys.Count==0 && lab.Queued==0,"empty new session");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp selective draft, cancel, changed group, offline retry, duplicate, restart, account isolation, undo, revocation, fresh session, no send or dispatch");
            return true;
        }
        if(scenario=="--solo-export")
        {
            window.Width=360; window.Height=704;
            var output=copyPath+".md";
            Tap("Connect"); await Wait(()=>Has("SoloPlan"),"first access"); Tap("SoloPlan");
            Get<TextBox>("PlanName").Text="Meu catálogo"; Tap("SavePlan");
            Tap("Team"); Tap("NewPerson"); Get<TextBox>("RoleName").Text="Perfil omitido";
            Get<TextBox>("Brief").Text="Nota confidencial"; Tap("SaveRole"); view.Back();
            Tap("NewMission"); Get<TextBox>("MissionTitle").Text="Organizar fotos";
            Get<TextBox>("Acceptance").Text="Conferir legendas"; Tap("SaveMission");
            Tap("Mission"); Tap("BeginMission"); Tap("SubmitMission");
            Get<TextBox>("WorkNote").Text="Dez fotos"; Get<TextBox>("Evidence").Text="![link](destino)";
            Tap("CommitStep"); view.Back();
            await Shot("260-exportar");
            Tap("PlanExport"); Check(saveRequests==0 && !File.Exists(output),"preview only");
            await Shot("261-previa");
            async Task Save(string expected)
            {
                Tap("ChoosePlanFile");
                await Wait(()=>Get<TextBlock>("ExportStatus").Text!.Contains(expected) && Get<Button>("ChoosePlanFile").IsEnabled,expected);
            }
            var original=store.ReadDrafts();
            await Save("cancelada");
            Check(!File.Exists(output),"cancel leaves no file");
            File.WriteAllText(output,"Documento original");
            chooseDestination=true;
            await Save("já existe");
            await Shot("262-colisao");
            Check(File.ReadAllText(output)=="Documento original","no overwrite");
            File.WriteAllText(copyPath+".empty","");
            await Save("Falha");
            File.Delete(copyPath+".empty");
            Check(File.ReadAllText(output)=="Documento original" && original==store.ReadDrafts(),"failed write retains both");
            File.Delete(output);
            await Save("Plano salvo como "+Path.GetFileName(output));
            var markdown=File.ReadAllText(output);
            Check(markdown.Contains("Markdown v1") && markdown.Contains("Meu catálogo") && markdown.Contains("Organizar fotos") &&
                markdown.Contains("Entrega v1") && markdown.Contains("    ![link](destino)") && markdown.Contains("Dez fotos") &&
                !markdown.Contains("Nota confidencial") && !markdown.Contains("Perfil omitido") && original==store.ReadDrafts(),"scoped markdown");
            await Shot("263-salvo");
            view.Dispose();
            var session=store.Load(); store=new Device {Journal=copyPath}; store.Save(session);
            view=Open(); window.Content=view;
            await Wait(()=>Has("SoloPlan"),"restart"); Tap("SoloPlan"); Tap("Mission");
            Check(Has("AcceptMission") && saveRequests==4 && lab.Rooms==0 && lab.Queued==0 && lab.Keys.Count==0,
                "review resumed without export, chat, jobs or send");
            view.Dispose(); window.Close();
            if(Environment.GetEnvironmentVariable("MAI_FRAMES") is {} dir) File.Copy(output,Path.Combine(dir,"Plano-Mai.md"),true);
            File.Delete(output); File.Delete(copyPath);
            Console.WriteLine("PASS 360dp Markdown v1 preview, cancel, collision, failed write, saved file, omitted profiles, restart in review, no jobs or send");
            return true;
        }
        if(scenario=="--solo-plan")
        {
            window.Width=360; window.Height=704;
            Tap("Connect"); await Wait(()=>Has("SoloPlan"),"empty roster");
            Check(!Has("NewRoom") && !Has("OrgStart") && lab.Rooms==0,"no creation authority");
            await Shot("257-solo");
            Tap("SoloPlan"); Get<TextBox>("PlanName").Text="Meu catálogo";
            await Shot("258-plano");
            store.FailWrite=true; Tap("SavePlan");
            Check(Has("PlanError") && !Has("NewMission"),"no partial save");
            store.FailWrite=false; Tap("SavePlan"); Tap("NewMission");
            Get<TextBox>("MissionTitle").Text="Escolher as fotos";
            Get<TextBox>("Acceptance").Text="Dez fotos com legenda";
            Tap("SaveMission"); Check(Has("Mission"),"recorded");
            view.Dispose();
            var session=store.Load(); store=new Device {Journal=copyPath}; store.Save(session);
            view=Open(); window.Content=view;
            await Wait(()=>Has("SoloPlan"),"restart");
            Tap("Account"); Tap("SoloPlan");
            Check(Avalonia.Automation.AutomationProperties.GetName(Get<Button>("Mission"))!.Contains("Escolher as fotos"),"private mission restored");
            Check(Avalonia.Automation.AutomationProperties.GetName(Get<Button>("Team"))!.Contains("opcional"),"team optional");
            await Shot("259-retomada");
            Tap("NewMission"); Get<TextBox>("MissionTitle").Text="Rascunho";
            view.Back(); Check(Has("PlanContinue"),"unsaved confirmation");
            Tap("PlanDiscard"); view.Back(); Check(Has("Logout"),"account return");
            Check(lab.Rooms==0 && lab.Queued==0 && lab.Keys.Count==0,"no room, job or send");
            Tap("Logout");
            Check(Has("ConfirmLogout") && store.Load()!=null && File.Exists(copyPath),"no automatic loss");
            await Shot("273-saida");
            Tap("KeepSession"); Tap("SoloPlan"); Tap("PlanExport"); Tap("ChoosePlanFile");
            await Wait(()=>Get<TextBlock>("ExportStatus").Text!.Contains("salvo"),"explicit export before exit");
            Check(File.ReadAllText(copyPath+".md").Contains("Meu catálogo") && store.Load()!=null &&
                File.Exists(copyPath) && lab.Revocations==0,"copy never signs out");
            view.Back(); view.Back(); Tap("Logout");
            Check(view.Back() && Has("Logout") && !Has("ConfirmLogout"),"back cancels exit");
            Tap("Logout"); Tap("ConfirmLogout"); await Wait(()=>Has("Connect") && !File.Exists(copyPath),"session cleared");
            Check(File.Exists(copyPath+".md"),"export retained"); File.Delete(copyPath+".md");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp SQLite HTTP empty roster without management, local plan, failed write, restart, back, logout, no room, job or send");
            return true;
        }
        if(scenario=="--start-draft")
        {
            window.Width=360; window.Height=704;
            Tap("Connect"); await Wait(()=>Has("EmptyNewRoom"),"empty");
            Tap("EmptyNewRoom"); await Wait(()=>Has("OrgStart"),"organization");
            Tap("OrgStart");
            Check(!Get<Button>("OrgStartSave").IsEnabled,"name required");
            await Shot("253-inicio");
            store.FailWrite=true;
            Get<TextBox>("OrgStartName").Text="Ateliê";
            Check(!Has("OrgStartDraft"),"write failure not marked saved");
            store.FailWrite=false;
            Get<TextBox>("OrgStartName").Text="Ateliê Aurora";
            Check(Has("OrgStartDraft") && lab.Rooms==0,"only local draft");
            Tap("OrgStartBack");
            Check(Get<Button>("OrgStart").Content as string=="Retomar organização","return to chooser");
            Tap("OrgStart"); Get<TextBox>("OrgStartName").Text=""; Tap("OrgStartBack");
            Check(Get<Button>("OrgStart").Content as string=="Criar organização","discard in chooser");
            Tap("OrgStart"); Get<TextBox>("OrgStartName").Text="Ateliê Aurora";
            view.Dispose(); lab.ReloadStart();
            var session=store.Load(); store=new Device { Journal=copyPath }; store.Save(session);
            view=Open(); window.Content=view;
            await Wait(()=>Has("EmptyNewRoom"),"restart");
            Check(Get<Button>("EmptyNewRoom").Content as string=="Retomar organização","visible return");
            await Shot("254-retomar");
            Tap("EmptyNewRoom"); await Wait(()=>Has("OrgStartDraft"),"direct resume");
            Check(Get<TextBox>("OrgStartName").Text=="Ateliê Aurora" && lab.Rooms==0,"no automatic creation");
            await Shot("255-nome");
            Get<TextBox>("OrgStartName").Text="";
            Check(!Has("OrgStartDraft") && !Get<Button>("OrgStartSave").IsEnabled,"discarded");
            Get<TextBox>("OrgStartName").Text="Ateliê Aurora";
            store.FailWrite=true;
            Tap("OrgStartSave");
            await Wait(()=>Has("OrgStartSave") && Get<Button>("OrgStartSave").Content as string=="Abrir conversa","cleanup retry");
            Check(lab.Rooms==1 && Get<TextBox>("OrgStartName").IsReadOnly,"creation confirmed");
            await Shot("256-limpeza");
            store.FailWrite=false;
            Tap("OrgStartSave"); await Wait(()=>Has("Draft"),"opened");
            Check(lab.Rooms==1 && lab.Queued==0 && !Has("Body") &&
                (store.ReadDrafts() is not {} data || System.Text.Json.Nodes.JsonNode.Parse(data)!["OrganizationName"]==null),"created once and cleared");
            view.Dispose(); window.Close(); File.Delete(copyPath);
            Console.WriteLine("PASS 360dp single participant, failed write, back and discard, private name across restart, explicit create, cleanup retry, zero jobs");
            return true;
        }
        if(scenario=="--quote-destination")
        {
            window.Width=360; window.Height=704;
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"inbox");
            Get<TextBox>("Search").Text="roteiro"; Tap("Conversation");
            await Wait(()=>Has("Quote"),"history");
            Tap("Quote");
            view.SetActive(false); view.Dispose();
            var items=System.Text.Json.Nodes.JsonNode.Parse(store.ReadDrafts()!)!["Items"]!.AsObject();
            Check(items.Single().Value!["Audience"]?.ToString().Length==64,"quote alone retains destination");
            lab.AddParticipant();
            var sessionBefore=store.Load(); store=new Device {Journal=copyPath}; store.Save(sessionBefore);
            view=Open(); window.Content=view;
            await Wait(()=>Has("Drafts"),"restart");
            Tap("Drafts"); Tap("Conversation");
            await Wait(()=>Has("Unquote") && Get<TextBox>("Draft").IsEnabled,"quote recovered");
            const string reply="Chego às oito.";
            Get<TextBox>("Draft").Text=reply;
            lab.Offline=true; Tap("Send");
            await Wait(()=>Get<Button>("Send").IsEnabled && view.GetLogicalDescendants().OfType<TextBlock>()
                .Any(t=>t.IsEffectivelyVisible && t.Text?.Contains("Rascunho salvo")==true),"offline blocks send");
            lab.Offline=false; Tap("Send");
            await Wait(()=>Has("ConfirmAudience"),"review new participant");
            Check(Get<TextBlock>("Recipients").Text!.Contains("Lia") && lab.Keys.Count==0,"nothing posted");
            await Shot("248-citacao-local");
            Check(view.Back() && Has("Unquote") && Get<TextBox>("Draft").Text==reply,"back preserves quote");
            Tap("Attach"); await Wait(()=>Has("InsertText"),"additional text");
            Tap("InsertText"); Tap("Send");
            await Wait(()=>Has("ConfirmAudience"),"adding text must not consent to changed recipients");
            Tap("ConfirmAudience");
            Check(Has("Draft") && !Has("Unquote") && lab.Keys.Count==0,"remove without sending");
            Tap("Send");
            await Wait(()=>Has("ConfirmAudience"),"removal does not consent to the new audience for the attachment");
            Check(Has("Recipients") && lab.Keys.Count==0,"attachment not dispatched");
            Tap("ConfirmAudience");
            Tap("RemoveText"); await Shot("249-resposta");
            lab.HoldSend=new(TaskCreationOptions.RunContinuationsAsynchronously);
            lab.Drop=true; Tap("Send");
            await Wait(()=>lab.PostedBody!=null,"between last audience read and SQLite transaction");
            lab.JoinNamesake();
            lab.HoldSend.SetResult(true);
            await Wait(()=>Has("Resend") && Get<Button>("Resend").IsEnabled,"lost receipt");
            Check(lab.PostedBody==reply && lab.Count(reply)==1,"HTTP and SQLite contain only authored reply");
            Tap("Resend"); Tap("RetryText");
            await Wait(()=>Has("ConfirmAudience"),"changed audience on retry");
            Check(Get<TextBlock>("Recipients").Text!.Split("Clara").Length==3 && lab.Keys.Count==1,"namesakes, no silent replay");
            await Shot("250-homonimos");
            Tap("ConfirmAudience"); Tap("Resend"); Tap("RetryText");
            await Wait(()=>Body(reply),"reply delivered");
            Check(lab.Keys.Count==2 && lab.Keys.Distinct().Count()==1 && lab.Count(reply)==1,"one delivery");
            // Recover a pre-upgrade journal entry whose original receipt was unknown.
            Tap("Quote"); Get<TextBox>("Draft").Text="Texto antigo";
            view.SetActive(false); view.Dispose();
            var journal=System.Text.Json.Nodes.JsonNode.Parse(store.ReadDrafts()!)!;
            var previous=journal["Items"]!.AsObject().Single().Value!;
            var oldKey=Guid.NewGuid().ToString("N");
            previous["Attempt"]=oldKey;
            store.WriteDrafts(journal.ToJsonString());
            view=Open(); window.Content=view;
            await Wait(()=>Has("Drafts"),"legacy inbox");
            Tap("Drafts"); Tap("Conversation");
            await Wait(()=>Has("Resend") && Get<Button>("Resend").Content?.ToString()=="Revisar","legacy pending");
            Tap("Resend");
            await Wait(()=>Has("ConfirmAudience"),"legacy review");
            await Shot("251-tentativa");
            Check(view.Back() && store.ReadDrafts()!.Contains(oldKey),"back keeps old request");
            Tap("Resend"); await Wait(()=>Has("ConfirmAudience"),"resume legacy review");
            Tap("ConfirmAudience");
            Check(!Has("Unquote") && !Has("Resend") && Get<TextBox>("Draft").Text=="Texto antigo" &&
                !store.ReadDrafts()!.Contains(oldKey) && lab.Keys.Count==2,"legacy closed locally without replay");
            view.Dispose(); window.Close(); store.Save(null);
            Console.WriteLine("PASS 360dp legacy attempt retired without replay, separate attachment review, local quote, restart, offline, back, added text, namesake joins during POST, reply only, lost receipt, one delivery");
            return true;
        }
        if(scenario=="--stars")
        {
            window.Width=360; window.Height=704;
            store.Journal=copyPath;
            const string message="Abre às nove. A gente pode tomar café na praça antes.";
            const string noteStars="Vou conferir o horário.";
            async Task Enter()
            {
                await Wait(()=>Has("Conversation"),"inbox");
                Get<TextBox>("Search").Text="roteiro";
                Tap("Conversation");
                await Wait(()=>Has("Body") && Get<TextBox>("Draft").IsEnabled,"chat");
            }
            async Task RestartStars()
            {
                view.SetActive(false); view.Dispose();
                var token=store.Load();
                store=new Device {Journal=copyPath}; store.Save(token);
                view=Open(); window.Content=view;
                await Enter();
            }
            Tap("Connect"); await Enter();
            var edit=Get<TextBox>("Draft");
            edit.Text=noteStars;
            edit.SelectionStart=4; edit.SelectionEnd=12;
            Tap("FindToggle"); Get<TextBox>("Find").Text="abre às nove"; Tap("Locate");
            await Wait(()=>Has("MarkMessage"),"mark");
            store.FailWrite=true; Tap("MarkMessage"); store.FailWrite=false;
            Check(!File.ReadAllText(copyPath).Contains("\"Stars\":[{"),"failed write rolls back");
            Tap("MarkMessage");
            Check(!view.GetLogicalDescendants().OfType<TextBlock>().Any(n=>n.IsEffectivelyVisible && n.Text=="Não foi possível salvar a marca."),"cleared write failure");
            await Shot("336-marca");
            var savedStars=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(copyPath))!["Stars"]!.AsArray();
            Check(savedStars.Count==1 && savedStars[0]!.AsObject().Count==3 && !savedStars.ToString().Contains("praça"),"pointer only");
            for(int i=0;i<47;i++) lab.Reply("A caminho "+i);
            await RestartStars();
            if(Has("Jump")) Tap("Jump");
            await Wait(()=>Body("A caminho 46"),"tail");
            if(Body(message)) await RestartStars();
            Check(!Body(message),"outside loaded window");
            Tap("RoomInfo"); lab.Offline=true; Tap("ShowStars");
            await Wait(()=>Has("MoreStars"),"offline retry");
            Check(!Has("OpenStar"),"no stale preview");
            lab.Offline=false; Tap("MoreStars"); await Wait(()=>Has("OpenStar"),"live excerpt");
            await Shot("337-marcadas");
            Tap("OpenStar");
            await Wait(()=>Body(message) && Has("MarkMessage"),"jump outside loaded page");
            await Shot("338-retomada");
            var restored=Get<TextBox>("Draft");
            Check(restored.Text==noteStars && restored.SelectionStart==4 && restored.SelectionEnd==12,"draft and selection");
            Tap("RoomInfo"); Tap("ShowStars"); await Wait(()=>Has("RemoveStar"),"remove");
            Tap("RemoveStar"); Check(!Has("ShowStars"),"no stars");
            await RestartStars();
            Tap("RoomInfo"); Check(!Has("ShowStars"),"removal persisted");
            Tap("InfoBack"); Tap("FindToggle"); Get<TextBox>("Find").Text="abre às nove"; Tap("Locate"); Tap("MarkMessage");
            Tap("RoomInfo"); Tap("ShowStars"); await Wait(()=>Has("OpenStar"),"before denial");
            lab.DroppedRoom=lab.DenyRoom=true; Tap("OpenStar");
            await Wait(()=>Has("Search") && !Has("OpenStar") && !Has("Body"),"access removed");
            Check((!File.Exists(copyPath) || !File.ReadAllText(copyPath).Contains("\"Stars\":[{")) && lab.Keys.Count==0 && lab.Revocations==0,"removed, no send or logout");
            view.Dispose();window.Close();File.Delete(copyPath);
            Console.WriteLine("PASS 360dp stars: failed write, file restart, old peer message, offline retry, verified jump, draft selection, removal, revocation, no send");
            return true;
        }
        if(scenario=="--search-return")
        {
            window.Width=360; window.Height=704;
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"inbox");
            Get<TextBox>("Search").Text="roteiro"; Tap("Conversation");
            await Wait(()=>Has("Older") && Get<TextBox>("Draft").IsEnabled,"read");
            const string note="Rascunho do sábado", query="anotacao 1";
            Get<TextBox>("Draft").Text=note;
            var history=Get<ScrollViewer>("History");
            async Task Layout()
            {
                for(int n=0;n<5;n++){window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); await Task.Delay(10);}
            }
            await Layout();
            history.Offset=new(0,480); await Layout();
            double Top(string text)=>Named<SelectableTextBlock>("Body").Single(t=>t.Text==text).TranslatePoint(default,history)!.Value.Y;
            var anchor=Named<SelectableTextBlock>("Body").First(t=>Top(t.Text!)>0).Text!;
            var offset=Top(anchor);
            Tap("FindToggle"); Get<TextBox>("Find").Text=query;
            Tap("Older");
            await Wait(()=>Named<Button>("Locate").Count()==11,"older matches");
            await Layout();
            history.Offset=new(0,Math.Max(0,history.Offset.Y+Top("Anotação 13")-76)); await Layout();
            Tap("Locate",4); await Layout();
            Check(Get<Button>("ReturnResults").Content?.ToString()=="Resultados · 5 de 11" && Top("Anotação 13") is >0 and <200,"located");
            lab.Offline=true;
            Tap("NextHit"); await Layout();
            Check(Top("Anotação 14") is >0 and <200 && Get<TextBox>("Draft").Text==note,"next offline");
            await Shot("243-contexto");
            Tap("ReturnResults"); await Layout();
            Check(Get<TextBox>("Find").Text==query && Top("Anotação 14") is >0 and <180 && !Has("Jump"),"results at selected hit");
            await Shot("244-resultados");
            Tap("Locate",5); await Layout();
            Check(view.Back() && Get<TextBox>("Find").Text==query,"system back returns to search");
            await Layout();
            Check(Top("Anotação 14") is >0 and <180,"same hit on back");
            Check(view.Back(),"close results"); await Layout();
            Check(Math.Abs(Top(anchor)-offset)<3 && Get<TextBox>("Draft").Text==note,"original reading restored after paging");
            Tap("FindToggle"); Get<TextBox>("Find").Text=query;
            Tap("Locate",1); await Layout(); Tap("PreviousHit"); await Layout();
            Check(!Get<Button>("PreviousHit").IsEnabled && Top("Anotação 1")>=0,"first result");
            Tap("Quote");
            Check(!Has("ReturnResults") && Has("Unquote") && Get<TextBox>("Draft").Text==note && lab.Keys.Count==0,"quote without sending");
            await Shot("245-citacao");
            Tap("FindToggle"); Get<TextBox>("Find").Text=query; Tap("Locate",3); await Layout();
            Check(store.ReadDrafts()?.Contains(query)==false,"search stays in memory");
            lab.Offline=false; lab.DroppedRoom=lab.DenyRoom=true;
            view.SetActive(true);
            await Wait(()=>Has("Search") && !Has("Conversation") && !Has("ReturnResults") && !Has("Body"),"access withdrawn");
            Check(lab.Revocations==0 && lab.Keys.Count==0,"no send or logout");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp older page, offline next/previous, return to selected result, original reading offset, draft and quote, private query, room revoked without logout or send");
            return true;
        }
        if(scenario=="--undo-text")
        {
            window.Width=360; window.Height=704;
            const string content="Museu às 9h\nCafé na praça";
            const string begin="Sábado", tail="\nCombinado?";
            await File.WriteAllTextAsync(copyPath+".md",content);
            Tap("Connect");
            async Task Enter(string title)
            {
                await Wait(()=>Has("Search"),"inbox");
                Get<TextBox>("Search").Text=title;
                await Wait(()=>Has("Conversation"),"room");
                Tap("Conversation");
                await Wait(()=>Has("Attach") && Get<Button>("Attach").IsEnabled,"picker");
            }
            await Enter("roteiro");
            Get<TextBox>("Draft").Text=begin;
            Tap("Attach");
            await Wait(()=>Has("InsertText"),"preview");
            Check(Get<SelectableTextBlock>("PreviewText").Text==content && Get<TextBlock>("Destination").Text=="Roteiro de viagem","local file and audience");
            await Shot("236-previa");
            Tap("InsertText");
            Get<TextBox>("Draft").Text+=tail;
            lab.Offline=true; Tap("Send");
            await Wait(()=>Has("RemoveText") && Get<Button>("Send").IsEnabled &&
                view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains("Rascunho salvo")==true),"offline preflight");
            await Shot("237-falha");
            view.SetActive(false); view.Dispose();
            File.Delete(copyPath+".md");
            var savedSession=store.Load(); store=new Device { Journal=copyPath }; store.Save(savedSession);
            lab.Offline=false; view=Open(); window.Content=view;
            await Enter("estúdio");
            Check(!Has("RemoveText") && string.IsNullOrEmpty(Get<TextBox>("Draft").Text),"other room isolated");
            view.Back();
            await Enter("roteiro");
            Check(Has("RemoveText") && Get<TextBox>("Draft").Text==begin+"\n\nPasseio.md\n"+content+tail && lab.Keys.Count==0,"draft on disk, no delivery");
            Get<TextBox>("Draft").Text="Neste "+Get<TextBox>("Draft").Text;
            await Shot("238-retomada");
            Tap("RemoveText");
            Check(!Has("RemoveText") && Get<TextBox>("Draft").Text=="Neste "+begin+tail,"only insertion removed");
            await Shot("239-removido");
            Tap("Send");
            await Wait(()=>Body("Neste "+begin+tail),"only personal prose sent");
            Check(lab.Keys.Count==1 && store.ReadDrafts()?.Contains("Passeio.md")!=true,"no residual document");
            await File.WriteAllTextAsync(copyPath+".md",content);
            await Wait(()=>Get<Button>("Attach").IsEnabled,"new composition");
            Tap("Attach");
            await Wait(()=>Has("InsertText"),"new preview");
            Tap("InsertText");
            Check(Has("RemoveText"),"second insertion");
            Get<TextBox>("Draft").Text=Get<TextBox>("Draft").Text!.Replace("9h","10h");
            Check(!Has("RemoveText") && lab.Keys.Count==1,"edited content no longer removable as a block");
            File.Delete(copyPath+".md");
            view.Dispose(); window.Close(); store.Save(null);
            Console.WriteLine("PASS 360dp Markdown preview, failed preflight, restart from disk without original, room isolation, remove intact insertion, send only retained text once");
            return true;
        }
        if(scenario=="--first-list")
        {
            window.Width=360; window.Height=704;
            bool Shows(string text)=>view.GetLogicalDescendants().OfType<TextBlock>()
                .Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"initial roster");
            Get<TextBox>("Search").Text="roteiro"; Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"authorized room");
            const string draftText="Conferir as três legendas";
            Get<TextBox>("Draft").Text=draftText;
            view.SetActive(false); view.Dispose();
            var restoredSession=store.Load(); store=new Device { Journal=copyPath }; store.Save(restoredSession);
            lab.RosterUnavailable=true;
            view=Open(); window.Content=view;
            await Wait(()=>Has("RetryRoster") && Shows("indisponível"),"account restored, list unavailable");
            Check(Shows("Conta Abi conectada") && !Shows("ainda não pode criar") && !Shows("aparecerão aqui") &&
                !Has("Search") && !Has("Reload") && !Has("Conversation") && !Has("Connect") && !Has("Drafts") &&
                !Shows(draftText) && store.ReadDrafts()!=null && lab.Visits==1,"no false empty, permission or login");
            await Shot("233-indisponivel");
            Tap("Account"); Check(Shows("Sair apaga") && Shows("retomar a criação de missões") && !Shows(draftText),"logout warning before roster");
            lab.Offline=true; view.Back();
            await Wait(()=>Shows("Confira sua conexão") && Get<Button>("RetryRoster").IsEnabled,"network outage");
            await Shot("234-conexao");
            lab.Offline=lab.RosterUnavailable=false; Tap("RetryRoster");
            await Wait(()=>Has("Drafts") && Has("Reload") && !Has("RetryRoster"),"fresh roster");
            Tap("Drafts"); Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").Text==draftText,"draft restored");
            Check(lab.Visits==1 && lab.Keys.Count==0,"no second login or implicit send");
            await Shot("235-rascunho");
            store.Save(null);
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp restart, authenticated 503, private draft hidden, logout warning, offline retry, roster recovered without login or send");
            return true;
        }
        if(personal)
        {
            window.Width=360; window.Height=704;
            bool Shown(string text)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
            async Task Board()
            {
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                Tap("RoomInfo"); Tap("OrgOpen");
                await Wait(()=>Has("OrgCreateMission"),"organization");
            }
            async Task Restart()
            {
                view.Dispose(); lab.ReloadStart();
                var session=store.Load(); store=new Device { Journal=copyPath }; store.Save(session);
                view=Open(); window.Content=view;
                await Wait(()=>Has("Conversation"),"restart");
                Tap("Conversation"); await Board(); Tap("OrgMission");
                await Edit();
            }
            async Task Edit()
            {
                await Wait(()=>Has("OrgSubmit"),"draft entry");
                Check(!Has("OrgAccept") && !Has("OrgReturn"),"no self review");
                Tap("OrgSubmit");
                await Wait(()=>Has("MyChoices"),"local composition");
                Check(Shown("outra pessoa habilitada") && !Has("OrgExport"),"one author, no zip");
            }
            async Task Attach(int i,string file,string name,string result)
            {
                var fields=Named<TextBox>("OrgItem").ToList();
                if(!fields[i].IsReadOnly) fields[i].Text=name;
                Named<TextBox>("OrgName").ElementAt(i).Text=result;
                Named<TextBox>("OrgDetail").ElementAt(i).Text=file+".png";
                myImage=file;
                Tap("OrgAttach",i);
                await Wait(()=>Has("OrgAttach") && Named<Button>("OrgAttach").ElementAt(i).IsEnabled &&
                    Named<Image>("OrgCapture").Count(im=>im.Source!=null)==fields.Count,"attached "+file);
            }
            async Task Preview()
            {
                Tap("MyChoices");
                await Wait(()=>Named<Button>("MyScreen").Count()==2 && Named<Image>("OrgCapture").Count(im=>im.Source!=null)==2,"two previews");
            }
            async Task Save()
            {
                Tap("SaveChoices");
                await Wait(()=>Has("OrgSubmit") && Shown("Escolhas salvas"),"private save");
                Check(!Has("OrgAccept") && lab.Queued==0,"unsent");
            }
            Tap("Connect");
            await Wait(()=>Has("EmptyNewRoom"),"solo");
            Tap("EmptyNewRoom"); await Wait(()=>Has("OrgStart"),"start");
            Tap("OrgStart"); Get<TextBox>("OrgStartName").Text="Ateliê"; Tap("OrgStartSave");
            await Board();
            Tap("OrgCreateMission"); await Wait(()=>Has("OrgName"),"new mission");
            Get<TextBox>("OrgName").Text="Escolher telas";
            Get<TextBox>("OrgDetail").Text="Conferir o conjunto";
            Tap("OrgSave"); await Wait(()=>Has("OrgAssign"),"unassigned");
            Tap("OrgAssign"); await Wait(()=>Has("OrgChoice"),"assign");
            Get<ComboBox>("OrgChoice").SelectedIndex=0;
            Tap("OrgSave"); await Edit();
            onPicker=()=>{ view.SetActive(false); Dispatcher.UIThread.Post(()=>view.SetActive(true)); };
            await Attach(0,"61-gestao","Missões","Organização");
            Tap("OrgAddItem");
            await Attach(1,"69-aceite","Aceite","Conferência");
            await Preview();
            if(scenario=="--refine")
            {
                const string request="Destacar a missão selecionada";
                Tap("Refine"); Get<TextBox>("RefineText").Text=request;
                view.Back(); Tap("KeepChoices");
                Check(Get<TextBox>("RefineText").Text==request,"preserve text on back");
                await Save(); await Restart(); await Preview();
                Tap("Refine",1);
                Check(Shown("Aceite · Refinar v1") && !Shown(request),"separate items");
                view.Back(); Tap("Refine");
                Check(Shown("#1 · Base v1 · "+request),"restored private request");
                Get<TextBox>("RefineText").Text=" "+request+" "; Tap("SaveChoices");
                Check(Shown("já está salvo") && !Shown("#2"),"duplicate blocked");
                view.Back(); Tap("DropChoices"); Tap("ChoicesBack");
                await Attach(0,"74-missoes","Missões","Fila de trabalho");
                await Preview(); Check(Shown("Missões · v1") && Shown("Aceite · v1"),"incumbents");
                Tap("MyScreen"); Tap("MyVersion",0); Tap("Refine");
                Check(Shown("Refinar v2") && Shown("#1 · Base v1"),"old request still anchored");
                Get<TextBox>("RefineText").Text="Simplificar a fila";
                await Shot("229-pedido");
                await Save(); await Restart(); await Preview();
                Check(Shown("Missões · v2") && Shown("Aceite · v1") && Shown("Pedidos · 2"),"composition");
                Tap("Refine"); Check(Shown("#2 · Base v2 · Simplificar a fila") && Shown("#1 · Base v1 · "+request),"ordered history");
                Check(Get<Button>("SaveChoices").Content as string=="Ver conjunto","no empty request");
                await Shot("230-historico");
                Tap("SaveChoices"); await Wait(()=>Has("MyScreen") && Get<Button>("Refine").Content as string=="Pedidos · 2","return without writing");
                lab.WrongSubject=true; view.SetActive(false); view.SetActive(true);
                await Wait(()=>Has("Connect") && !File.Exists(copyPath),"account separation");
                Check(lab.Queued==0 && saved.Length==0,"no dispatch or export");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp private requests v1/v2, disk reopen, duplicate blocked, independent screens, account change cleared file, zero jobs");
                return true;
            }
            await Shot("194-conjunto"); await Save();
            await Restart(); await Preview();
            Check(Shown("Missões · v1") && Shown("Aceite · v1"),"restored");
            Tap("ChoicesBack");
            await Attach(0,"74-missoes","Missões","Fila de trabalho");
            await Preview();
            Tap("MyScreen");
            await Wait(()=>Named<Button>("MyVersion").Count()==2,"versions");
            await Shot("195-versoes");
            Tap("MyVersion",1);
            Check(Shown("61-gestao.png") && Shown("69-aceite.png"),"first option and second unchanged");
            Tap("MyScreen"); Tap("MyVersion",0);
            Check(Shown("74-missoes.png") && Shown("69-aceite.png"),"refined selection");
            await Save(); await Restart(); await Preview();
            Check(Shown("Missões · v2") && Shown("74-missoes.png") && Shown("Aceite · v1") && Shown("69-aceite.png"),"mixed versions persisted");
            await Shot("196-retomada");
            Tap("MyScreen"); Tap("MyVersion",1); await Save(); await Restart(); await Preview();
            Check(Shown("61-gestao.png") && Shown("69-aceite.png") && saved.Length==0,"previous restored without ZIP");
            Tap("MyScreen"); Check(Shown("74-missoes.png"),"v2 retained");
            Tap("MyOverview"); Tap("ChoicesBack");
            await Attach(0,"82-busca","Missões","Busca");
            await Preview();
            Check(Shown("Missões · v1") && Shown("Comparar com v3"),"adding v3 keeps v1");
            Tap("MyScreen");
            await Wait(()=>Named<Image>("OrgCapture").Count(i=>i.Source!=null)==3,"three real options");
            Check(Shown("Escolhida · v1") && Shown("Usar v3") && Shown("Usar v2") && !Shown("69-aceite.png"),"isolated alternatives");
            await Shot("227-opcoes");
            Tap("MyOverview"); await Save(); await Restart(); await Preview();
            Check(Shown("Missões · v1") && Shown("Aceite · v1"),"incumbent saved");
            Tap("MyScreen"); Tap("MyVersion",0); Tap("MyScreen");
            view.Back(); await Wait(()=>Has("MyScreen") && Shown("Missões · v3"),"system back keeps selection");
            view.Back(); await Wait(()=>Has("KeepChoices"),"discard confirmation");
            Tap("KeepChoices"); await Save(); await Restart(); await Preview();
            Check(Shown("Missões · v3") && Shown("82-busca.png") && Shown("Aceite · v1") && Shown("69-aceite.png"),"explicit change persisted");
            await Shot("228-conjunto");
            Tap("ChoicesBack");
            Named<TextBox>("OrgName").First().Text="Busca de missões";
            await Preview(); Tap("MyScreen");
            Check(Has("MyOlder") && Shown("Escolhida · v3") && !Shown("61-gestao.png"),"prior choice pinned");
            Tap("MyOlder"); Check(Shown("61-gestao.png"),"history accessible");
            lab.WrongSubject=true; view.SetActive(false); view.SetActive(true);
            await Wait(()=>Has("Connect") && store.ReadDrafts()==null && !File.Exists(copyPath),"account isolation");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp disk restart, v1 retained against v3, three options, explicit v3/v1, account isolation, no ZIP, review or execution");
            return true;
        }
        if(scenario is "--open-mission" or "--resume-open")
        {
            window.Width=360; window.Height=704;
            if(scenario=="--resume-open") store.Journal=copyPath;
            lab.PrepareBoard(); lab.AuthorizeBoard();
            bool Shown(string part)=>view.GetLogicalDescendants().OfType<TextBlock>()
                .Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(part)==true);
            Tap("Connect");
            await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
            Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
            await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
            Tap("RoomInfo"); Tap("OrgOpen"); await Wait(()=>Has("OrgPeople"),"board");
            Check(!Has("OrgCreateMission") && Shown("Somente leitura"),"read is not a grant");
            lab.IssueCreateGrant(); Tap("BoardRefresh");
            await Wait(()=>Has("OrgCreateMission"),"live grant"); Tap("OrgCreateMission");
            const string title="Conferir créditos";
            Get<TextBox>("OrgName").Text=title;
            if(scenario=="--resume-open")
            {
                store.FailWrite=true; Tap("OrgSave");
                await Wait(()=>Shown("Nada foi enviado"),"storage failure");
                Check(lab.Dispatches==0,"no dispatch before storage");
                store.FailWrite=false;
            }
            Tap("OrgSave");
            Check(!Get<Button>("OrgSave").IsEnabled && Shown("Confirmando criação"),"submission pending");
            await Wait(()=>Has("OrgSave") && Get<Button>("OrgSave").IsEnabled && Shown("A missão pode já ter sido criada"),"uncertain");
            Check(Get<TextBox>("OrgName").IsReadOnly,"intent frozen");
            if(scenario=="--resume-open")
            {
                bool Pending()=>System.Text.Json.Nodes.JsonNode.Parse(store.ReadDrafts()??"{}")!["PendingMissions"] is {} list &&
                    list.AsArray().Count==1;
                async Task Reopen()
                {
                    view.SetActive(false); view.Dispose();
                    var session=store.Load(); store=new Device { Journal=copyPath }; store.Save(session);
                    view=Open(); window.Content=view;
                    await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"restored account");
                    Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                    await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                    Tap("RoomInfo"); Tap("OrgOpen"); await Wait(()=>Has("OrgPeople"),"board");
                }
                Check(File.Exists(copyPath) && Pending(),"disk journal");
                lab.WithdrawCreation(); await Reopen();
                Check(Shown("Somente leitura") && !Has("OrgSave") && Pending() && lab.Dispatches==1,"revoked while closed");
                lab.IssueCreateGrant(); await Reopen();
                Check(Get<TextBox>("OrgName").Text==title && Get<TextBox>("OrgName").IsReadOnly &&
                    Avalonia.Automation.AutomationProperties.GetName(Get<Button>("OrgSave"))=="Retomar criação de "+title &&
                    lab.Dispatches==1,"restored without replay");
                await Shot("206-reabrir");
                store.FailWrite=true;
                Tap("OrgSave");
                await Wait(()=>lab.Dispatches==2 && Has("OrgSave") && Get<Button>("OrgSave").IsEnabled,"failed receipt cleanup");
                Check(Pending(),"retained after cleanup failure");
                store.FailWrite=false;
                await Reopen();
                Tap("OrgSave"); await Wait(()=>Has("OrgStatus") && Shown(title),"confirmed");
                Check(!Pending(),"cleared after receipt");
                await lab.VerifyRestored(title);
                lab.OfflineCreation=true;
                async Task LeavePending()
                {
                    await Reopen(); Tap("OrgCreateMission");
                    Get<TextBox>("OrgName").Text="Outro pedido"; Tap("OrgSave");
                    await Wait(()=>Shown("A missão pode já ter sido criada") && Pending(),"pending again");
                }
                await LeavePending();
                lab.WrongSubject=true; view.SetActive(false); view.SetActive(true);
                await Wait(()=>Has("Connect") && store.ReadDrafts()==null,"account change clears journal");
                lab.WrongSubject=false; Tap("Connect"); await Wait(()=>Has("Conversation"),"fresh login");
                await LeavePending();
                view.Back(); view.Back(); view.Back();
                await Wait(()=>Has("Account"),"account"); Tap("Account");
                Check(Shown("retomar a criação de missões"),"pending logout disclosure");
                Tap("Logout"); Tap("ConfirmLogout");
                await Wait(()=>Has("Connect") && store.ReadDrafts()==null,"logout clears journal");
                Check(!File.Exists(copyPath) && lab.Queued==0,"journal removed and no jobs");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp disk journal, write failure blocks dispatch, lost reply, recreated client, revoked then renewed, explicit same-key recovery after failed cleanup, receipt cleared, account drift and logout wipe, no jobs");
                return true;
            }
            await Shot("205-retomar");
            Tap("OrgSave");
            await Wait(()=>Has("OrgStatus") && Shown(title),"confirmed in board");
            Check(Shown("Aberta") && Shown("Sem responsável") && !Has("OrgAssign"),"no assignment authority");
            await lab.CheckOpenMission(title);
            view.Back(); await Wait(()=>Has("OrgPeople") && Shown("Somente leitura"),"read after revocation");
            Check(!Has("OrgCreateMission"),"withdrawn");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp chat to mission, grant required, lost reply, same key, concurrent retry, conflict, changed binding, revoked receipt, read retained, no jobs");
            return true;
        }
        if(scenario=="--mission-file")
        {
            window.Width=360; window.Height=704;
            lab.PrepareBoard(); lab.AuthorizeBoard();
            bool Shown(string text)=>view.GetLogicalDescendants().OfType<TextBlock>()
                .Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
            async Task Chat()
            {
                await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"conversation");
            }
            async Task Mission(string title)
            {
                await Wait(()=>Has("OrgMission"),"board");
                Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(title+".")==true));
                await Wait(()=>Has("MissionFile"),"mission");
            }
            Tap("Connect"); await Chat(); Tap("RoomInfo"); Tap("OrgOpen");
            await Mission("Selecionar fotos");
            onPicker=()=>{ view.SetActive(false); Dispatcher.UIThread.Post(()=>view.SetActive(true)); };
            Tap("MissionFile");
            await Wait(()=>Has("MissionFile") && Shown("Abrir · Notas.md"),"attached");
            Check(saveRequests==0 && !File.Exists(copyPath),"no output on attach");
            view.SetActive(false); view.Dispose(); view=Open(); window.Content=view;
            await Chat();
            await Wait(()=>Has("ResumeMission"),"mission shortcut");
            view.Back(); await Wait(()=>Has("Account"),"return");
            Tap("Account"); Tap("Logout");
            Check(Has("ConfirmLogout") && Shown("anexos de missão") && !Shown("Notas.md"),"private attachment warning");
            await Shot("275-anexo"); Tap("KeepSession"); view.Back(); await Chat();
            Tap("ResumeMission"); await Wait(()=>Has("MissionFile"),"restored");
            Tap("MissionFile");
            Check(Shown("Notas pessoais da edição") && Shown("Selecionar fotos") && saveRequests==0,"private after restart");
            await Shot("204-anexo");
            view.Back(); await Mission("Revisar legendas");
            Check(Get<Button>("MissionFile").Content?.ToString()=="Anexar texto pessoal" && !Has("MissionFileSave"),"isolated");
            view.Back(); await Mission("Selecionar fotos"); Tap("MissionFile");
            Tap("MissionFileSave");
            await Wait(()=>saveRequests==1 && Get<Button>("MissionFileSave").IsEnabled,"cancelled");
            Check(!File.Exists(copyPath),"no save after cancellation");
            chooseDestination=true;
            Tap("MissionFileSave");
            await Wait(()=>Shown("Cópia salva"),"explicit output");
            Check(saveRequests==2 && File.ReadAllText(copyPath)=="Notas pessoais da edição","exact output");
            Tap("MissionFileRemove"); Tap("MissionFileConfirm");
            Check(!Has("MissionFileSave") && !store.ReadDrafts()!.Contains("Notas.md"),"remove only local attachment");
            onPicker=lab.RevokeBoard;
            Tap("MissionFile");
            await Wait(()=>Has("OrgUnavailable"),"revoked during picker");
            Check(!store.ReadDrafts()!.Contains("Notas.md") && saveRequests==2,"no attachment committed after revocation");
            Check(!Shown("Notas pessoais da edição") && !Has("MissionFile"),"hidden after withdrawal");
            File.Delete(copyPath);
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp read-only conversation, picker pause, private mission text after restart, second mission empty, cancel, explicit file copy, revoked access");
            return true;
        }
        if(scenario=="--work-status")
        {
            window.Width=360; window.Height=704;
            lab.PrepareBoard(); lab.AuthorizeBoard();
            bool Shown(string text)=>view.GetLogicalDescendants().OfType<TextBlock>()
                .Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
            Tap("Connect");
            await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
            Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
            await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"conversation");
            Tap("RoomInfo"); Tap("OrgOpen");
            await Wait(()=>Has("OrgMission"),"context");
            Check(Shown("Execução atual sem confirmação") && Shown("Aguarda etapa") &&
                !Has("OrgCreateMission") && !Shown("Agente sem execução"),"assignments only");
            await Shot("201-consulta");
            Tap("OrgPeople");
            await Wait(()=>Has("OrgMember"),"team");
            Get<TextBox>("OrgFindPerson").Text="Selecionar fotos";
            Check(Named<Button>("OrgMember").Count()==1 && Shown("Selecionar fotos · Pronta para iniciar"),"find owner");
            await Shot("202-equipe");
            Tap("OrgMember");
            await Wait(()=>Has("OrgWork"),"assignments");
            Check(!Shown("Sem equipe definida"),"unknown team");
            Tap("OrgWork");
            await Wait(()=>Has("OrgStatus"),"mission");
            lab.SubmitPhotos(); Tap("BoardRefresh");
            await Wait(()=>Shown("Em revisão"),"recorded submission");
            Check(Shown("Execução atual sem confirmação") && !Has("OrgAccept") && !Has("OrgResources"),"no execution inferred");
            await Shot("203-revisao");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp conversation, read-only board, owner by mission, profile, refreshed review without presence claim");
            return true;
        }
        if(scenario=="--result-review")
        {
            window.Width=360; window.Height=704;
            store.Journal=copyPath+".journal";
            await lab.CheckResultReview(async (remote,withdraw)=>{
                bool Shown(string text)=>view.GetLogicalDescendants().OfType<TextBlock>()
                    .Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
                async Task Chat()
                {
                    if(Has("Connect")) Tap("Connect");
                    await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
                    Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                    await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                }
                async Task Resume(ManagementFactory factory,bool parallel=false)
                {
                    view.Dispose();
                    var session=store.Load();
                    store=new Device { Journal=copyPath+".journal" };
                    store.Save(session);
                    selected=factory; view=Open(); window.Content=view;
                    await Chat(); await Wait(()=>Has("ResumeMission"),"resume");
                    Check(Get<TextBox>("Draft").Text=="Checar ordem","draft");
                    Check(Avalonia.Automation.AutomationProperties.GetName(Get<Button>("ResumeMission"))=="Retomar resultado","result destination survived pause");
                    if(parallel)
                    {
                        await Shot("281-retomar");
                        Tap("ConversationWork"); await Wait(()=>Has("OrgMission"),"other work");
                        Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                            Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Revisar catálogo.")!=true));
                        await Wait(()=>Has("OrgStatus") && !Shown("Índice por autor"),"independent mission");
                        await Shot("285-paralela"); view.Back();
                        await Wait(()=>Has("OrgMission"),"return to list"); view.Back();
                        Check(Has("ResumeMission") && Get<TextBox>("Draft").Text=="Checar ordem","shortcut retained");
                    }
                    Tap("ResumeMission");
                    await Wait(()=>Has("ResultStatus") && Has("ResultCompare"),"comparison restored");
                }
                selected=remote;
                await Chat();
                Get<TextBox>("Draft").Text="Checar ordem";
                await Shot("278-conversa"); Tap("ConversationWork");
                await Wait(()=>Has("OrgMission"),"board");
                await Shot("279-trabalho");
                Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Revisar catálogo.")==true));
                await Wait(()=>Has("OpenResult") && Has("MissionFile"),"result available");
                await Shot("280-pedido"); Tap("MissionFile"); await Wait(()=>Shown("Abrir · Notas.md"),"attached");
                Tap("OpenResult");
                await Wait(()=>Has("ResultCompare"),"http versions");
                Check(Shown("Índice por data") && Shown("Índice por autor") && !Has("OrgAccept") && !Has("OrgReturn"),"read only");
                await Shot("224-resultado");
                Get<ComboBox>("ResultItem").SelectedIndex=1;
                view.SetActive(false);
                Check(!store.ReadDrafts()!.Contains("Índice por autor"),"no cached result body");
                await Resume(remote);
                Check(Shown("Título e data") && !Has("OrgAccept") && !Has("OrgReturn"),"same item after HTTP restart without authority");
                await Shot("282-consulta");
                view.SetActive(false);
                await Resume((_,_)=>lab.Board);
                Check(Has("OrgAccept") && Has("OrgReturn"),"authorized decisions only");
                Check(Shown("Título e data") && Get<ComboBox>("ResultItem").SelectedIndex==1,"second item restored");
                Get<ComboBox>("ResultItem").SelectedIndex=0;
                Tap("OrgAccept"); await Wait(()=>Has("OrgOption"),"review");
                Tap("OrgOption",1); Tap("OrgOption",2);
                store.FailWrite=true;
                view.SetActive(false); view.SetActive(true);
                await Wait(()=>Has("OrgSave") && Has("OrgProblem") && Shown("Resultado v1"),"revalidated unsaved comparison after temporary storage failure");
                await Shot("286-falha");
                store.FailWrite=false;
                view.SetActive(false);
                await Resume((_,_)=>lab.Board,parallel:true);
                Check(Has("OrgAccept") && !Has("OrgSave") && Shown("Retomar revisão"),"resume requires explicit action");
                await Shot("283-revisao");
                Tap("OrgAccept"); await Wait(()=>Has("OrgSave") && Shown("Resultado v1"),"review draft v1");
                await Shot("225-aceite");
                Tap("OrgSave");
                await Wait(()=>Has("ResultStatus") && Shown("v1 · Aceita"),"accepted older option");
                Tap("OrgChat"); await Wait(()=>Has("ResumeMission"),"saved shortcut");
                await Resume(remote);
                Check(Shown("v1 · Aceita") && Shown("v2 · Última enviada") && !Has("OrgAccept"),"verified selection");
                await Shot("226-recibo");
                view.SetActive(false);
                withdraw();
                view.Dispose(); view=Open(); window.Content=view;
                await Chat(); Tap("ResumeMission");
                await Wait(()=>Has("ResultUnavailable") && !Has("ResultCompare") && !Shown("Índice por autor"),"access withdrawn");
                await Shot("284-acesso");
                view.Back(); await Wait(()=>Has("MissionFile") && Shown("Abrir · Notas.md") && !Has("OpenResult"),"personal file retained");
                Check(!File.Exists(copyPath) && saveRequests==0 && !store.ReadDrafts()!.Contains("Índice por autor"),"no export or cached result");
            });
            view.Dispose(); window.Close(); File.Delete(copyPath+".journal");
            Console.WriteLine("PASS 360dp SQLite/HTTP: human rounds, stale decision rejected, receipt replay, review draft, v1 accepted over v2, read and replay revoked, personal attachment and chat retained, zero jobs");
            return true;
        }
        if(scenario=="--guidance")
        {
            window.Width=360; window.Height=704;
            await lab.CheckGuidance(async (remote,withdraw,revoke)=>{
                selected=(_,_)=>lab.Board;
                async Task Chat()
                {
                    if(Has("Connect")) Tap("Connect");
                    await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
                    Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                    await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                }
                bool Current(int version)=>Has("GuidanceCurrent") && Get<TextBlock>("GuidanceCurrent").Text==$"Atual · v{version}";
                await Chat();
                Get<TextBox>("Draft").Text="Conferir ficha";
                Tap("RoomInfo"); Tap("OrgOpen");
                await Wait(()=>Has("OrgMission"),"board");
                Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Preparar catálogo.")==true));
                await Wait(()=>Has("OpenGuidance"),"mission");
                Tap("OpenGuidance");
                await Wait(()=>Current(2) && Has("DraftGuidance"),"current revision");
                await Shot("221-comparar");
                Tap("DraftGuidance");
                await Wait(()=>Has("OrgInstructions"),"staged");
                Check(Get<TextBox>("OrgInstructions").Text=="Usar as seis fotos aprovadas.","previous text");
                Get<TextBox>("OrgInstructions").Text="Meu ajuste";
                view.Back(); Tap("KeepGuidance");
                Check(Get<TextBox>("OrgInstructions").Text=="Meu ajuste","continue with typed draft");
                view.Back(); Tap("DiscardGuidance"); await Wait(()=>Current(2),"cancel without saving");
                Tap("DraftGuidance"); await Wait(()=>Has("OrgInstructions"),"staged again");
                Tap("OrgSave");
                await Wait(()=>Current(3),"saved new revision");
                Tap("OrgChat");
                await Wait(()=>Has("ResumeMission"),"shortcut");
                Check(!store.ReadDrafts()!.Contains("seis fotos"),"no history persisted on device");
                view.Dispose(); selected=remote; view=Open(); window.Content=view;
                await Chat();
                await Wait(()=>Has("ResumeMission"),"reopened");
                Check(Get<TextBox>("Draft").Text=="Conferir ficha","chat draft preserved");
                Tap("ResumeMission");
                await Wait(()=>Current(3) && Has("GuidanceBefore"),"http read");
                Check(!Has("DraftGuidance") && Get<TextBlock>("GuidanceBefore").Text!.Contains("créditos"),"read-only previous author");
                await Shot("222-retomada");
                Get<ComboBox>("GuidancePrior").SelectedIndex=1;
                Check(Get<TextBlock>("GuidanceBefore").Text=="Usar as seis fotos aprovadas.","first retained");
                withdraw(); Tap("BoardRefresh");
                await Wait(()=>Current(3) && !Has("GuidancePrior"),"prior revisions withdrawn");
                await Shot("223-atual");
                revoke(); Tap("BoardRefresh");
                await Wait(()=>Has("OrgUnavailable") && !Has("GuidanceCurrent"),"read withdrawn");
            });
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp mission guidance: SQLite v2 upgrade, stale edit denied, compare, cancel, save v3, HTTP resume, chat draft, previous and current access revoked, zero jobs");
            return true;
        }
        if(scenario is "--progress-status" or "--approval-status" or "--agent-directory" or "--agent-state" or "--cycle-status")
        {
            window.Width=360; window.Height=704;
            await lab.CheckAgentState(scenario=="--cycle-status",scenario=="--approval-status",scenario=="--progress-status",async (select,allow,waiting,withdraw)=>{
                selected=select;
                Tap("Connect");
                await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                if(scenario is "--progress-status" or "--approval-status") Get<TextBox>("Draft").Text="Revisar o título";
                Tap("RoomInfo"); Tap("OrgOpen");
                await Wait(()=>Has("OrgMission"),"board");
                Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Revisar legendas.")==true));
                bool Shows(string name,string part)=>Has(name) && Get<TextBlock>(name).Text!.Contains(part);
                await Wait(()=>Shows("AgentRun","sem confirmação"),"no execution authority");
                Check(Shows("AgentSetup","Sem provedor") && Shows("OrgStatus","Aguarda"),"dependency and provider");
                if(scenario=="--cycle-status")
                {
                    allow(); lab.SubmitPhotos(); lab.AcceptPhotos();
                    var enqueue=await lab.ReturnToAgent();
                    Tap("BoardRefresh");
                    await Wait(()=>Shows("AgentRun","nesta atribuição"),"stale wait excluded");
                    await Shot("231-retorno");
                    enqueue(); Tap("BoardRefresh");
                    await Wait(()=>Shows("AgentRun","Na fila"),"current job visible");
                    await Shot("232-fila");
                    return;
                }
                if(scenario=="--progress-status")
                {
                    allow(); lab.SubmitPhotos(); lab.AcceptPhotos(); waiting(); Tap("BoardRefresh");
                    await Wait(()=>Shows("AgentRun","Sem avanço") && Shows("OrgStatus","Bloqueada"),"progress wait");
                    Check(!Shows("AgentRun","progress_required"),"reason category only");
                    await Shot("270-progresso");
                    withdraw(); Tap("BoardRefresh");
                    await Wait(()=>Shows("AgentRun","sem confirmação"),"read withdrawn");
                    Check(!Shows("AgentRun","Sem avanço") && Shows("OrgStatus","Bloqueada"),"private activity withdrawn");
                    view.Back(); await Wait(()=>Has("OrgPeople"),"board");
                    view.Back(); view.Back();
                    Check(Get<TextBox>("Draft").Text=="Revisar o título","draft preserved");
                    return;
                }
                if(scenario=="--approval-status")
                {
                    allow(); lab.SubmitPhotos(); lab.AcceptPhotos();
                    var expire=lab.ApprovalWait();
                    Tap("BoardRefresh");
                    await Wait(()=>Shows("AgentRun","titular") && Shows("OrgStatus","Aguarda autorização"),"decision outside conversation");
                    Check(!Shows("AgentRun","apr_") && !Shows("AgentRun","Nota privada"),"no private details");
                    await Shot("240-aguarda");
                    expire(); Tap("BoardRefresh");
                    await Wait(()=>Shows("AgentRun","expirou") && Shows("OrgStatus","Bloqueada"),"expired wait");
                    await Shot("241-expirou");
                    withdraw(); Tap("BoardRefresh");
                    await Wait(()=>Shows("AgentRun","sem confirmação"),"read withdrawn");
                    Check(!Shows("AgentRun","expirou") && Shows("OrgStatus","Bloqueada"),"retain mission only");
                    await Shot("242-sem-consulta");
                    view.Back(); await Wait(()=>Has("OrgPeople"),"board");
                    view.Back(); view.Back();
                    Check(Get<TextBox>("Draft").Text=="Revisar o título","draft preserved");
                    return;
                }
                if(scenario=="--agent-directory")
                {
                    view.Back(); await Wait(()=>Has("OrgPeople"),"board");
                    Tap("OrgPeople");
                    string AgentCard()=>Named<Button>("OrgMember").Select(b=>
                        Avalonia.Automation.AutomationProperties.GetName(b)).FirstOrDefault(n=>n?.StartsWith("Revisora.")==true)??"";
                    await Wait(()=>AgentCard().Contains("sem confirmação"),"no authority in directory");
                    allow(); lab.SubmitPhotos(); lab.AcceptPhotos(); Tap("BoardRefresh");
                    await Wait(()=>AgentCard().Contains("Nenhuma execução registrada"),"ready without dispatch");
                    waiting(); Tap("BoardRefresh");
                    await Wait(()=>AgentCard().Contains("limite de recursos"),"recorded wait on agent");
                    Check(AgentCard().Contains("Sem provedor") && !AgentCard().Contains("hard agent"),"setup and redacted wait");
                    await Shot("251-equipe");
                    Get<TextBox>("OrgFindPerson").Text="Selecionar fotos";
                    Check(Named<Button>("OrgMember").Count()==1 && Avalonia.Automation.AutomationProperties.GetName(Get<Button>("OrgMember"))!.StartsWith("Clara."),"find owner by completed work");
                    Get<TextBox>("OrgFindPerson").Text="limite de recursos";
                    Check(Named<Button>("OrgMember").Count()==1,"find blocked agent");
                    Tap("OrgMember"); await Wait(()=>Has("OrgWork"),"agent work");
                    Tap("OrgWork"); await Wait(()=>Shows("AgentRun","limite de recursos"),"matching mission");
                    view.Back(); await Wait(()=>Has("OrgWork"),"return to agent");
                    view.Back(); await Wait(()=>Has("OrgFindPerson"),"return to directory");
                    withdraw(); Tap("BoardRefresh");
                    await Wait(()=>!Has("OrgMember"),"revoked result removed");
                    Get<TextBox>("OrgFindPerson").Text="";
                    await Wait(()=>AgentCard().Contains("sem confirmação") && !AgentCard().Contains("limite de recursos"),"private status removed");
                    await Shot("252-consulta");
                    view.Back(); await Wait(()=>Has("OrgPeople"),"board");
                    view.Back(); view.Back(); Check(Has("RoomInfo"),"chat preserved");
                    return;
                }
                await Shot("213-dependencia");
                allow(); lab.SubmitPhotos(); lab.AcceptPhotos(); Tap("BoardRefresh");
                await Wait(()=>Shows("OrgStatus","Dependências concluídas") && Shows("AgentRun","Nenhuma execução"),"ready without dispatch");
                await Shot("214-pronta");
                waiting(); Tap("BoardRefresh");
                await Wait(()=>Shows("AgentRun","limite de recursos"),"recorded budget wait");
                Check(!Shows("AgentRun","hard agent") && !Has("OrgAssign"),"no raw reason or controls");
                await Shot("215-espera");
                withdraw(); Tap("BoardRefresh");
                await Wait(()=>Shows("AgentRun","sem confirmação"),"withdrawn");
                Check(!Shows("AgentRun","limite de recursos") && Shows("AgentSetup","Sem provedor"),"private status removed");
                await Shot("216-consulta");
                view.Back(); await Wait(()=>Has("OrgPeople"),"board");
                view.Back(); view.Back(); Check(Has("RoomInfo"),"chat preserved");
            });
            view.Dispose(); window.Close();
            if(scenario=="--progress-status") Console.WriteLine("PASS 360dp SQLite HTTP recorded progress wait, scoped read withdrawn, draft retained, no dispatch");
            else if(scenario=="--approval-status") Console.WriteLine("PASS 360dp SQLite HTTP approval wait, domain expiry, execution read revoked, draft retained, no send or dispatch");
            else if(scenario=="--agent-directory") Console.WriteLine("PASS 360dp SQLite HTTP directory, setup, no dispatch, recorded resource wait, completed work search, drill-down, return and read revocation");
            else if(scenario=="--cycle-status") Console.WriteLine("PASS 360dp HTTP: reassigned agent, old wait retained only in history, current queue visible");
            else Console.WriteLine("PASS 360dp agent status: dependency to ready, no provider or dispatch, synthetic historical budget wait, scoped withdrawal, lease classifier, chat preserved");
            return true;
        }
        if(scenario is "--candidates" or "--team-choice" or "--assign-human" or "--agent-options" or "--agent-workload" or "--rename-open")
        {
            window.Width=360; window.Height=704;
            await lab.CheckCandidates(scenario,async (select, allow, withdraw)=>{
                selected=select;
                Tap("Connect");
                await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                Get<TextBox>("Draft").Text="Verificar créditos";
                Tap("RoomInfo"); Tap("OrgOpen");
                await Wait(()=>Has("OrgMission"),"board");
                Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Montar exposição.")==true));
                await Wait(()=>Has("OrgStatus"),"mission");
                Check(!Has("OrgCandidates") && !Has("CompareAgents"),"read grant alone");
                if(scenario=="--rename-open")
                {
                    Check(!Has("RenameOpen"),"read alone");
                    allow(); Tap("BoardRefresh");
                    await Wait(()=>Has("RenameOpen"),"authorized title");
                    Tap("RenameOpen"); view.Back();
                    Check(Has("RenameOpen") && !Has("NewMissionTitle"),"cancel title");
                    Tap("RenameOpen");
                    Get<TextBox>("NewMissionTitle").Text="Montar mostra";
                    await Wait(()=>Get<Button>("SaveRename").IsEnabled,"explicit save");
                    var field=Get<TextBox>("NewMissionTitle");
                    lab.AddOtherMission();
                    Tap("BoardRefresh");
                    await Wait(()=>Has("NewMissionTitle") && Get<TextBox>("NewMissionTitle")!=field &&
                        Get<TextBox>("NewMissionTitle").Text=="Montar mostra" && Get<Button>("SaveRename").IsEnabled,
                        "title draft after other mission changed");
                    await Shot("218-titulo");
                    Tap("SaveRename");
                    await Wait(()=>Has("OrgNotice") && Get<TextBlock>("OrgNotice").Text=="Título confirmado.","read back");
                    await Shot("219-confirmado");
                    Tap("RenameOpen");
                    Get<TextBox>("NewMissionTitle").Text="Não aplicar";
                    await Wait(()=>Get<Button>("SaveRename").IsEnabled,"pending edit");
                    withdraw(); Tap("SaveRename");
                    await Wait(()=>Has("OrgNotice") && Get<TextBlock>("OrgNotice").Text!.Contains("indisponível") && !Has("RenameOpen"),"authority withdrawn");
                    await Shot("220-revogado");
                    view.Back(); await Wait(()=>Has("OrgPeople"),"board");
                    view.Back(); view.Back();
                    Check(Get<TextBox>("Draft").Text=="Verificar créditos","conversation draft after revoked edit");
                    return;
                }
                allow(); Tap("BoardRefresh"); await Wait(()=>Has("OrgCandidates"),"eligible subset");
                if(scenario=="--team-choice")
                {
                    bool Shows(string text)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>
                        t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
                    int Choice(string role)=>Named<Button>("ChooseHuman").ToList().FindIndex(b=>
                        Avalonia.Automation.AutomationProperties.GetName(b)?.Contains(role)==true);
                    Tap("OrgCandidates");
                    Check(Choice("Produção")>=0 && Choice("Pesquisa")>=0,"distinguish names by role");
                    Tap("ChooseHuman",Choice("Produção"));
                    Check(Shows("Clara · Produção"),"role in confirmation");
                    withdraw(); // Add another person with the same name and role during confirmation.
                    Tap("ConfirmHuman");
                    await Wait(()=>Has("OrgCandidates") && Shows("Confira a equipe"),"roster changed, no write");
                    Tap("OrgCandidates");
                    Get<TextBox>("FindCandidate").Text="produção";
                    await Wait(()=>Named<TextBlock>("Candidate").Count()==2 && !Has("ChooseHuman") && Shows("mesmo nome") && Shows("Altere a busca"),"ambiguous even when filtered");
                    await Shot("315-ambiguas");
                    Tap("CompareAgents");
                    Get<TextBox>("FindCandidate").Text="legendas";
                    await Wait(()=>Named<Button>("AgentProfile").Count()==1 && Shows("Revisora"),"discover by mission");
                    Tap("AgentProfile"); await Wait(()=>Has("OrgWork"),"profile"); view.Back();
                    await Wait(()=>Has("FindCandidate") && Get<TextBox>("FindCandidate").Text=="legendas" &&
                        Named<Button>("AgentProfile").Count()==1,"filtered return");
                    await Shot("316-busca");
                    Tap("OrgCandidates");
                    Get<TextBox>("FindCandidate").Text="pesquisa";
                    await Wait(()=>Named<Button>("ChooseHuman").Count()==1 && Choice("Pesquisa")==0,"unambiguous option");
                    Tap("ChooseHuman"); await Shot("317-confirmar");
                    Tap("ConfirmHuman");
                    await Wait(()=>Has("OrgNotice") && Shows("Responsável confirmado · Clara · Pesquisa"),"confirmed by id");
                    await Shot("318-atribuida");
                    view.Back(); await Wait(()=>Has("OrgPeople"),"board"); view.Back(); view.Back();
                    Check(Get<TextBox>("Draft").Text=="Verificar créditos","draft preserved");
                    return;
                }
                if(scenario=="--agent-workload")
                {
                    bool Shows(string text)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>
                        t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
                    Tap("CompareAgents");
                    Check(Has("AgentProfile") && Shows("3 missões abertas aqui · 1 em espera") && !Has("OrgAssign"),"full workload offered");
                    await Shot("298-comparar"); Tap("AgentProfile");
                    await Wait(()=>Named<Button>("OrgWork").Count()==3,"all three missions");
                    Check(Shows("Nenhuma ferramenta configurada") && Shows("Sem provedor") && !Shows("Não exibir"),"authorized profile");
                    await Shot("299-perfil");
                    Tap("OrgWork",Named<Button>("OrgWork").ToList().FindIndex(b=>
                        Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Revisar legendas.")==true));
                    await Wait(()=>Has("AgentRun") && Shows("Aguarda etapa"),"dependent mission");
                    Check(!Has("AssignedProfile") && Shows("Nenhuma execução registrada"),"no loop or dispatch");
                    view.Back(); await Wait(()=>Has("OrgWork"),"profile again");
                    view.Back(); await Wait(()=>Has("AgentProfile") && Shows("Montar exposição"),"return to comparison");
                    view.Back(); await Wait(()=>Has("OrgPeople"),"missions");
                    Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                        Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Revisar legendas.")==true));
                    await Wait(()=>Has("AssignedProfile"),"assignee link");
                    await Shot("300-responsavel"); Tap("AssignedProfile");
                    await Wait(()=>Has("OrgWork"),"assigned profile");
                    withdraw(); Tap("BoardRefresh");
                    await Wait(()=>Shows("Lista de ferramentas indisponível"),"withdrawn inventory");
                    Check(!Shows("Nenhuma ferramenta configurada") && Shows("Execução sem confirmação") && !Shows("Sem execução registrada"),"no stale tool or execution claim");
                    await Shot("301-retirada");
                    view.Back(); await Wait(()=>Has("AssignedProfile") && Shows("Revisar legendas"),"original assignment");
                    view.Back(); await Wait(()=>Has("OrgPeople"),"board");
                    view.Back(); view.Back();
                    Check(Get<TextBox>("Draft").Text=="Verificar créditos","draft intact");
                    return;
                }
                Tap("OrgCandidates");
                var rows=Named<TextBlock>("Candidate").Select(t=>t.Text!).ToArray();
                Check(rows.Length==2 && rows.Any(t=>t.Contains("Clara") && t.Contains("Selecionar fotos")) &&
                    rows.Any(t=>t.Contains("Davi") && t.Contains("Curadoria") && t.Contains("Coordenação")) &&
                    !Has("OrgAssign"),"only humans in this chat, roles merged, visible assignments");
                if(scenario=="--assign-human")
                {
                    Tap("ChooseHuman"); view.Back();
                    Check(Has("ChooseHuman") && !Has("ConfirmHuman"),"back without assignment");
                    Tap("ChooseHuman"); Tap("CancelHuman");
                    Check(Has("ChooseHuman") && !Has("ConfirmHuman"),"selection cancelled");
                    Tap("ChooseHuman");
                    await Shot("210-confirmar");
                    Tap("ConfirmHuman");
                    await Wait(()=>Has("OrgNotice") && Get<TextBlock>("OrgNotice").Text!.Contains("Clara"),"confirmed from fresh read");
                    Check(!Has("OrgCandidates") && Get<TextBlock>("OrgStatus").Text!.Contains("Pronta"),"assignment only");
                    await Shot("211-atribuida");
                    view.Back(); await Wait(()=>Has("OrgPeople"),"board");
                    view.Back(); view.Back();
                    Check(Get<TextBox>("Draft").Text=="Verificar créditos","conversation draft");
                    await Shot("212-rascunho");
                    return;
                }
                if(scenario=="--agent-options")
                {
                    Tap("CompareAgents");
                    var options=Named<TextBlock>("AgentOption").Select(t=>t.Text!).ToArray();
                    Check(options.Length==2 && options.Any(t=>t.Contains("Revisora · Sem provedor")) &&
                        options.Any(t=>t.Contains("Pesquisa · Agente inativo")) && !Has("ChooseHuman") && !Has("Candidate"),
                        "home organization only, no human command for agents");
                    await Shot("217-agentes");
                    Tap("AgentWork");
                    await Wait(()=>Has("AgentSetup") && Get<TextBlock>("OrgStatus").Text!.Contains("Aguarda"),"open pending work");
                    view.Back();
                    await Wait(()=>Has("AgentOption") && Has("AgentWork"),"back to comparison");
                    Tap("OrgCandidates"); Check(Has("Candidate") && !Has("AgentOption"),"switch to people");
                    Tap("CompareAgents");
                    withdraw(); Tap("BoardRefresh");
                    await Wait(()=>Has("OrgStatus") && !Has("CompareAgents") && !Has("AgentOption") && !Has("OrgCandidates"),"revoked comparison");
                    view.Back(); await Wait(()=>Has("OrgPeople"),"board");
                    view.Back(); view.Back();
                    Check(Get<TextBox>("Draft").Text=="Verificar créditos","draft after comparison");
                    return;
                }
                await Shot("209-candidatos");
                withdraw(); Tap("BoardRefresh");
                await Wait(()=>Has("OrgStatus") && !Has("OrgCandidates") && !Has("Candidate"),"withdrawn");
            });
            view.Dispose(); window.Close();
            Console.WriteLine(scenario=="--team-choice" ? "PASS SQLite HTTP 360dp: same-name candidates, role collision during confirmation stopped, search by mission and return, unique principal confirmed after receipt loss, draft preserved, zero jobs" : scenario=="--agent-workload" ? "PASS 360dp SQLite HTTP comparison and assignee to scoped profile, all three missions, dependency, no execution, revoked tools, return and chat draft" : scenario=="--rename-open" ? "PASS 360dp open title: direct grant, back, draft across unrelated refresh, lost reply, read back, revoked save and replay, draft preserved, idempotence, key conflict, assigned rejected, one concurrent winner, zero jobs" : scenario=="--agent-options" ? "PASS 360dp agent comparison: direct grant, home scope, disabled, no provider, human separation, withdrawal, draft preserved, no assignment or jobs" : scenario=="--assign-human" ? "PASS 360dp human: cancel, confirm, lost reply, read-back, draft, replay, grant revoked, nonparticipant and agent excluded, version conflict, one concurrent winner, zero jobs" : "PASS 360dp candidates over HTTP: read alone hidden, direct grant, human participants only, merged roles, existing work, withdrawal, mission unchanged, zero jobs");
            return true;
        }
        if(scenario=="--management-host")
        {
            window.Width=360; window.Height=704;
            await lab.CheckHost(async (select, endWrite, endRead)=>{
                Tap("Connect");
                await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                Check(!Has("ConversationWork"),"no unsupported shortcut"); Tap("RoomInfo");
                Check(Has("ManagementUnavailable") && !Has("OrgOpen"),"no management profile");
                view.Back();
                selected=select;
                Tap("RoomInfo"); view.Back();
                Get<TextBox>("Draft").Text="Conferir as fotos";
                store.FailWrite=true; Tap("ConversationWork");
                Check(Has("RoomInfo") && Get<TextBox>("Draft").Text=="Conferir as fotos","failed checkpoint stays in conversation");
                store.FailWrite=false;
                await Shot("276-trabalho"); Tap("ConversationWork");
                await Wait(()=>Has("OrgMission"),"direct access");
                await Shot("277-missoes");
                Tap("OrgPeople"); await Wait(()=>Has("OrgMember"),"team"); view.Back();
                await Wait(()=>Has("OrgMission"),"list"); Tap("OrgMission");
                await Wait(()=>Has("OrgStatus"),"expanded"); view.Back();
                await Wait(()=>Has("OrgPeople"),"list"); view.Back();
                Check(Has("RoomInfo") && Get<TextBox>("Draft").Text=="Conferir as fotos","direct back");
                Tap("ConversationWork");
                await Wait(()=>Has("OrgCreateMission"),"authorized creation");
                endWrite(); Tap("BoardRefresh");
                await Wait(()=>Has("OrgPeople") && !Has("OrgCreateMission") && Has("OrgMission"),"read preserved");
                await Shot("207-consulta");
                endRead();
                await Wait(()=>Has("ManagementUnavailable") && !Has("OrgOpen"),"revoked management");
                var status=Get<TextBlock>("ManagementUnavailable");
                Check(status.Text!.Contains("encerrado") && Avalonia.Automation.AutomationProperties.GetLiveSetting(status)
                    ==Avalonia.Automation.AutomationLiveSetting.Polite,"revocation notice");
                await Shot("208-encerrada");
                view.Back();
                Check(Has("RoomInfo") && Get<TextBox>("Draft").IsEnabled && !Has("ConversationWork") && Get<TextBox>("Draft").Text=="Conferir as fotos","conversation retained");
            });
            view.Dispose(); window.Close();
            Console.WriteLine("PASS management-host 360dp: inactive, isolated, profile selection, wrong account, read only, create available, writer ended, reader ended, chat retained, zero jobs");
            return true;
        }
        if(scenario=="--host-binding")
        {
            window.Width=360;
            window.Height=704;
            bool Shown(string part)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(part)==true);
            async Task Chat()
            {
                await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
                Get<TextBox>("Search").Text="fotografia";
                Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
            }
            lab.SwitchCase();
            Check(!sessionEnd.CanBeCanceled,"no adapter before sign-in");
            Tap("Connect"); await Chat();
            Tap("RoomInfo");
            Check(Has("ManagementUnavailable") && !Has("OrgOpen") && sessionEnd.CanBeCanceled,"messages only");
            await Shot("191-sem-gestao");
            Tap("WorkPlan");
            Get<TextBox>("PlanName").Text="Minhas anotações";
            Tap("SavePlan"); view.Back(); view.Back();
            adapterReady=true;
            Tap("RoomInfo"); Tap("OrgOpen");
            await Wait(()=>Has("OrgMission"),"adapter bound");
            Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Revisar catálogo.")==true));
            await Wait(()=>Has("OrgEditMission"),"allowed");
            Check(Shown("Aguarda etapa"),"waiting");
            Tap("OrgEditMission");
            await Wait(()=>Has("OrgTomorrow"),"edit");
            Tap("OrgTomorrow"); Tap("OrgSave");
            await Wait(()=>Shown("Vence amanhã") && Has("OrgStatus"),"confirmed change");
            await Shot("192-missao");
            view.SetActive(false);
            Check(!Has("OrgStatus") && !store.ReadDrafts()!.Contains("Oficina do bairro"),"no cached projection");
            view.Dispose();
            Check(sessionEnd.IsCancellationRequested,"adapter lifetime ended");
            // Only the fixture's human actors operate while the client is closed.
            lab.ReviewerReady();
            await lab.Respond(OrgOp.Submit,title:"Catálogo",detail:"Fichas assinadas",self:true);
            await lab.Respond(OrgOp.Accept);
            view=Open(); window.Content=view; await Chat();
            Check(!sessionEnd.IsCancellationRequested && Has("ResumeMission"),"fresh session and destination");
            Tap("ResumeMission");
            await Wait(()=>Has("OrgStatus") && Get<TextBlock>("OrgStatus").Text=="Pronta para iniciar","fresh dependency");
            Check(Shown("Vence amanhã") && lab.Queued==0,"persisted deadline, no execution");
            await Shot("193-retomada");
            view.Back(); await Wait(()=>Has("OrgMission"),"board");
            view.Back(); Tap("WorkPlan");
            Check(Shown("Minhas anotações"),"separate plan");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp messages-only, private plan, late session adapter, authorized edit, suspend and dispose, human acceptance in fixture while client closed, fresh dependency read, zero jobs");
            return true;
        }
        if(scenario is "--start" or "--versions")
        {
            window.Width=360;
            window.Height=704;
            bool Shown(string part)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(part)==true);
            async Task OpenBoard()
            {
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"group");
                Tap("RoomInfo");
                await Wait(()=>Has("OrgOpen"),"organization link");
                Tap("OrgOpen");
                await Wait(()=>Has("OrgCreateMission"),"organization");
            }
            async Task Restart()
            {
                view.Dispose();
                lab.ReloadStart();
                view=Open();
                window.Content=view;
                await Wait(()=>Named<Button>("Conversation").Count()==1,"reopen roster");
                Tap("Conversation");
                await OpenBoard();
            }
            Tap("Connect");
            await Wait(()=>Has("NewRoom") && Get<Button>("NewRoom").IsEnabled,"empty inbox");
            Check(lab.Rooms==0 && !Has("Conversation"),"zero rooms");
            await Shot("168-vazio");
            Tap("EmptyNewRoom");
            await Wait(()=>Has("OrgStart"),"opt in");
            Tap("OrgStart");
            Check(!Get<Button>("OrgStartSave").IsEnabled && Shown("Só você"),"no name");
            Get<TextBox>("OrgStartName").Text="Ateliê Aurora";
            await Shot("169-criacao");
            Tap("OrgStartSave");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"first conversation");
            Check(lab.Rooms==1 && !Has("Body"),"empty chat");
            Get<TextBox>("Draft").Text="Preparar a abertura";
            await Shot("170-conversa");
            await OpenBoard();
            await Shot("171-organizacao");
            Check(Shown("Ateliê Aurora") && Shown("Nenhuma missão em aberto.") && !Has("OrgMission"),"empty organization");
            if(scenario=="--start")
            {
                Tap("OrgCreateMission");
                await Wait(()=>Has("OrgSave"),"first mission");
                Get<TextBox>("OrgName").Text="Selecionar obras";
                Get<TextBox>("OrgDetail").Text="Lista revisada";
                Tap("OrgSave");
                await Wait(()=>Has("OrgTimeline"),"mission saved");
                await Restart();
                Check(Shown("Selecionar obras") && Shown("Ateliê Aurora") && lab.Rooms==1 && lab.Queued==0,"persisted");
                await Shot("172-retomada");
                view.Back(); view.Back();
                await Wait(()=>Has("Draft"),"draft");
                Check(Get<TextBox>("Draft").Text=="Preparar a abertura","draft survived");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp empty inbox, single local organization and blank group, first mission and draft restored with fresh host, zero jobs");
                return true;
            }
            else
            {
                async Task Profile()
                {
                    Tap("OrgPeople");
                    await Wait(()=>Named<Button>("OrgMember").Count()==2,"agent visible");
                    Tap("OrgMember",Named<Button>("OrgMember").ToList().FindIndex(b=>
                        Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Curadora.")==true));
                    await Wait(()=>Has("OrgProfile"),"profile");
                }
                async Task Edit()
                {
                    Tap("OrgProfile");
                    await Wait(()=>Has("OrgDetail"),"edit");
                }
                async Task SaveVersion(int n)
                {
                    Tap("OrgSave");
                    await Wait(()=>Has("OrgNotice") && Shown("Instruções v"+n),"version "+n);
                }
                Tap("OrgPeople");
                await Wait(()=>Has("OrgCreateAgent"),"add agent");
                Tap("OrgCreateAgent");
                await Wait(()=>Has("OrgDetail"),"new agent");
                const string first="Conferir autoria de cada foto.",second="Conferir autoria e data.",third="Revisar data e autorização.";
                Get<TextBox>("OrgName").Text="Curadora";
                Get<TextBox>("OrgDetail").Text=first;
                await SaveVersion(1);
                view.Back();
                await Wait(()=>Has("OrgPeople"),"main");
                await Profile();
                await Edit();
                Get<TextBox>("OrgDetail").Text=second;
                await SaveVersion(2);
                await Edit();
                Get<TextBox>("OrgDetail").Text=third;
                Get<TextBox>("OrgModel").Text="preferência local";
                await SaveVersion(3);
                await Edit();
                Tap("OrgCompare");
                await Wait(()=>Has("OrgVersion"),"history");
                var list=Get<ComboBox>("OrgVersion");
                Check(list.Items.Count==2 && Shown(second) && Shown(third),"compare latest");
                list.SelectedIndex=1;
                Check(Shown(first) && !Get<Button>("OrgSave").IsEnabled,"initial text");
                await Shot("173-comparar");
                Tap("OrgUseVersion");
                Check(Get<TextBox>("OrgDetail").Text==first && Shown("Texto da v1 carregado") && Get<Button>("OrgSave").IsEnabled,"staged");
                await Shot("174-reaplicar");
                await SaveVersion(4);
                await Restart();
                await Profile();
                Check(Shown("Instruções v4") && Shown(first) && Shown("preferência local"),"current saved");
                await Shot("175-restaurada");
                await Edit();
                Tap("OrgCompare");
                await Wait(()=>Has("OrgVersion"),"four versions");
                var history=Get<ComboBox>("OrgVersion");
                Check(history.Items.Count==3 && Shown(third),"v3 retained");
                history.SelectedIndex=1;
                Check(Shown(second),"v2 retained");
                history.SelectedIndex=2;
                Check(Shown(first) && !Get<Button>("OrgUseVersion").IsEnabled,"same content");
                Get<TextBox>("OrgDetail").Text="Em edição";
                history.SelectedIndex=0;
                Check(!Get<Button>("OrgUseVersion").IsEnabled && lab.Queued==0,"preserve pending edits");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp compare v1/v2 with v3, reapply v1 as v4, reopen all versions and current model, unchanged or pending text preserved, zero jobs");
                return true;
            }
        }
        if(scenario=="--paged-work")
        {
            window.Width=360; window.Height=704;
            bool Shown(string text)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
            await lab.RosterPages(async (factory,change,revoke)=>{
                selected=factory;
                Tap("Connect"); await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"inbox");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("ConversationWork"),"room"); Get<TextBox>("Draft").Text="Conferir edição";
                Tap("ConversationWork"); await Wait(()=>Has("OrgPeople"),"team"); Tap("OrgPeople");
                await Wait(()=>Has("RosterNext"),"paginated directory");
                Tap("RosterNext"); Check(Shown("21–40"),"stable visual page");
                Tap("OrgMember"); await Wait(()=>Has("OrgScroll") && !Has("OrgFindPerson") && Shown("Apoio 0021"),"page two profile");
                view.Back(); await Wait(()=>Has("RosterNext") && Shown("21–40"),"page two restored");
                await Shot("323-pagina");
                Get<TextBox>("OrgFindPerson").Text="zelia";
                await Wait(()=>Named<Button>("OrgMember").Count()==1 && Shown("Conferir catálogo"),"last owner searchable");
                Tap("OrgMember"); await Wait(()=>Has("OrgWork"),"last owner's work");
                await Shot("324-responsavel"); view.Back();
                await Wait(()=>Has("OrgFindPerson") && Get<TextBox>("OrgFindPerson").Text=="zelia" && Has("OrgMember"),"origin");
                await Shot("325-retorno"); view.Back(); await Wait(()=>Has("OrgMission"),"board");
                Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Diagramação.")==true));
                await Wait(()=>Has("OrgCandidates"),"write probe above 100"); Tap("OrgCandidates");
                Check(Shown("mesmo nome") && Named<Button>("ChooseHuman").Count()==2,"homonyms blocked");
                Tap("ChooseHuman",1); Check(Shown("Zélia"),"selected last principal");
                change(); Tap("ConfirmHuman");
                await Wait(()=>Shown("Confira a nova função em Pessoas"),"role change prevents write");
                await Shot("326-funcao"); Tap("OrgCandidates"); Tap("ChooseHuman",1);
                revoke(); Tap("ConfirmHuman");
                await Wait(()=>Has("OrgUnavailable") && !Has("ConfirmHuman"),"revocation during page read");
                Check(!Get<ScrollViewer>("OrgScroll").GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("Zélia")==true) &&
                    !Shown("Edição") && !Shown("Curadoria") && !Has("ChooseHuman"),"no roster or assignment controls");
                await Shot("327-revogacao"); view.Back();
                await Wait(()=>Has("Draft"),"conversation");
                Check(Get<TextBox>("Draft").Text=="Conferir edição","draft intact");
                view.Dispose(); window.Close();
            });
            Console.WriteLine("PASS 360dp SQLite HTTP: 1104 members, 1238/1239 missions, invalidation and clean restart, stable order, last assignee, homonyms, return, role change, revocation between pages, no work");
            return true;
        }
        if(scenario=="--agent-evidence")
        {
            window.Width=360; window.Height=704;
            bool Shown(string text)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
            await lab.EvidenceJourney(async (factory,accept,revoke)=>{
                selected=factory;
                Tap("Connect"); await Wait(()=>Has("Conversation"),"inbox");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("ConversationWork"),"room"); Tap("ConversationWork");
                await Wait(()=>Has("OrgMission"),"board");
                Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Ficha da exposição.")==true));
                await Wait(()=>Has("OpenResult"),"result"); Tap("OpenResult");
                await Wait(()=>Has("ResultCompare") && Shown("Abertura em março") && Shown("Abertura em 8 de março"),"comparison");
                Check(!Has("OrgAccept") && !Has("OrgReturn"),"no write capability");
                await Shot("312-comparacao");
                await accept(); Tap("BoardRefresh");
                await Wait(()=>Shown("Entrega aceita por você") && Shown("v2 · Aceita"),"receipt");
                await Shot("313-recibo");
                revoke(); Tap("BoardRefresh");
                await Wait(()=>Has("ResultUnavailable") && !Shown("Abertura em") && !Has("ResultCompare"),"redacted");
                await Shot("314-revogada");
                view.Dispose(); window.Close();
            });
            Console.WriteLine("PASS worker + SQLite + HTTP 360dp: partial hidden, scope isolated, v1/v2 verified, stale acceptance refused, receipt replay, revocation, two executions only");
            return true;
        }
        if(scenario=="--partial-agent")
        {
            window.Width=360;window.Height=704;
            await lab.PartialAgent(async ()=>{
                Tap("Connect"); await Wait(()=>Has("Conversation"),"inbox");
                Get<TextBox>("Search").Text="fotografia";Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                Tap("RoomInfo");Tap("OrgOpen");await Wait(()=>Has("OrgArchive"),"archive");
                Tap("OrgArchive");
                bool TextOnPage(string value)=>view.GetLogicalDescendants().OfType<TextBlock>()
                    .Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(value)==true);
                void Pick(string title)=>Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(title+".")==true));
                Pick("Conferir impressão");
                await Wait(()=>TextOnPage("Ação sem confirmação"),"uncertain effect");
                Check(!Has("OrgRecover") && !TextOnPage("Ficha.txt"),"no blind retry");
                await Shot("343-incerta");
                view.Back();await Wait(()=>Has("OrgMission"),"archive again");
                Pick("Editar catálogo");await Wait(()=>Has("OrgRecover"),"confirmed partial output");
                Check(TextOnPage("Arquivo registrado") && !TextOnPage("Ficha.txt"),"metadata only");
                await Shot("344-parcial");
                Tap("OrgRecover"); await Wait(()=>Has("OrgSave"),"review transfer");
                Check(!TextOnPage("antes de usar ferramentas"),"no false claim");
                await Shot("345-troca");
                Tap("OrgSave");await Wait(()=>Has("OrgSubmit"),"take over");
                Tap("OrgSubmit");await Wait(()=>Has("OrgName"),"new work");
                Get<TextBox>("OrgName").Text="Conferi o índice.";
                Get<TextBox>("OrgDetail").Text="Folha de conferência.";
                Tap("OrgSave");await Wait(()=>Has("OrgNotice") && !Has("OrgSave"),"human submission");
            });
            Console.WriteLine("PASS 360dp SQLite: uncertain effect isolated, confirmed artifact retained, late response fenced, revoked grant rejected, one human submission, no replay");
            view.Dispose();window.Close();
            return true;
        }
        if(scenario=="--recover-agent")
        {
            window.Width=360; window.Height=704;
            store.Journal=copyPath;
            async Task OpenGroup()
            {
                await Wait(()=>Has("Conversation"),"inbox");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"room");
                Tap("RoomInfo"); Tap("OrgOpen");
                await Wait(()=>Has("OrgMission"),"board");
            }
            void PickMission(string title)
            {
                var index=Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(title+".")==true);
                Check(index>=0,"mission "+title);
                Tap("OrgMission",index);
            }
            await lab.RecoverAgent(async ()=>{
                Tap("Connect"); await OpenGroup();
                PickMission("Publicar índice");
                await Wait(()=>Has("OrgDependency"),"upstream"); Tap("OrgDependency");
                await Wait(()=>Has("OrgRecover"),"take over");
                Check(!Has("OrgAssign") && !Has("OrgEditMission"),"no general edit");
                await Shot("339-falha");
                Tap("OrgRecover"); await Wait(()=>Has("OrgSave"),"confirm");
                await Shot("340-assumir");
                Tap("OrgSave"); await Wait(()=>Has("OrgSubmit"),"human responsibility");
            },async ()=>{
                view.SetActive(false);view.Dispose();
                var token=store.Load();store=new Device{Journal=copyPath};store.Save(token);
                view=Open();window.Content=view;
                await OpenGroup();
                PickMission("Preparar ficha");
                await Wait(()=>Has("OrgSubmit"),"reopened assignment");
                Tap("OrgTimeline"); await Wait(()=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>
                    t.IsEffectivelyVisible && t.Text?.Contains("Missão assumida após falha")==true),"recovery history");
                await Shot("342-atividade");
                view.Back(); await Wait(()=>Has("OrgSubmit"),"return from history");
                Tap("OrgSubmit");await Wait(()=>Has("OrgName"),"evidence");
                Get<TextBox>("OrgName").Text="Ficha conferida.";
                Get<TextBox>("OrgDetail").Text="Registro do acervo.";
                Tap("OrgSave");await Wait(()=>Has("OrgNotice") && !Has("OrgSave"),"review");
                Check(!Has("OrgAccept"),"no own review");
                await Shot("341-revisao");
            });
            view.Dispose();window.Close();File.Delete(copyPath);
            Console.WriteLine("PASS 360dp SQLite failed agent, partial effect excluded, stale and revoked grants, human recovery, restart after member removal, history, evidence, separate authorized review, one successor and message");
            return true;
        }
        if(scenario=="--handover")
        {
            window.Width=360; window.Height=704;
            await lab.Handover(async (select,finish,recover,complete,withdraw)=>{
                selected=select;
                Tap("Connect"); await Wait(()=>Has("Conversation"),"inbox");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"room");
                Get<TextBox>("Draft").Text="Minha nota";
                Tap("RoomInfo"); Tap("OrgOpen");
                async Task Mission(string title)
                {
                    await Wait(()=>Has("OrgMission"),"board");
                    var index=Named<Button>("OrgMission").ToList().FindIndex(b=>
                        Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(title+".")==true);
                    Check(index>=0 && !Named<Button>("OrgMission").Any(b=>
                        Avalonia.Automation.AutomationProperties.GetName(b)?.Contains("Não exibir")==true),"only scoped missions");
                    Tap("OrgMission",index); await Wait(()=>Has("AgentRun"),"agent status");
                }
                await Mission("Conferir créditos");
                Check(Get<TextBlock>("OrgStatus").Text!.Contains("Bloqueada · Dependências concluídas") &&
                    Get<TextBlock>("AgentSetup").Text!.Contains("inativo") &&
                    Get<TextBlock>("AgentRun").Text!.Contains("Nenhuma execução"),"inactive successor");
                await Shot("307-bloqueio"); view.Back();
                await Mission("Revisar imagens");
                Check(Get<TextBlock>("AgentRun").Text!.Contains("fila",StringComparison.OrdinalIgnoreCase),"queued successor");
                await Shot("308-liberada");
                await finish();
                Tap("BoardRefresh"); await Wait(()=>Has("AgentRun") && Get<TextBlock>("AgentRun").Text!.Contains("conclu",StringComparison.OrdinalIgnoreCase),"finished");
                await Shot("309-entrega");
                await recover(async ()=>{
                    view.Back();
                    await Mission("Conferir créditos");
                    Tap("BoardRefresh");
                    await Wait(()=>Has("RecoveryHint"),"active but blocked");
                    Check(Get<TextBlock>("OrgStatus").Text!.Contains("Bloqueada"),"explicit resumption needed");
                    await Shot("309b-reativada");
                    view.Back();
                    await Mission("Revisar imagens");
                });
                Tap("BoardRefresh");
                await Wait(()=>Has("OrgStatus") && Get<TextBlock>("OrgStatus").Text!.Contains("Aceite aguarda"),"late dependency");
                await Shot("310-etapa");
                complete(); Tap("BoardRefresh");
                await Wait(()=>Has("OrgStatus") && Get<TextBlock>("OrgStatus").Text!.Contains("Concluída"),"accepted");
                await Shot("311-concluida");
                withdraw(); Tap("BoardRefresh");
                await Wait(()=>Has("AgentRun") && Get<TextBlock>("AgentRun").Text!.Contains("sem confirmação"),"access withdrawn");
                view.Back(); await Wait(()=>Has("OrgPeople"),"return"); view.Back(); view.Back();
                Check(Get<TextBox>("Draft").Text=="Minha nota","draft");
                view.Dispose(); window.Close();
            });
            Console.WriteLine("PASS 360dp HTTP SQLite worker: accepted once, suspended branch blocked, cancelled branch untouched, explicit recovery, late dependency, stale approval denied, protected author, four deliveries, grants withdrawn, no echo");
            return true;
        }
        if(scenario=="--context-tools")
        {
            window.Width=360; window.Height=704;
            await lab.QueryProfiles(async (factory,withdraw,checkHuman)=>{
                selected=factory;
                bool HasText(string text)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text==text);
                Tap("Connect"); await Wait(()=>Has("Conversation"),"rooms");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                Get<TextBox>("Draft").Text="Minha nota";
                Tap("RoomInfo"); Tap("OrgOpen"); await Wait(()=>Has("OrgPeople"),"board");
                Tap("OrgPeople"); await Wait(()=>Has("OrgFindPerson"),"members");
                Get<TextBox>("OrgFindPerson").Text="Clara"; Tap("OrgMember");
                await Wait(()=>Has("OrgWork"),"human profile"); checkHuman();
                view.Back(); await Wait(()=>Has("OrgFindPerson"),"back from human");
                Get<TextBox>("OrgFindPerson").Text="Pesquisa"; Tap("OrgMember");
                await Wait(()=>HasText("Consultar organização"),"profile queries");
                Check(HasText("Consultar missão") && !Has("OrgRemoveTools"),"read only");
                await Shot("272-consultas");
                withdraw(); Tap("BoardRefresh");
                await Wait(()=>HasText("Lista de ferramentas indisponível"),"withdrawal");
                Check(!HasText("Consultar missão"),"withdrawn list hidden");
                await Shot("273-retirada");
                for(int step=0;step<4 && !Has("Draft");step++) { view.Back(); await Task.Delay(80); }
                Check(Get<TextBox>("Draft").Text=="Minha nota","draft retained");
                view.Dispose(); window.Close();
            });
            Console.WriteLine("PASS 360dp SQLite HTTP no human header, one profile, explicit direct read, scoped booleans only, other org and unsupported names omitted, withdrawal, return to draft, no jobs");
            return true;
        }
        if(scenario=="--profile-tools")
        {
            lab.ToolProfiles();
            window.Width=360; window.Height=704;
            bool VisibleText(string value)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text==value);
            Tap("Connect"); await Wait(()=>Has("Conversation"),"rooms");
            Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
            await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"room");
            Get<TextBox>("Draft").Text="Minha anotação";
            Tap("RoomInfo"); Tap("OrgOpen"); await Wait(()=>Has("OrgPeople"),"organization");
            Tap("OrgPeople"); await Wait(()=>Has("OrgFindPerson"),"directory");
            Get<TextBox>("OrgFindPerson").Text="Consultar missão";
            Check(Named<Button>("OrgMember").Count()==2 && !VisibleText("Equipe externa"),"only two in scope");
            Get<TextBox>("OrgFindPerson").Text="Pesquisa"; Tap("OrgMember");
            await Wait(()=>Has("OrgRemoveTools"),"tools in profile");
            Check(VisibleText("Consultar missão") && VisibleText("Consultar organização"),"names");
            await Shot("268-perfil");
            Tap("OrgRemoveTools"); await Wait(()=>Has("KeepAccess"),"confirm"); await Shot("269-confirmar");
            Tap("KeepAccess"); await Wait(()=>Has("OrgRemoveTools"),"cancel"); Check(lab.Changes==0,"no changes");
            Tap("OrgRemoveTools"); await Wait(()=>Has("KeepAccess"),"review again"); Tap("OrgSave");
            await Wait(()=>VisibleText("Nenhuma ferramenta configurada") && Has("OrgNotice"),"empty profile");
            await Shot("270-removidas");
            Tap("BoardBack"); await Wait(()=>Has("OrgFindPerson"),"return");
            Get<TextBox>("OrgFindPerson").Text="Arquivo"; Tap("OrgMember");
            await Wait(()=>Has("OrgRemoveTools"),"other agent");
            Tap("OrgRemoveTools"); await Wait(()=>Has("KeepAccess"),"before withdrawal");
            lab.WithdrawTools(); Tap("OrgSave");
            await Wait(()=>VisibleText("Lista de ferramentas indisponível"),"withdrawn");
            Check(VisibleText("Remoção não autorizada.") && !Has("OrgRemoveTools") && !VisibleText("Consultar missão"),"authority lost");
            await Shot("271-indisponivel");
            lab.VerifyToolProfiles();
            for(int step=0;step<4 && !Has("Draft");step++) { view.Back(); await Task.Delay(80); }
            Check(Get<TextBox>("Draft").Text=="Minha anotação","composer retained");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp scoped tool search, blocked profile, explicit cancel and removal, withdrawal during confirmation, SQLite isolation, draft retained, no execution");
            return true;
        }
        if (scenario=="--restrict")
        {
            await lab.RestrictionCase();
            window.Width=360;
            window.Height=704;
            bool Shown(string part)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(part)==true);
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"roster");
            Get<TextBox>("Search").Text="fotografia";
            Tap("Conversation");
            await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
            Tap("RoomInfo"); Tap("OrgOpen");
            await Wait(()=>Has("OrgPeople"),"board");
            Check(Shown("saldo 0") && !Shown("USD"),"scoped budget");
            await Shot("71-limite");
            Tap("OrgPeople");
            await Wait(()=>Named<Button>("OrgAccess").Count()==2,"actions");
            Tap("OrgAccess");
            await Wait(()=>Has("OrgSave"),"confirm revoke");
            Check(Shown("Leitura de missões"),"action identified");
            await Shot("72-revogar");
            Tap("KeepAccess");
            await Wait(()=>Has("OrgAccess"),"dismiss");
            Check(lab.Changes==0,"back preserved access");
            Tap("OrgAccess");
            await Wait(()=>Has("OrgSave"),"confirm revoke");
            Tap("OrgSave");
            await Wait(()=>Named<Button>("OrgAccess").Count()==1,"reduced");
            Tap("OrgAccess");
            await Wait(()=>Has("OrgSave"),"tool list");
            Check(Shown("Consultar missão") && Shown("Consultar organização"),"exact tools");
            await Shot("73-ferramentas");
            Tap("OrgSave");
            await Wait(()=>Has("OrgNotice") && !Has("OrgAccess"),"tools removed");
            lab.CheckRestrictions();
            await lab.CheckRestrictedRetry();
            view.Dispose(); window.Close();
            Console.WriteLine("PASS own grant only, dismissal no effect, withdrawal plus removal of tools on inactive profile, zero budget preserved, no jobs");
            return true;
        }
        if (scenario is "--deliver" or "--review" or "--variants" or "--steps" or "--visual" or "--proof")
        {
            lab.DeliveryCase();
            window.Width=360;
            window.Height=704;
            bool Shown(string part)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(part)==true);
            async Task Form(string action)
            {
                Tap("Org"+action);
                await Wait(()=>Has("OrgSave") || Has("OrgNextChoice"),action);
            }
            async Task Saved(string result)
            {
                Tap("OrgSave");
                await Wait(()=>Has("OrgStatus") && Get<TextBlock>("OrgStatus").Text==result,"state "+result);
            }
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"roster");
            Get<TextBox>("Search").Text="fotografia";
            Tap("Conversation");
            await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"open group");
            Tap("RoomInfo"); Tap("OrgOpen");
            await Wait(()=>Named<Button>("OrgMission").Count()==4,"missions");
            if(scenario is "--visual" or "--proof")
            {
                OrgVariant Capture(string item,string file,string title,string source)
                {
                    byte[] bytes=File.ReadAllBytes(Samples(file));
                    return new OrgVariant(item,0,title,source,CaptureFile.Hash(bytes)){Upload=bytes};
                }
                void OpenCatalog()=>Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Revisar catálogo.")==true));
                if(scenario=="--proof")
                {
                    var a=Capture("Missões","61-gestao","Lista","6923cae4 · 61");
                    var b=Capture("Aceite","69-aceite","Entrega","6923cae4 · 69");
                    var c=Capture("Aceite","76-revisao","Ajuste","c5259b6c · 76");
                    await lab.Respond(OrgOp.Submit,self:true,items:[a,b]);
                    await lab.Respond(OrgOp.Return,detail:"Rever aceite.",picks:[new("Missões",1,"Manter lista"),new("Aceite",0,"")]);
                    await lab.Respond(OrgOp.Submit,self:true,items:[a with {Upload=null},c]);
                    await lab.Respond(OrgOp.Return,detail:"Rever lista.",picks:[new("Missões",0,""),new("Aceite",2,"Ok")]);
                    Tap("OrgMission");
                    await Wait(()=>Has("OrgSubmit"),"draft");
                    await Form("Submit");
                    Get<TextBox>("OrgName").Text="Minuta local";
                    view.Back();
                    await Wait(()=>Has("OrgTimeline"),"timeline entry");
                    Tap("OrgTimeline");
                    await Wait(()=>Named<Button>("OrgEvidence").Count()==2,"two rounds");
                    var scroll=Get<ScrollViewer>("OrgScroll");
                    await Wait(()=>scroll.Extent.Height-scroll.Viewport.Height>100,"scrollable");
                    scroll.Offset=new Avalonia.Vector(0,100);
                    await Shot("160-rodadas");
                    async Task ProofPage(int index,string first,string second,string absent)
                    {
                        Tap("OrgEvidence",index);
                        await Wait(()=>Named<Image>("OrgCapture").Count(i=>i.Source!=null)==2,"two images");
                        Check(Shown(first) && Shown(second) && !Shown(absent) && !Shown("Minuta local"),"exact versions");
                    }
                    await ProofPage(1,"6923cae4 · 61","6923cae4 · 69","c5259b6c · 76");
                    await Shot("161-primeira");
                    view.Back();
                    await Wait(()=>Has("OrgEvidence"),"back to activity");
                    Check(Get<ScrollViewer>("OrgScroll").Offset.Y==100,"position");
                    await ProofPage(0,"6923cae4 · 61","c5259b6c · 76","6923cae4 · 69");
                    Check(Shown("Missões · v1 mantida"),"carry");
                    await Shot("162-mantida");
                    Tap("OrgEvidenceBack");
                    view.Back();
                    await Wait(()=>Has("OrgSubmit"),"draft retained");
                    await Form("Submit");
                    Check(Get<TextBox>("OrgName").Text=="Minuta local","draft unchanged");
                    await Saved("Em revisão");
                    await lab.Respond(OrgOp.Accept,picks:[new("Missões",1,"Lista original"),new("Aceite",2,"")]);
                    Tap("OrgTimeline");
                    await Wait(()=>Named<Button>("OrgEvidence").Count()==4,"third round");
                    await ProofPage(0,"6923cae4 · 61","c5259b6c · 76","6923cae4 · 69");
                    Check(Shown("Lista original") && Shown("Missões · v1") && !Shown("Missões · v3") && lab.Queued==0,"picked version");
                    await Shot("163-aceita");
                    view.Back();
                    Tap("OrgEvidence",1);
                    await Wait(()=>Shown("Missões · v3"),"original submission");
                    Check(Shown("Minuta local") && !Shown("Lista original"),"sent vs accepted");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp three rounds, two stored images each, unchanged item, draft and scroll restored, accepted v1+v2 after v3, zero jobs");
                    return true;
                }
                Tap("OrgMission");
                await Wait(()=>Has("OrgSubmit"),"assignment");
                await Form("Submit");
                Get<TextBox>("OrgItem").Text="Missões";
                Get<TextBox>("OrgName").Text="Quadro";
                Get<TextBox>("OrgDetail").Text="6923cae4 · 61";
                Tap("OrgAttach");
                await Wait(()=>Named<Image>("OrgCapture").Any(i=>i.Source!=null),"load selected PNG");
                await Saved("Em revisão");
                await Wait(()=>Named<Image>("OrgCapture").Any(i=>i.Source!=null),"SQLite photo");
                await lab.Respond(OrgOp.Accept);
                await lab.Respond(OrgOp.Submit,"assigned",items:[
                    Capture("Missões","61-gestao","Lista","6923cae4 · 61"),
                    Capture("Aceite","69-aceite","Entrega","6923cae4 · 69")]);
                await lab.Respond(OrgOp.Return,"assigned",detail:"Mostrar ajustes.",self:true,
                    picks:[new("Missões",0,""),new("Aceite",0,"")]);
                await lab.Respond(OrgOp.Submit,"assigned",items:[
                    Capture("Missões","74-missoes","Revisões","c5259b6c · 74"),
                    Capture("Aceite","76-revisao","Ajuste","c5259b6c · 76")]);
                await lab.Respond(OrgOp.Return,"assigned",detail:"Comparar busca e impacto.",self:true,
                    picks:[new("Missões",2,"Manter lista"),new("Aceite",0,"")]);
                await lab.Respond(OrgOp.Submit,"assigned",items:[
                    Capture("Missões","82-busca","Busca","b556481d · 82"),
                    Capture("Aceite","83-impacto","Impacto","b556481d · 83")]);
                view.Back();
                await Wait(()=>Shown("Aguardando sua revisão"),"ready");
                OpenCatalog();
                await Wait(()=>Has("OrgAccept"),"review");
                await Form("Accept");
                await Wait(()=>Named<Image>("OrgCapture").Count(i=>i.Source!=null)==4,"two active pairs");
                Check(!Shown("6923cae4 · 61"),"older version archived");
                Tap("OrgOption",1);
                var comments=Named<TextBox>("OrgComment").ToArray();
                comments[0].Text="Lista mais clara";
                Named<Button>("OrgOption").First().BringIntoView();
                await Shot("85-missoes");
                Check(!Has("OrgSave") && Has("OrgNextChoice"),"pending navigates");
                Tap("OrgNextChoice");
                Tap("OrgZoom",1);
                await Shot("89-ampliada");
                Tap("OrgZoom",1);
                Tap("OrgOption",2);
                comments[1].Text="Mostra o impacto";
                comments[1].BringIntoView();
                Check(Shown("Missões v2") && Shown("Aceite v3"),"independent picks");
                await Shot("86-aceite");
                Tap("OrgExport");
                await Wait(()=>Get<Button>("OrgExport").Content?.ToString()=="Composição exportada","export");
                composition=saved.ToArray();
                using(var zip=new System.IO.Compression.ZipArchive(new MemoryStream(composition)))
                {
                    Check(zip.Entries.Count==3,"only selected captures");
                    foreach(var (entry,file) in new[]{("tela-1-v2.png","74-missoes"),("tela-2-v3.png","83-impacto")})
                    {
                        using var copy=new MemoryStream();
                        using var source=zip.GetEntry(entry)!.Open();
                        source.CopyTo(copy);
                        Check(copy.ToArray().SequenceEqual(File.ReadAllBytes(Samples(file))),"original capture");
                    }
                }
                if(Environment.GetEnvironmentVariable("MAI_FRAMES") is {} dir)
                    File.WriteAllBytes(Path.Combine(dir,"Composicao-Mai.zip"),composition);
                Tap("OrgBack");
                await Wait(()=>Has("OrgAccept"),"detail");
                view.Back();
                await Wait(()=>Has("OrgMission"),"board");
                view.Back();
                await Wait(()=>Has("OrgOpen"),"dismiss board");
                Tap("OrgOpen");
                await Wait(()=>Has("OrgMission"),"fresh board");
                OpenCatalog();
                await Wait(()=>Has("OrgAccept"),"review after reopen");
                await Form("Accept");
                Check(Shown("Missões v2") && Shown("Aceite v3"),"local draft restored");
                Tap("OrgImport");
                await Wait(()=>Shown("Missões v2") && Shown("Aceite v3"),"restored composition");
                Check(Named<TextBox>("OrgComment").Last().Text=="Mostra o impacto","restored note");
                await Shot("87-retomada");
                Tap("OrgBack");
                await Wait(()=>Has("OrgReturn"),"request another revision");
                await Form("Return");
                Get<TextBox>("OrgDetail").Text="Rever apenas o aceite";
                await Saved("Em andamento");
                await lab.Respond(OrgOp.Submit,"assigned",items:[
                    Capture("Missões","82-busca","Busca","b556481d · 82"),
                    Capture("Aceite","79-comparar","Comparação","b556481d · 79")]);
                Tap("BoardRefresh");
                await Wait(()=>Has("OrgAccept") && Shown("b556481d · 79"),"fourth delivery");
                await Form("Accept");
                Check(Shown("Missões v2") && Shown("Aceite pendente"),"only changed item pending");
                Tap("OrgImport");
                await Wait(()=>Get<Button>("OrgImport").Content?.ToString()=="Composição retomada","resume past round");
                Check(Shown("Missões v2") && Shown("Aceite pendente"),"import cannot override correction");
                Tap("OrgOption",3);
                Check(Shown("Missões v2") && Shown("Aceite v3"),"choose earlier image");
                await Saved("Concluída");
                view.Back();
                await Wait(()=>Has("OrgArchive"),"completed");
                Tap("OrgArchive");
                OpenCatalog();
                await Wait(()=>Named<Image>("OrgCapture").Count(i=>i.Source!=null)==2,"persisted pair");
                Check(Shown("c5259b6c · 74") && Shown("b556481d · 83") && Shown("Mostra o impacto") &&
                    !Shown("b556481d · 82") && !Shown("c5259b6c · 76"),"accepted exact choices");
                Named<Image>("OrgCapture").Last().BringIntoView();
                await Shot("88-concluida");
                Tap("OrgExport");
                await Wait(()=>Get<Button>("OrgExport").Content?.ToString()=="Composição exportada","export final choices");
                using(var finalZip=new System.IO.Compression.ZipArchive(new MemoryStream(saved.ToArray())))
                {
                    using var reader=new StreamReader(finalZip.GetEntry("composicao.json")!.Open());
                    var manifest=System.Text.Json.Nodes.JsonNode.Parse(reader.ReadToEnd())!;
                    Check(manifest["Accepted"]!.GetValue<bool>() && finalZip.Entries.Count==3 &&
                        finalZip.GetEntry("tela-1-v2.png")!=null && finalZip.GetEntry("tela-2-v3.png")!=null,"accepted export");
                }
                if(Environment.GetEnvironmentVariable("MAI_FRAMES") is {} finalDir)
                    File.WriteAllBytes(Path.Combine(finalDir,"Mai-Aceite.zip"),saved.ToArray());
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp PNG upload, 4 rounds, archived v1, independently selected v2/v3, original bytes in ZIP, close board, import across rounds, comments, accept, reopen SQLite and export final ZIP");
                return true;
            }
            if(scenario=="--steps")
            {
                lab.AddReviewSteps();
                await lab.Respond(OrgOp.Submit,title:"Seleção",detail:"Folha 1",self:true);
                await lab.Respond(OrgOp.Accept);
                await lab.Respond(OrgOp.Submit,"assigned","Catálogo com autoria","Prova impressa");
                Tap("BoardRefresh");
                await Wait(()=>Named<Button>("OrgMission").Count()==6,"linked steps");
                Tap("OrgMission");
                await Wait(()=>Named<Button>("OrgNext").Count()==2,"next steps visible");
                await Form("Accept");
                Check(Shown("Publicar catálogo · Pronta para iniciar") && Shown("Montar exposição · Ainda aguarda"),"distinct outcomes");
                await Shot("83-impacto");
                await Saved("Concluída");
                var next=Named<Button>("OrgNext").ToList();
                int IndexOf(string title)=>next.FindIndex(b=>Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(title)==true);
                Check(IndexOf("Montar exposição. Aguarda etapa")>=0,"other prerequisite still required");
                await Shot("84-etapas");
                Tap("OrgNext",IndexOf("Publicar catálogo. Pronta para iniciar"));
                await Wait(()=>Has("OrgSubmit") && Shown("Publicar catálogo"),"released step is actionable");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp impact preview matched SQLite, one step released, another still waiting, navigation to next submission");
                return true;
            }
            if(scenario=="--variants")
            {
                TextBox FieldAt(string key,int index)=>Named<TextBox>(key).ElementAt(index);
                void Mission(string title)=>Tap("OrgMission",Named<Button>("OrgMission").ToList()
                    .FindIndex(b=>Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(title+".")==true));
                Mission("Preparar catálogo");
                await Wait(()=>Has("OrgSubmit"),"author");
                await Form("Submit");
                Get<TextBox>("OrgItem").Text="Início";
                Get<TextBox>("OrgName").Text="Grade";
                Get<TextBox>("OrgDetail").Text="Folha A";
                Tap("OrgAddItem");
                FieldAt("OrgItem",1).Text="Detalhes";
                FieldAt("OrgName",1).Text="Ficha";
                FieldAt("OrgDetail",1).Text="Folha B";
                await Shot("78-itens");
                await Saved("Em revisão");
                await lab.Respond(OrgOp.Accept);
                await lab.Respond(OrgOp.Submit,"assigned",items:[
                    new("Início",0,"Grade","Prancha A"),new("Detalhes",0,"Ficha","Prancha B")]);
                view.Back();
                await Wait(()=>Shown("Aguardando sua revisão"),"ready");
                Mission("Revisar catálogo");
                await Wait(()=>Has("OrgReturn"),"review");
                await Form("Return");
                FieldAt("OrgComment",0).Text="Manter grade";
                Tap("OrgPending",1);
                Check(Shown("Detalhes pendente"),"return without selecting second item");
                FieldAt("OrgComment",1).Text="Mostrar autoria";
                Get<TextBox>("OrgDetail").Text="Rever créditos";
                await Saved("Em andamento");
                await lab.Respond(OrgOp.Submit,"assigned",items:[
                    new("Início",0,"Grade","Prancha A"),new("Detalhes",0,"Com autoria","Prancha C")]);
                Tap("BoardRefresh");
                await Wait(()=>Has("OrgAccept") && Shown("Prancha C"),"new evidence");
                await Form("Accept");
                Check(Shown("Início v1") && Shown("Detalhes pendente") && Shown("Mostrar autoria"),"kept choice and pending change");
                Check(!Has("OrgSave") && Has("OrgNextChoice"),"cannot accept pending");
                Tap("OrgNextChoice");
                Tap("OrgOption",2);
                Check(Shown("Detalhes v1"),"older version selectable");
                Tap("OrgOption",1);
                FieldAt("OrgComment",1).Text="Créditos conferidos";
                Tap("OrgBack");
                await Wait(()=>Has("OrgAccept"),"return");
                await Form("Accept");
                Check(Shown("Início v1") && Shown("Detalhes v2") && FieldAt("OrgComment",1).Text=="Créditos conferidos","draft choices");
                FieldAt("OrgComment",1).BringIntoView();
                await Shot("79-comparar");
                await Saved("Concluída");
                view.Back();
                await Wait(()=>Has("OrgArchive"),"list");
                Tap("OrgArchive");
                Mission("Revisar catálogo");
                await Wait(()=>Has("OrgHistory"),"read persisted choices");
                Check(Shown("Início · v1") && Shown("Detalhes · v2") && Shown("Créditos conferidos") &&
                    Shown("Prancha A") && Shown("Prancha C") && !Shown("Prancha B"),"exact final set");
                await Shot("80-combinacao");
                Tap("OrgHistory");
                Check(Shown("Prancha B") && Shown("Mostrar autoria"),"old proof and comment");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp two named items, changed item pending, older choice selectable, comments and evidence, reopened mixed acceptance and history");
                return true;
            }
            if(scenario=="--review")
            {
                void OpenMission(string title)
                {
                    var cards=Named<Button>("OrgMission").ToList();
                    Tap("OrgMission",cards.FindIndex(b=>Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(title+".")==true));
                }
                OpenMission("Preparar catálogo");
                await Wait(()=>Has("OrgSubmit"),"author");
                await Form("Submit");
                Get<TextBox>("OrgName").Text="Catálogo";
                Get<TextBox>("OrgDetail").Text="Folha 1";
                view.Back();
                await Wait(()=>Shown("Rascunho de entrega"),"unsent submission");
                await Form("Submit");
                Check(Get<TextBox>("OrgName").Text=="Catálogo" && Get<TextBox>("OrgDetail").Text=="Folha 1","restored result and proof");
                await Saved("Em revisão");
                await lab.Respond(OrgOp.Accept);
                await lab.Respond(OrgOp.Submit,"assigned","Seis fichas","Página 2");
                await lab.Respond(OrgOp.Submit,"photos","Fotos selecionadas","Folha 5");
                view.Back();
                await Wait(()=>Shown("Aguardando sua revisão") && Shown("2 em revisão"),"concurrent reviews");
                OpenMission("Revisar catálogo");
                await Wait(()=>Has("OrgReturn"),"review open");
                await Form("Return");
                Get<TextBox>("OrgDetail").Text="Inclua a autoria.";
                Tap("OrgBack");
                await Wait(()=>Shown("Rascunho"),"unsent note");
                view.Back();
                await Wait(()=>Has("OrgMission") && Shown("Rascunho"),"return to list");
                await Shot("74-missoes");
                OpenMission("Selecionar fotos");
                await Wait(()=>Has("OrgReturn"),"other mission");
                await Form("Return");
                Check(string.IsNullOrEmpty(Get<TextBox>("OrgDetail").Text),"note stays with its mission");
                Get<TextBox>("OrgDetail").Text="Marque a capa.";
                view.Back();
                await Wait(()=>Shown("Rascunho"),"second draft");
                view.Back();
                await Wait(()=>Has("OrgMission"),"back");
                OpenMission("Revisar catálogo");
                await Wait(()=>Has("OrgReturn"),"resume");
                await Form("Return");
                Check(Get<TextBox>("OrgDetail").Text=="Inclua a autoria.","restored note");
                await Shot("75-rascunho");
                await Saved("Em andamento");
                await lab.Respond(OrgOp.Submit,"assigned","Fichas assinadas","Página 3");
                Tap("BoardRefresh");
                await Wait(()=>Has("OrgAccept") && Shown("Página 3"),"second proof");
                await Form("Return");
                Check(string.IsNullOrEmpty(Get<TextBox>("OrgDetail").Text),"no stale draft");
                Get<TextBox>("OrgDetail").Text="Inclua a data.";
                await Saved("Em andamento");
                await lab.Respond(OrgOp.Submit,"assigned","Fichas assinadas e datadas","Página 4");
                Tap("BoardRefresh");
                await Wait(()=>Has("OrgAccept") && Shown("Página 4"),"third proof");
                await Form("Accept");
                Check(Shown("Inclua a data.") && Shown("Entrega 3"),"previous request with current proof");
                Tap("OrgOption");
                await Shot("76-revisao");
                await Saved("Concluída");
                Check(Shown("Entrega 3 aceita"),"receipt");
                view.Back();
                await Wait(()=>Has("OrgMission"),"closed list");
                Check(Shown("Rascunho de ajuste"),"other draft retained after decision");
                Tap("OrgArchive");
                OpenMission("Revisar catálogo");
                await Wait(()=>Has("OrgHistory"),"reopened decision");
                Tap("OrgHistory");
                Check(Shown("Inclua a data.") && Shown("Inclua a autoria.") && Shown("Página 4"),"two linked adjustments");
                await Shot("77-historico");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp author and reviewer drafts restored across two concurrent reviews, two adjustments, third submission accepted, history reopened");
                return true;
            }
            Tap("OrgMission");
            await Wait(()=>Has("OrgSubmit"),"assigned");
            await Form("Submit");
            Get<TextBox>("OrgName").Text="Catálogo com seis fotos.";
            Tap("OrgSave");
            await Wait(()=>Has("OrgProblem"),"evidence required");
            Get<TextBox>("OrgDetail").Text="Ficha 1, assinada.";
            Check(!Has("OrgProblem"),"cleared evidence error");
            await Shot("67-entrega");
            await Saved("Em revisão");
            Check(!Has("OrgAccept"),"cannot self-approve");
            await lab.Respond(OrgOp.Accept,denied:true,self:true);
            await lab.Respond(OrgOp.Return,detail:"Inclua a data do evento.");
            Tap("BoardRefresh");
            await Wait(()=>Has("OrgSubmit") && Shown("Inclua a data"),"returned");
            await Shot("68-ajuste");
            await Form("Submit");
            Check(Get<TextBox>("OrgName").Text=="Catálogo com seis fotos.","preserved result");
            Get<TextBox>("OrgName").Text="Catálogo de sábado, seis fotos.";
            await Saved("Em revisão");
            await lab.Respond(OrgOp.Accept);
            await lab.Respond(OrgOp.Submit,"assigned","Seis fichas completas.","Caderno de conferência.");
            view.Back();
            await Wait(()=>Has("OrgMission") && Get<Button>("OrgArchive").Content?.ToString()=="Histórico · 1","peer accepted, next step ready");
            Tap("OrgMission");
            await Wait(()=>Has("OrgReturn") && Shown("Seis fichas"),"peer submitted");
            await Form("Return");
            Get<TextBox>("OrgDetail").Text="Confirme as autorizações.";
            await Saved("Em andamento");
            await lab.Respond(OrgOp.Submit,"assigned","Conferi todas as autorizações.","Caderno, páginas 3 e 4.");
            Tap("BoardRefresh");
            await Wait(()=>Has("OrgAccept") && Shown("páginas 3 e 4"),"new revision");
            await Form("Accept");
            Tap("OrgOption");
            await Shot("69-aceite");
            await Saved("Concluída");
            Check(Shown("Caderno, páginas 3 e 4."),"decision bound to last revision");
            await Shot("70-concluida");
            lab.CheckDeliveries();
            await lab.Respond(OrgOp.Submit,"photos","Prova","Ficha assinada.");
            await lab.Respond(OrgOp.Accept,"photos",denied:true,self:true);
            Check(lab.Queued==0,"blocked agent cascade");
            await lab.CheckExternalDecision();
            view.Dispose(); window.Close();
            Console.WriteLine("PASS two humans, mandatory evidence, no self-approval, correction and resubmission on both sides, exact version acceptance, no agent wakeup");
            return true;
        }
        if (scenario is "--manage" or "--focus" or "--brief" or "--teams" or "--roster" or "--unit-profile" or "--roles" or "--planning" or "--impact" or "--agenda" or "--timeline" or "--children" or "--flow" or "--resources" or "--switch" or "--archive")
        {
            window.Width=360;
            window.Height=704;
            string edit="";
            if(scenario=="--switch") lab.SwitchCase(); else if(scenario=="--archive") lab.ArchiveCase(); else if(scenario is "--impact" or "--agenda" or "--timeline" or "--children" or "--flow" or "--resources") lab.ImpactCase(); else if(scenario is "--roster" or "--unit-profile" or "--roles" or "--planning") lab.RosterCase(); else if(scenario=="--teams") lab.TeamCase(); else edit=lab.Manage();
            if(scenario=="--brief") lab.EnableSubmission();
            bool Shown(string part)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(part)==true);
            void Fill(string name,string value)=>Get<TextBox>("Org"+name).Text=value;
            async Task OpenForm(string name,int n=0)
            {
                Tap("Org"+name,n);
                await Wait(()=>Has("OrgSave"),"open "+name);
            }
            async Task Save()
            {
                Tap("OrgSave");
                await Wait(()=>Has("OrgNotice") || Has("OrgProblem") || Has("OrgUnavailable"),"confirmed");
                Check(Shown("Alteração salva."),"unexpected failure "+(Has("OrgProblem")?Get<TextBlock>("OrgProblem").Text:"rejected"));
            }
            async Task Return(string button)
            {
                view.Back();
                await Wait(()=>Has("Org"+button),"return to "+button);
            }
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"board roster");
            Get<TextBox>("Search").Text="fotografia";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"open group");
            Get<TextBox>("Draft").Text="Vou guardar um lugar.";
            Tap("RoomInfo"); Tap("OrgOpen");
            await Wait(()=>Has("OrgCreateMission"),"action grants");
            if(scenario is "--teams" or "--roster" or "--unit-profile" or "--roles" or "--planning" or "--impact" or "--agenda" or "--timeline" or "--children" or "--flow" or "--resources" or "--switch" or "--archive")
            {
                void Pick(string control,string title)
                {
                    int index=Named<Button>("Org"+control).ToList().FindIndex(b=>
                        Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(title+".")==true);
                    Check(index>=0,"missing "+title);
                    Tap("Org"+control,index);
                }
                void Select(string part)
                {
                    var choices=Get<ComboBox>("OrgChoice");
                    choices.SelectedIndex=choices.Items.Cast<string>().ToList().FindIndex(s=>s.Contains(part));
                    Check(choices.SelectedIndex>=0,"option "+part);
                }
                async Task Reopen()
                {
                    view.Dispose();
                    view=Open();
                    window.Content=view;
                    await Wait(()=>Has("Search"),"return to inbox");
                    Get<TextBox>("Search").Text="fotografia";
                    await Wait(()=>Has("Conversation"),"return to chat");
                    Tap("Conversation");
                    await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"room");
                    Tap("RoomInfo"); Tap("OrgOpen");
                    await Wait(()=>Has("OrgMission"),"reload");
                }
                async Task Route(string title,string team)
                {
                    Pick("Mission",title);
                    await Wait(()=>Has("OrgTeam"),"team picker");
                    await OpenForm("Team");
                    Select(team);
                    Tap("OrgSave");
                    await Wait(()=>Shown("Equipe da missão · "+team),"persist team "+team);
                    await Return("Mission");
                }
                if(scenario=="--switch")
                {
                    Tap("OrgFind");
                    Fill("Search","Preparar");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgSubmit"),"own mission");
                    await OpenForm("Submit");
                    Check(Shown("outra pessoa habilitada") && Get<Button>("OrgSave").Content as string=="Guardar rascunho","no independent reviewer");
                    Fill("Name","Catálogo revisado");
                    Fill("Detail","Fichas assinadas");
                    await Shot("180-preparar");
                    Tap("OrgSave");
                    await Wait(()=>Shown("Rascunho guardado"),"private draft");
                    Tap("OrgResources");
                    await Wait(()=>Has("OrgAdjustPlan"),"replan option");
                    Check(Shown("não tem pausa manual") && !Has("PauseTask"),"no mission pause");
                    await Shot("181-missao");
                    Tap("OrgAdjustPlan");
                    await Wait(()=>Has("OrgTomorrow"),"deadline");
                    Tap("OrgTomorrow");
                    await Save();
                    Tap("OrgChat");
                    await Wait(()=>Has("ResumeMission"),"return bar");
                    Check(Get<TextBox>("Draft").Text=="Vou guardar um lugar.","composer retained");
                    await Shot("182-retomar");
                    Tap("ResumeMission");
                    await Wait(()=>Has("OrgAdjustPlan"),"same resources");
                    await Return("Timeline");
                    await Return("Search");
                    Check(Get<TextBox>("OrgSearch").Text=="Preparar" && Named<Button>("OrgMission").Count()==1,"same search");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgTimeline"),"detail again");
                    Tap("OrgTimeline");
                    await Wait(()=>Has("OrgEvent"),"activity");
                    Tap("OrgChat");
                    await Wait(()=>Has("ResumeMission"),"switch back");
                    lab.ReviewerReady();
                    view.Dispose(); view=Open(); window.Content=view;
                    await Wait(()=>Has("Search"),"reopened");
                    Get<TextBox>("Search").Text="fotografia";
                    await Wait(()=>Has("Conversation"),"room");
                    Tap("Conversation");
                    await Wait(()=>Has("ResumeMission") && Get<TextBox>("Draft").IsEnabled,"restored shortcut");
                    Tap("ResumeMission");
                    await Wait(()=>Has("OrgEvent"),"activity reinstated");
                    Check(Shown("Preparar catálogo") && Shown("Rascunho privado"),"same mission after restart");
                    await Return("Submit");
                    await OpenForm("Submit");
                    Check(Shown("Pode revisar · Clara") && Get<TextBox>("OrgName").Text=="Catálogo revisado","authorized reviewer after reopening");
                    await Shot("183-revisora");
                    Tap("OrgSave");
                    await Wait(()=>Shown("Em revisão"),"submission available");
                    await lab.Respond(OrgOp.Accept);
                    Tap("OrgChat");
                    Tap("ResumeMission");
                    await Wait(()=>Shown("Concluída"),"read updated decision");
                    Check(lab.Queued==0 && !Has("OrgSubmit"),"fresh state");
                    await Shot("184-decisao");
                    Tap("OrgChat");
                    Tap("ForgetMission");
                    Check(!Has("ResumeMission") && Get<TextBox>("Draft").Text=="Vou guardar um lugar.","dismiss shortcut");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp no reviewer keeps private draft, deadline change, chat shortcut and search restored, restart to activity, reviewer available, submit and reload acceptance, zero jobs");
                    return true;
                }
                if(scenario=="--resources")
                {
                    async Task Resources(string title)
                    {
                        Pick("Mission",title);
                        await Wait(()=>Has("OrgResources"),"mission resources");
                        Tap("OrgResources");
                        await Wait(()=>Has("OrgPlanResource"),"plan");
                    }
                    await Resources("Preparar catálogo");
                    Check(Shown("Nenhum recurso") && Shown("Sem acesso aos dados de execução"),"unavailable data");
                    await Return("Submit");
                    await OpenForm("Submit");
                    Fill("Name","Texto em revisão");
                    await Return("Resources");
                    Tap("OrgResources");
                    await Wait(()=>Has("OrgPlanResource"),"planning alongside draft");
                    await OpenForm("PlanResource");
                    Fill("ResourceType","Edição");
                    Fill("Amount","2,5");
                    Fill("UnitName","horas");
                    Fill("Purpose","Ajustar cores");
                    Fill("Due","15/01/2027");
                    Select("Clara");
                    await Shot("176-estimativa");
                    await ConfirmChange("Estimativa salva");
                    Check(Shown("2,5 horas") && Shown("Clara · 15/01/2027"),"owner due date");
                    await OpenForm("PlanResource");
                    Fill("ResourceType","Impressão");
                    Fill("Amount","10");
                    Fill("UnitName","folhas");
                    Fill("Purpose","Prova de cor");
                    Fill("Due","16/01/2027");
                    await ConfirmChange("Estimativa salva");
                    await OpenForm("EditResource");
                    Fill("Amount","3,25");
                    Select("Davi");
                    await ConfirmChange("Estimativa salva");
                    lab.EnableUsageRead();
                    await Reopen();
                    await Resources("Preparar catálogo");
                    Check(Shown("3,25 horas") && Shown("Davi · 15/01/2027") && Shown("10 folhas") &&
                        Shown("Nenhuma execução registrada") && !Shown("2,5 horas") && !Shown("Custo registrado"),"reloaded plan without fabricated cost");
                    await Shot("177-plano");
                    await OpenForm("RemoveResource",1);
                    await ConfirmChange("Estimativa retirada");
                    Tap("OrgResourceHistory");
                    await Wait(()=>Has("OrgEvent"),"planning activity");
                    var labels=Named<TextBlock>("OrgEvent").Select(x=>x.Text).Take(4);
                    Check(labels.SequenceEqual(new[]{"Recurso retirado do plano","Estimativa alterada","Recurso planejado","Recurso planejado"}) &&
                        Shown("Clara") && Shown("3,25 horas"),"exact plan history");
                    await Shot("178-historico");
                    await Return("PlanResource");
                    Check(Shown("3,25 horas"),"return to resources");
                    await Return("Submit");
                    await OpenForm("Submit");
                    Check(Get<TextBox>("OrgName").Text=="Texto em revisão","draft preserved");
                    await Reopen();
                    await Resources("Revisar catálogo");
                    Check(Shown("Nenhum recurso") && !Shown("Edição"),"independent plans");
                    await Return("Resources");
                    await Return("Mission");
                    await Resources("Preparar catálogo");
                    Check(Shown("3,25 horas") && !Shown("10 folhas") && lab.NoSpending && lab.Queued==0,"removal persisted with no effects");
                    await Shot("179-retomada");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp two resource types, decimal quantities, owner change, deadlines, history, removal, two restarts, separate missions, draft retained, unavailable vs empty execution data, zero ledger entries, reservations and jobs");
                    return true;
                }
                if(scenario=="--archive")
                {
                    string[] Page()=>Named<Button>("OrgMission").Select(b=>Avalonia.Automation.AutomationProperties.GetName(b)!.Split('.')[0]).ToArray();
                    void SearchFor(string value)
                    {
                        if(!Has("OrgSearch")) Tap("OrgFind");
                        Fill("Search",value);
                    }
                    Check(Shown("1–15 de 107") && Page().Length==15,"full active queue");
                    await Shot("141-fila");
                    SearchFor("Preparar catálogo");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgSubmit"),"open draft");
                    await OpenForm("Submit");
                    Fill("Name","Capa e índice");
                    await Return("Submit");
                    await Return("Filter");
                    SearchFor("lote");
                    var firstPage=Page();
                    Tap("OrgNextPage");
                    var second=Page();
                    Check(second.Length==15 && !second.Intersect(firstPage).Any() && Shown("16–30 de 100"),"disjoint pages");
                    Pick("Mission",second[4]);
                    await Wait(()=>Has("OrgStatus"),"page detail");
                    await Return("Filter");
                    Check(Page().SequenceEqual(second),"stable queue");
                    Tap("OrgArchive");
                    Check(Page().Length==15 && Shown("1–15 de 21"),"archive count");
                    Tap("OrgNextPage");
                    Check(Shown("16–21 de 21") && Page().Last()=="Exposição de inverno","oldest record");
                    await Shot("142-historico");
                    Pick("Mission","Exposição de inverno");
                    await Wait(()=>Has("OrgNext"),"old link");
                    Check(Shown("Galeria em reforma."),"reason");
                    await Shot("143-antiga");
                    Tap("OrgNext");
                    await Wait(()=>Has("OrgReplan"),"cross page reference");
                    Check(Shown("Rever fotos de inverno") && Shown("Bloqueada por etapa anterior"),"live successor");
                    await Return("Next");
                    await Return("Filter");
                    Check(Shown("16–21 de 21"),"return to archive page");
                    SearchFor("exposicao");
                    Check(Page().SequenceEqual(new[]{"Exposição de inverno"}),"accent-free archive search");
                    Check(Shown("1 resultado"),"result count");
                    await Shot("144-busca");
                    Tap("OrgQueue");
                    Check(Page().SequenceEqual(second) && Get<TextBox>("OrgSearch").Text=="lote","queue retained");
                    Tap("OrgArchive");
                    Check(Page().Length==1 && Get<TextBox>("OrgSearch").Text=="exposicao","independent search");
                    Tap("OrgQueue");
                    SearchFor("lote 100");
                    Check(Page().SequenceEqual(new[]{"Conferir lote 100"}),"search beyond page");
                    await OpenForm("CreateMission");
                    Fill("Name","Conferir molduras");
                    Fill("Detail","Medidas verificadas");
                    await Save();
                    await Reopen();
                    Check(Shown("1–15 de 108") && Shown("Rascunho de entrega"),"new record plus retained draft");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgSubmit"),"reopen draft");
                    await OpenForm("Submit");
                    Check(Get<TextBox>("OrgName").Text=="Capa e índice" && lab.Queued==0,"retained content");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp 107 active + 21 archived, disjoint 15-item pages, independent search, oldest cancellation and active successor, create 129th mission, draft retained after reopening, zero jobs");
                    return true;
                }
                Tap("OrgPeople");
                await Wait(()=>Has("OrgCreateUnit"),"directory");
                foreach(var unit in new[]{"Produção","Curadoria"})
                {
                    await OpenForm("CreateUnit");
                    Fill("Name",unit);
                    await Save();
                }
                async Task ConfirmChange(string expected)
                {
                    Tap("OrgSave");
                    await Wait(()=>Has("OrgNotice") || Has("OrgProblem") || Has("OrgUnavailable"),"change confirmed");
                    Check(Shown(expected),"missing "+expected+(Has("OrgProblem")?Get<TextBlock>("OrgProblem").Text:""));
                }
                if(scenario=="--flow")
                {
                    await Return("Mission");
                    var chooser=Get<ComboBox>("OrgFilter");
                    chooser.SelectedIndex=chooser.Items.Cast<string>().ToList().FindIndex(x=>x.StartsWith("Outras etapas"));
                    Check(Named<Button>("OrgMission").Count()==2 && Shown("2 etapas aguardam"),"starting points only");
                    await Shot("164-primeiras");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgDepend"),"dependency editor");
                    await OpenForm("Depend");
                    Select("Selecionar fotos");
                    Tap("OrgCycles");
                    Check(Shown("criaria um ciclo") && Shown("Preparar catálogo → Revisar catálogo → Montar exposição") &&
                        Shown("aguardará a conclusão") && !Get<ComboBox>("OrgChoice").Items.Cast<string>().Contains("Montar exposição"),"preview cycles");
                    await Shot("165-ciclo");
                    await Save();
                    await Return("Mission");
                    Check(Named<Button>("OrgMission").Count()==1 && Shown("3 etapas aguardam"),"single shared root");
                    Get<ComboBox>("OrgFilter").SelectedIndex=0;
                    Pick("Mission","Publicar catálogo");
                    await Wait(()=>Has("OrgCause"),"transitive cause");
                    Check(Shown("Selecionar fotos") && Shown("Clara") && Shown("0 de 1") && Shown("Preparar catálogo → Revisar catálogo → Publicar catálogo"),"actionable ancestor");
                    await Shot("166-origem");
                    Tap("OrgCause");
                    await Wait(()=>Has("OrgTimeline") && Has("OrgNext"),"open cause");
                    Check(Named<Button>("OrgNext").Count()==3,"three waiting");
                    Check(!Has("OrgDepend") && Has("OrgCycles"),"all candidates cyclic");
                    Tap("OrgCycles");
                    Check(Shown("Selecionar fotos → Preparar catálogo → Revisar catálogo → Publicar catálogo"),"cycle reason outside editor");
                    // The fixture also routes captions to an agent. Keep every successor human.
                    Pick("Next","Revisar legendas");
                    await Wait(()=>Has("OrgAssign"),"human handoff");
                    await OpenForm("Assign");
                    Select("Davi");
                    await Save();
                    await lab.Respond(OrgOp.Submit,"photos","Seis fotos","Ficha da exposição");
                    await lab.Respond(OrgOp.Accept,"photos",self:true);
                    await Reopen();
                    Pick("Mission","Montar exposição");
                    await Wait(()=>Has("OrgCause"),"changed cause");
                    Check(Shown("1 de 2") && Shown("Preparar catálogo") && Shown("Davi") &&
                        Named<Button>("OrgCause").Count()==1 && lab.Queued==0,"one direct done and next cause");
                    await Shot("167-avanco");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp dependency preview, direct and indirect cycles explained, 3 waiting on one root, ancestor shortcut, new root and 1/2 completed after acceptance and restart, zero jobs");
                    return true;
                }
                if(scenario=="--children")
                {
                    await Return("Mission");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgCreateChild"),"parent");
                    async Task Divide(string title,string owner)
                    {
                        await OpenForm("CreateChild");
                        Check(Get<TextBox>("OrgName").Text is null or "" && Shown("Preparar catálogo"),"blank child");
                        Fill("Name",title);
                        Fill("Detail","Conferir créditos");
                        await Save();
                        Check(Has("OrgParent") && Shown(title),"child linked");
                        await OpenForm("Assign");
                        Select(owner);
                        await Save();
                        Tap("OrgParent");
                        await Wait(()=>Has("OrgChild"),"parent after assignment");
                    }
                    await Divide("Escrever legendas","Davi");
                    await Divide("Conferir datas","Clara");
                    Check(Shown("0 de 2") && Shown("Clara") && Shown("Davi"),"two independent assignments");
                    await Shot("155-subtarefas");
                    Pick("Child","Escrever legendas");
                    await Wait(()=>Has("OrgSubmit"),"child ready");
                    await OpenForm("Submit");
                    Fill("Name","Legendas revisadas");
                    Fill("Detail","Prova de leitura");
                    Tap("OrgSave");
                    await Wait(()=>Shown("Em revisão"),"child submitted");
                    await lab.Respond(OrgOp.Accept,"child");
                    await Reopen();
                    Pick("Mission","Conferir datas");
                    await Wait(()=>Has("OrgParent"),"sibling");
                    Check(Shown("Clara"),"sibling owner");
                    await Shot("156-irma");
                    Tap("OrgParent");
                    await Wait(()=>Has("OrgChild"),"progress after restart");
                    Check(Shown("1 de 2") && Has("OrgSubmit") && Shown("Escrever legendas"),"parent independent");
                    Check(Shown("não conclui as subtarefas"),"independent completion notice");
                    await Shot("157-progresso");
                    await OpenForm("Submit");
                    Check(Shown("Continuam abertas") && Shown("Conferir datas · Clara") && !Shown("Escrever legendas"),"pending sibling notice");
                    await Shot("159-confirmacao");
                    await Return("Child");
                    Tap("OrgTimeline");
                    await Wait(()=>Has("OrgEvent"),"parent activity");
                    Check(Named<TextBlock>("OrgEvent").Count(t=>t.Text=="Subtarefa criada")==2 &&
                        Shown("Escrever legendas") && Shown("Conferir datas") && lab.Queued==0,"child creation events");
                    await Shot("158-divisao");
                    await Return("Child");
                    Pick("Child","Escrever legendas");
                    await Wait(()=>Has("OrgParent"),"closed child");
                    Check(!Has("OrgSubmit") && Shown("Concluída"),"closed child state");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp two linked subtasks with distinct owners, one reviewed and accepted, parent and sibling remain ready after restart, two creation events, zero jobs");
                    return true;
                }
                if(scenario=="--timeline")
                {
                    async Task Log()
                    {
                        Tap("OrgTimeline");
                        await Wait(()=>Has("OrgEvent"),"activity");
                    }
                    string[] Events()=>Named<TextBlock>("OrgEvent").Select(t=>t.Text!).ToArray();
                    await Return("Mission");
                    await Route("Preparar catálogo","Produção");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgEditMission"),"mission");
                    await OpenForm("EditMission");
                    Tap("OrgTomorrow");
                    await Save();
                    await OpenForm("Submit");
                    Fill("Name","Fotos da mostra");
                    Fill("Detail","Ficha de autoria");
                    await Return("Timeline");
                    await Log();
                    Check(Shown("Rascunho privado") && !Shown("Fotos da mostra") && Shown("Prazo") &&
                        Events().Count(x=>x=="Equipe definida")==1,"private draft and field metadata");
                    await Shot("151-rascunho");
                    await Return("Submit");
                    await OpenForm("Submit");
                    Tap("OrgSave");
                    await Wait(()=>Shown("Em revisão"),"first submission");
                    await lab.Respond(OrgOp.Return,detail:"Inclua o ano.");
                    Tap("BoardRefresh");
                    await Wait(()=>Has("OrgSubmit"),"correction");
                    await OpenForm("Submit");
                    Fill("Name","Fotos da mostra de 2026");
                    Tap("OrgSave");
                    await Wait(()=>Shown("Em revisão"),"new submission");
                    await lab.Respond(OrgOp.Accept);
                    await Reopen();
                    Tap("OrgArchive");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgTimeline"),"archive");
                    await Log();
                    var expected=new[]{"Entrega 2 aceita","Entrega 2 enviada para revisão","Ajuste solicitado na entrega 1",
                        "Entrega 1 enviada para revisão","Missão alterada","Equipe definida","Pronta para iniciar","Responsável definido","Missão criada"};
                    Check(Events().SequenceEqual(expected) && Shown("Clara ·") && Shown("Davi ·") && Shown("Inclua o ano.") &&
                        !Shown("Rascunho privado"),"chronology "+string.Join("/",Events()));
                    await Shot("152-atividade");
                    await Return("Timeline");
                    await Return("Queue");
                    Tap("OrgQueue");
                    Pick("Mission","Revisar catálogo");
                    await Wait(()=>Has("OrgDepend"),"add prerequisite");
                    await OpenForm("Depend");
                    Select("Selecionar fotos");
                    await Save();
                    await Log();
                    Check(Events().First()=="Dependência adicionada" && Shown("Selecionar fotos"),"added prerequisite");
                    await Shot("153-dependencia");
                    await Return("Timeline");
                    await Return("Mission");
                    Pick("Mission","Selecionar fotos");
                    await Wait(()=>Has("OrgCancelMission"),"retire prerequisite");
                    await OpenForm("CancelMission");
                    Fill("Detail","Mudou a seleção.");
                    await ConfirmChange("Missão cancelada");
                    await Log();
                    Check(Events().Count(e=>e=="Missão cancelada")==1 && Shown("Mudou a seleção."),"reason recorded");
                    await Return("Timeline");
                    await Return("Mission");
                    Pick("Mission","Revisar catálogo");
                    await Wait(()=>Has("OrgReplan"),"blocked");
                    await OpenForm("Replan");
                    Fill("Name","Revisar catálogo digital");
                    Select("Sem nova");
                    await ConfirmChange("Novo plano salvo");
                    await Reopen();
                    Pick("Mission","Revisar catálogo digital");
                    await Wait(()=>Has("OrgTimeline"),"new plan");
                    await Log();
                    Check(Events().Count(e=>e=="Plano substituído")==1 && Shown("Revisar catálogo") && lab.Queued==0,"persistent lineage");
                    await Shot("154-plano");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp private draft, dated event stream, two authors, exact delivery and decision sequence, dependency, cancellation and replanning, two restarts, zero jobs");
                    return true;
                }
                if(scenario=="--agenda")
                {
                    await Return("Mission");
                    await OpenForm("CreateMission");
                    Fill("Name","Enviar convite");
                    Fill("Detail","Data conferida");
                    Tap("OrgTomorrow");
                    await Save();
                    Check(Shown("Vence amanhã"),"created deadline");
                    await Return("Mission");
                    Pick("Mission","Revisar catálogo");
                    await Wait(()=>Has("OrgEditMission"),"waiting edit");
                    await OpenForm("EditMission");
                    Fill("Due",DateOnly.FromDateTime(DateTime.Today).AddDays(-2).ShortDate());
                    await Save();
                    Check(Shown("Em atraso") && Shown("Aguarda etapa"),"late dependency");
                    await Return("Mission");
                    await Route("Preparar catálogo","Produção");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgSubmit"),"draft");
                    await OpenForm("Submit");
                    Fill("Name","Seis fotos com créditos");
                    await Return("Submit");
                    await OpenForm("EditMission");
                    Tap("OrgToday");
                    Get<TextBox>("OrgDue").BringIntoView();
                    await Shot("131-prazo");
                    await Save();
                    Check(Shown("Vence hoje") && Shown("Retomar entrega"),"date-only change");
                    await Reopen();
                    Tap("OrgAgenda");
                    string[] Agenda()=>Named<Button>("OrgMission").Select(b=>Avalonia.Automation.AutomationProperties.GetName(b)!.Split('.')[0]).ToArray();
                    Check(Agenda().SequenceEqual(new[]{"Revisar catálogo","Preparar catálogo","Enviar convite"}),"chronological agenda");
                    await Shot("132-agenda");
                    Get<ComboBox>("OrgFilter").SelectedIndex=9;
                    Check(Agenda().SequenceEqual(new[]{"Revisar catálogo"}),"overdue");
                    Get<ComboBox>("OrgFilter").SelectedIndex=10;
                    Check(Agenda().SequenceEqual(new[]{"Preparar catálogo"}),"today");
                    await Shot("133-hoje");
                    Pick("Mission","Preparar catálogo");
                    await Wait(()=>Has("OrgSubmit"),"resume");
                    await OpenForm("Submit");
                    Check(Get<TextBox>("OrgName").Text=="Seis fotos com créditos","delivery preserved across reschedule and restart");
                    await Return("Submit");
                    await OpenForm("EditMission");
                    Tap("OrgNoDate");
                    await Save();
                    await Reopen();
                    Tap("OrgAgenda");
                    Check(Agenda().SequenceEqual(new[]{"Revisar catálogo","Enviar convite"}) && lab.Queued==0,"clear persisted");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp deadline on creation, overdue dependency, chronological agenda, today filter, reschedule preserved draft after restart, removal persisted, zero jobs");
                    return true;
                }
                if(scenario=="--impact")
                {
                    await Return("Mission");
                    await Route("Revisar catálogo","Curadoria");
                    Pick("Mission","Revisar catálogo");
                    await Wait(()=>Has("OrgDependency"),"pending");
                    Check(Shown("Aguarda etapa") && !Has("OrgReplan"),"ordinary wait");
                    Tap("OrgDependency");
                    await Wait(()=>Has("OrgCancelMission"),"cancel available");
                    await OpenForm("CancelMission");
                    Fill("Detail","O catálogo impresso foi suspenso.");
                    Check(Shown("Etapas afetadas · 3") && Shown("Montar exposição · Indireta"),"transitive impact");
                    await Shot("121-impacto");
                    await ConfirmChange("Missão cancelada.");
                    await Return("Replan");
                    Check(Shown("Bloqueada por etapa anterior") && Shown("catálogo impresso"),"reason visible");
                    await Shot("122-bloqueio");
                    await OpenForm("Replan");
                    Fill("Name","Revisar versão digital");
                    Select("Sem nova");
                    await Shot("123-novo-plano");
                    await ConfirmChange("Novo plano salvo");
                    Check(Shown("Pronta para iniciar") && Shown("Responsável · Clara") && Shown("Equipe da missão · Curadoria"),"preserve context");
                    await Reopen();
                    Get<ComboBox>("OrgFilter").SelectedIndex=7;
                    Check(Named<Button>("OrgMission").Count()==2,"downstream remains blocked");
                    await Shot("124-pendencias");
                    Pick("Mission","Montar exposição");
                    await Wait(()=>Has("OrgReplan"),"second stage");
                    await OpenForm("Replan");
                    Fill("Name","Montar mostra digital");
                    Check(Shown("Manter · Selecionar fotos"),"valid work");
                    Select("Revisar versão digital");
                    await Shot("125-dependencias");
                    await ConfirmChange("Novo plano salvo");
                    Check(Named<Button>("OrgDependency").Count()==2 && Shown("Aguarda etapa"),"retained and new dependencies");
                    await Return("Filter");
                    Get<ComboBox>("OrgFilter").SelectedIndex=0;
                    Pick("Mission","Publicar catálogo");
                    await Wait(()=>Has("OrgReplan"),"third stage");
                    await OpenForm("Replan");
                    Fill("Name","Publicar comunicado");
                    Select("Sem nova");
                    await ConfirmChange("Novo plano salvo");
                    await OpenForm("Submit");
                    Fill("Name","Comunicado revisado");
                    await Return("Submit");
                    await Reopen();
                    Pick("Mission","Publicar comunicado");
                    await Wait(()=>Has("OrgSubmit"),"work resumed");
                    Check(Shown("Retomar entrega") && Has("OrgPlanLink"),"draft and lineage");
                    await Shot("126-retomada");
                    await Return("Mission");
                    Pick("Mission","Montar mostra digital");
                    await Wait(()=>Has("OrgPlanLink"),"persistent history");
                    Check(Named<Button>("OrgDependency").Count()==2 && Shown("Selecionar fotos") && Shown("Revisar versão digital"),"persisted dependencies");
                    Tap("OrgPlanLink");
                    await Wait(()=>Shown("Plano substituído por Montar mostra digital"),"old plan");
                    await Shot("127-historico");
                    Check(lab.Queued==0,"no jobs");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp pending, cancel with reason, 3 affected, replacement retained team and owner, preserved valid dependency plus new step, resumed delivery draft, history after two restarts, zero jobs");
                    return true;
                }
                if(scenario=="--planning")
                {
                    await Return("Mission");
                    await Route("Selecionar fotos","Produção");
                    Pick("Mission","Selecionar fotos");
                    await Wait(()=>Has("OrgAssign"),"plan assignment");
                    await OpenForm("Assign");
                    Select("Revisora");
                    Check(Shown("Sem provedor") && Shown("Sem modelo preferido"),"disclose no execution");
                    await Shot("114-planejamento");
                    await ConfirmChange("Nenhuma execução iniciada");
                    Check(Shown("Atribuída a agente local") && !Has("OrgSubmit"),"agent work state");
                    await OpenForm("Plan");
                    Fill("Model","preferencia-local");
                    Check(Shown("Ao salvar · Instruções v1"),"model change keeps revision");
                    await Save();
                    Check(Shown("Instruções v1") && Shown("preferencia-local"),"preference stored");
                    await OpenForm("Plan");
                    Fill("Detail","Revisar créditos e datas.");
                    Check(Shown("Ao salvar · Instruções v2"),"change preview");
                    await Shot("115-preferencias");
                    await Save();
                    await Reopen();
                    Get<ComboBox>("OrgFilter").SelectedIndex=6;
                    Check(Shown("Selecionar fotos") && Shown("Aguarda etapa · Agente local"),"ready and waiting");
                    await Shot("116-trabalho");
                    Pick("Mission","Selecionar fotos");
                    await Wait(()=>Has("OrgPlan"),"read plan");
                    Check(Shown("Instruções v2") && Shown("preferencia-local"),"persisted");
                    await Shot("117-missao");
                    await OpenForm("Plan");
                    Check(Get<TextBox>("OrgDetail").Text=="Revisar créditos e datas.","instructions retained");
                    Fill("Model","");
                    await Save();
                    Check(Shown("Sem modelo preferido") && Shown("Instruções v2"),"clear preference");
                    await OpenForm("Assign");
                    Select("Clara");
                    await Save();
                    Check(Shown("Responsável · Clara") && !Has("OrgPlan") && lab.Queued==0,"manual takeover");
                    await Return("Filter");
                    await Shot("118-retomada");
                    var visible=Named<Button>("OrgMission").Select(b=>Avalonia.Automation.AutomationProperties.GetName(b)).ToArray();
                    Check(Get<ComboBox>("OrgFilter").SelectedIndex==6 && visible.Length==1 &&
                        visible[0]?.StartsWith("Revisar legendas.")==true,"work filter updated "+string.Join("|",visible));
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp local agent assignment without execution, model set and cleared, instruction preview and v2 persisted, ready vs dependency, manual takeover, zero jobs");
                    return true;
                }
                if(scenario=="--roles")
                {
                    async Task Team(string unit)
                    {
                        Pick("Unit",unit);
                        await Wait(()=>Has("OrgJoin"),"open "+unit);
                    }
                    async Task Clara()
                    {
                        Pick("Member","Clara");
                        await Wait(()=>Has("OrgRole"),"function picker");
                    }
                    string[] Roles()=>Get<ComboBox>("OrgRole").Items.Cast<string>().ToArray();
                    void Role(string label)
                    {
                        int index=Array.IndexOf(Roles(),label);
                        Check(index>=0,"missing role "+label);
                        Get<ComboBox>("OrgRole").SelectedIndex=index;
                    }
                    await Return("Mission");
                    await Route("Selecionar fotos","Produção");
                    Tap("OrgPeople");
                    await Wait(()=>Has("OrgUnit"),"roles directory");
                    foreach(var unit in new[]{"Curadoria","Produção"})
                    {
                        await Team(unit);
                        await OpenForm("Join");
                        Select("Clara");
                        Fill("RoleName",unit=="Curadoria"?"Edição":"Coordenação");
                        await ConfirmChange("Integrante adicionado");
                        if(unit=="Curadoria") await Return("Unit");
                    }
                    await Clara();
                    Role("+ Adicionar função");
                    await OpenForm("Join");
                    Fill("RoleName","Revisão");
                    await ConfirmChange("Função adicionada");
                    Role("Revisão");
                    await Shot("111-funcoes");
                    await OpenForm("Transfer");
                    Select("Curadoria");
                    Check(Shown("Mantém em Produção · Coordenação") && Shown("Selecionar fotos"),"impact");
                    await Shot("112-transferencia");
                    await ConfirmChange("Transferência para Curadoria");
                    Check(Roles().Contains("Coordenação") && !Roles().Contains("Revisão") && Shown("Selecionar fotos"),"kept role and work");
                    await Reopen();
                    Tap("OrgPeople");
                    await Wait(()=>Has("OrgUnit"),"reopen");
                    Fill("FindPerson","revisao");
                    Check(Shown("Clara") && Named<Button>("OrgMember").Count()==1,"find by role");
                    await Team("Curadoria");
                    Check(Named<Button>("OrgMember").Count()==1,"one person");
                    await Clara();
                    Check(Roles().Contains("Edição"),"other role");
                    Role("Revisão");
                    await OpenForm("Leave");
                    Check(Shown("Remover Revisão de Curadoria") && Shown("Mantém em Curadoria · Edição"),"only remove selected");
                    await Shot("113-remocao");
                    await ConfirmChange("Função removida");
                    Tap("BoardRefresh");
                    await Wait(()=>Has("OrgRole") && !Roles().Contains("Revisão"),"removed");
                    Check(Roles().Contains("Edição") && lab.Queued==0,"preserved destination");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp two roles, transfer one to existing membership, retained mission and other roles, restart, role search, single removal, zero jobs");
                    return true;
                }
                if(scenario=="--unit-profile")
                {
                    Pick("Unit","Produção");
                    await Wait(()=>Has("OrgJoin"),"unit");
                    foreach(var person in new[]{"Revisora","Clara"})
                    {
                        await OpenForm("Join");
                        Select(person);
                        Tap("OrgSave");
                        await Wait(()=>Has("OrgJoin") && Shown("Integrante adicionado"),"add "+person);
                    }
                    Pick("Member","Revisora");
                    await Wait(()=>Has("OrgProfile"),"member profile");
                    Check(Shown("Conferir a ficha técnica."),"original instructions");
                    await OpenForm("Profile");
                    Check(Shown("Equipes atuais · Produção"),"editing shared profile");
                    Fill("Detail","Conferir legenda e autoria.");
                    await Save();
                    await Reopen();
                    Tap("OrgPeople");
                    await Wait(()=>Has("OrgUnit"),"directory");
                    Pick("Unit","Produção");
                    await Wait(()=>Has("OrgMember"),"agents");
                    Pick("Member","Revisora");
                    await Wait(()=>Has("OrgProfile"),"reopened profile");
                    Check(Shown("Instruções v2") && Shown("Conferir legenda e autoria."),"saved shared profile");
                    await Shot("106-instrucoes");
                    await Return("Member");
                    await Return("Unit");
                    await Return("Mission");
                    await OpenForm("CreateMission");
                    Fill("Name","Conferir autoria");
                    Fill("Detail","Ficha assinada");
                    await Save();
                    await Return("Mission");
                    await Route("Conferir autoria","Produção");
                    Pick("Mission","Conferir autoria");
                    await Wait(()=>Has("OrgAssign"),"assignment");
                    await OpenForm("Assign");
                    var options=Get<ComboBox>("OrgChoice");
                    Check(options.Items[0]?.ToString()?.StartsWith("Da equipe · Clara")==true,"contextual shortlist");
                    Select("Clara");
                    await Save();
                    Check(Shown("Responsável · Clara") && lab.Queued==0,"human assignment");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp team agent profile, shared instructions v2 after restart, team member first in assignment, assigned to Clara, zero jobs");
                    return true;
                }
                if(scenario=="--roster")
                {
                    async Task Confirm(string expected)
                    {
                        Tap("OrgSave");
                        await Wait(()=>Has("OrgNotice") || Has("OrgProblem") || Has("OrgUnavailable"),"roster save");
                        Check(Shown(expected),"missing "+expected+(Has("OrgProblem")?Get<TextBlock>("OrgProblem").Text:""));
                    }
                    await OpenForm("CreateAgent");
                    Fill("Name","Íris");
                    Fill("Detail","Organizar créditos.");
                    await Save();
                    Fill("FindPerson","iris");
                    Check(Named<Button>("OrgMember").Count()==1 && Shown("Sem missões"),"find idle agent");
                    await Shot("101-busca");
                    Pick("Member","Íris");
                    await Wait(()=>Has("OrgJoin"),"idle profile");
                    await OpenForm("Join");
                    Select("Produção");
                    await Confirm("Integrante adicionado");
                    await Return("Unit");
                    Fill("FindPerson","");
                    Pick("Unit","Produção");
                    await Wait(()=>Has("OrgJoin"),"roster");
                    await OpenForm("Join");
                    Select("Clara");
                    await Confirm("Integrante adicionado");
                    Check(Shown("Integrantes · 2") && !Has("OrgWork"),"roster independent of assignments");
                    await Return("Unit");
                    await Return("Mission");
                    await Route("Selecionar fotos","Produção");
                    await Reopen();
                    Tap("OrgPeople");
                    await Wait(()=>Has("OrgUnit"),"stored units");
                    Pick("Unit","Produção");
                    await Wait(()=>Has("OrgWork"),"mixed workload");
                    Check(Shown("Íris") && Shown("Clara"),"stored members");
                    await Shot("102-integrantes");
                    Pick("Work","Selecionar fotos");
                    await Wait(()=>Has("OrgTeam"),"mission detail");
                    await Return("Work");
                    Pick("Member","Clara");
                    await Wait(()=>Has("OrgTransfer"),"member actions");
                    await OpenForm("Transfer");
                    Select("Curadoria");
                    Check(Shown("Selecionar fotos"),"preserved mission preview");
                    await Shot("103-transferir");
                    await Confirm("Transferência para Curadoria");
                    Check(Shown("Integrantes · 1") && Shown("Responsáveis de fora") && Shown("Selecionar fotos"),"external work");
                    Check(Shown("1 missão em Produção"),"external work labelled");
                    await Shot("104-continuidade");
                    await Reopen();
                    Tap("OrgPeople");
                    await Wait(()=>Has("OrgUnit"),"destination");
                    Pick("Unit","Curadoria");
                    await Wait(()=>Has("OrgMember"),"persisted transfer");
                    Pick("Member","Clara");
                    await Wait(()=>Has("OrgLeave"),"leave");
                    Check(Shown("Nenhuma missão em Curadoria") && Shown("1 em aberto em Produção"),"cross-team work");
                    await Shot("105-destino");
                    Tap("OrgScope");
                    await Wait(()=>Has("OrgWork"),"open original tasks");
                    Check(Shown("Selecionar fotos"),"see original mission");
                    await Return("Scope");
                    await OpenForm("Leave");
                    await Confirm("Integrante removido");
                    Check(Shown("Integrantes · 0"),"empty team");
                    await Reopen();
                    Pick("Mission","Selecionar fotos");
                    await Wait(()=>Has("OrgTeam"),"retained work");
                    Check(Shown("Responsável · Clara") && Shown("Equipe da missão · Produção"),"unchanged assignment");
                    await Return("Mission");
                    Tap("OrgPeople");
                    await Wait(()=>Has("OrgUnit"),"final roster");
                    Pick("Unit","Curadoria");
                    await Wait(()=>Has("OrgJoin"),"reload empty");
                    Check(!Has("OrgMember") && lab.Queued==0,"persisted removal");
                    view.Dispose(); window.Close();
                    Console.WriteLine("PASS 360dp roster search, idle agent, add by profile and team, transfer with open mission, external responsibility, removal, three client restarts, preserved assignee and team, zero jobs");
                    return true;
                }
                Pick("Member","Revisora");
                await Wait(()=>Has("OrgProfile"),"agent context");
                Check(Shown("Revisar legendas"),"assigned to agent");
                await OpenForm("Profile");
                Fill("Detail","Conferir autoria e data das fotos.");
                await Save();
                Check(Shown("Instruções v2"),"new instruction version");
                await Shot("91-perfil");
                await Return("Unit");
                await Return("Mission");
                await OpenForm("CreateMission");
                Fill("Name","Conferir créditos");
                Fill("Detail","Créditos legíveis");
                await Save();
                await Return("Mission");
                Get<ComboBox>("OrgFilter").SelectedIndex=5;
                Check(Shown("Conferir créditos") && !Shown("Revisar catálogo"),"available excludes waiting");
                await Shot("92-disponiveis");
                Pick("Mission","Conferir créditos");
                await Wait(()=>Has("OrgAssign"),"assign available");
                await OpenForm("Assign");
                Select("Clara");
                await Save();
                await Return("Filter");
                Get<ComboBox>("OrgFilter").SelectedIndex=0;
                await Route("Conferir créditos","Curadoria");
                await Route("Preparar catálogo","Produção");
                await Route("Revisar catálogo","Curadoria");
                Tap("OrgPeople");
                await Wait(()=>Has("OrgUnit"),"two teams");
                await Shot("93-equipes");
                Pick("Unit","Produção");
                await Wait(()=>Has("OrgWork"),"work by team");
                Check(!Shown("Revisar catálogo") && Shown("Preparar catálogo"),"isolated work list");
                Tap("OrgMember");
                await Wait(()=>Has("OrgWork") && !Has("OrgMember"),"person in team");
                Tap("OrgWork");
                await Wait(()=>Has("OrgSubmit"),"my work");
                await OpenForm("Submit");
                Fill("Name","Seis fotos");
                Fill("Detail","Folha assinada");
                await Return("Submit");
                foreach(var destination in new[]{"Curadoria","Produção"})
                {
                    await OpenForm("Team");
                    Select(destination);
                    Tap("OrgSave");
                    await Wait(()=>Shown("Equipe da missão · "+destination),"transfer preserves work");
                }
                await Reopen();
                Check(Shown("Rascunho de entrega"),"draft restored");
                Pick("Mission","Preparar catálogo");
                await Wait(()=>Has("OrgSubmit"),"resume work");
                await OpenForm("Submit");
                Check(Get<TextBox>("OrgName").Text=="Seis fotos" && Get<TextBox>("OrgDetail").Text=="Folha assinada","author draft");
                Tap("OrgSave");
                await Wait(()=>Shown("Em revisão"),"submitted");
                await lab.Respond(OrgOp.Return,detail:"Acrescente a data.");
                Tap("BoardRefresh");
                await Wait(()=>Has("OrgSubmit"),"requested");
                await OpenForm("Submit");
                Fill("Name","Seis fotos datadas");
                Tap("OrgSave");
                await Wait(()=>Shown("Em revisão"),"corrected");
                await lab.Respond(OrgOp.Accept);
                await Reopen();
                Tap("OrgPeople");
                await Wait(()=>Has("OrgUnit"),"reopen directory");
                Check(Shown("1 de 1 concluída") && Shown("Instruções v2"),"progress and agent persist");
                Pick("Unit","Curadoria");
                await Wait(()=>Has("OrgWork"),"curation");
                Check(Shown("Pronta para iniciar") && !Shown("Aguarda etapa") && !Shown("Preparar catálogo"),"step released");
                Check(Shown("2 missões em Curadoria · 3 no total"),"visible cross-team load");
                await Shot("94-curadoria");
                Pick("Member","Clara");
                await Wait(()=>Has("OrgScope") && Named<Button>("OrgWork").Count()==2,"scoped profile");
                Tap("OrgScope");
                await Wait(()=>Named<Button>("OrgWork").Count()==3,"all responsibilities");
                await Shot("94-perfil");
                await Return("Scope");
                await Return("Member");
                Pick("Work","Revisar catálogo");
                await Wait(()=>Has("OrgDependency"),"previous stage");
                Check(Get<TextBlock>("OrgStatus").Text=="Pronta para iniciar","released by accepted work");
                Tap("OrgDependency");
                await Wait(()=>Has("OrgHistory"),"history persists");
                Tap("OrgHistory");
                Check(Shown("Acrescente a data.") && Shown("Seis fotos datadas"),"previous feedback");
                await Shot("95-historico");
                await Return("Dependency");
                await Return("Work");
                Check(Shown("Curadoria") && lab.Queued==0,"back preserves team");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp two teams, agent profile v2, available task assigned, scoped progress, client restart restored draft, human correction and acceptance released other team, reopened history, zero jobs");
                return true;
            }
            if(scenario=="--brief")
            {
                await OpenForm("CreateMission");
                Fill("Name","Organizar a exposição");
                Fill("Detail","Seis fotos com autoria.");
                Fill("Instructions","Usar só fotos autorizadas.");
                await Save();
                Check(Shown("Usar só fotos autorizadas."),"stored constraints");
                await OpenForm("EditMission");
                Fill("Instructions","Usar só fotos autorizadas. Preservar os créditos.");
                await Save();
                await OpenForm("Assign");
                var people=Get<ComboBox>("OrgChoice");
                people.SelectedIndex=people.Items.Cast<string>().ToList().FindIndex(x=>x.Contains("(você)"));
                await Save();
                await OpenForm("Submit");
                Check(Shown("Preservar os créditos."),"author sees updated instructions");
                await Shot("90-orientacoes");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp create mission, edit only instructions, assign, read stored constraints on delivery");
                return true;
            }
            if(scenario=="--focus")
            {
                Check(Named<Button>("OrgMission").Count()==2,"two missions");
                Get<ComboBox>("OrgFilter").SelectedIndex=3;
                Check(Named<Button>("OrgMission").Count()==1 && Shown("Revisar legendas"),"waiting on another mission");
                Tap("OrgMission");
                await Wait(()=>Has("OrgDependency"),"dependency link");
                Tap("OrgDependency");
                await Wait(()=>Has("OrgEditMission") && Shown("Selecionar fotos"),"open prerequisite");
                await OpenForm("EditMission");
                Get<ComboBox>("OrgPriority").SelectedIndex=2;
                await Shot("81-prioridade");
                await Save();
                Check(Shown("Urgente"),"stored priority");
                await Return("Dependency");
                await Return("Filter");
                Check(Get<ComboBox>("OrgFilter").SelectedIndex==3 && Named<Button>("OrgMission").Count()==1,"filter retained");
                Get<ComboBox>("OrgFilter").SelectedIndex=0;
                Tap("OrgFind");
                Get<TextBox>("OrgSearch").Text="clara";
                Check(Named<Button>("OrgMission").Count()==1 && Shown("Urgente"),"search by assignee");
                await Shot("82-busca");
                Tap("OrgClear");
                Check(Named<Button>("OrgMission").Count()==2,"clear");
                Tap("OrgMission");
                await Wait(()=>Has("OrgStatus"),"first mission");
                Check(Shown("Selecionar fotos") && Shown("Urgente"),"priority order after reload");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 360dp dependency filter, navigate to prerequisite, save priority, back preserves filter, assignee search and reordered list");
                return true;
            }
            Check(Shown("Sem orçamento definido"),"no budget");
            await Shot("61-gestao");
            await OpenForm("Rename");
            Fill("Name","Oficina de fotografia");
            await Save();
            Check(Shown("Oficina de fotografia"),"saved name");
            Tap("OrgPeople");
            await Wait(()=>Has("OrgCreateUnit"),"team");
            await OpenForm("CreateUnit");
            Fill("Name","Exposições");
            await Save();
            Check(Shown("Exposições"),"child");
            await OpenForm("Link");
            Get<ComboBox>("OrgPerson").SelectedIndex=0;
            Get<ComboBox>("OrgChoice").SelectedIndex=2;
            await Save();
            Check(Shown("Produção · Apoio"),"human relation");
            await OpenForm("CreateAgent");
            Fill("Name","Curadora");
            Fill("Detail","Conferir as legendas.");
            Fill("Model","local-v1");
            await Shot("62-agente");
            await Save();
            Tap("OrgMember",Named<Button>("OrgMember").ToList().FindIndex(b=>Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Curadora.")==true));
            await Wait(()=>Has("OrgProfile"),"agent workload");
            await OpenForm("Profile");
            Check(Get<TextBox>("OrgName").Text=="Curadora","edit agent");
            Fill("Detail","Conferir as datas.");
            Fill("Model","local-v2");
            await Save();
            Check(Shown("Instruções v2"),"agent revision");
            await Return("CreateUnit");
            await Shot("63-equipe");
            await Return("CreateMission");
            await OpenForm("CreateMission");
            Fill("Name","Montar painel");
            Fill("Detail","Seis fotos lado a lado.");
            await Shot("64-missao");
            await Save();
            await OpenForm("EditMission");
            Fill("Name","Montar mural");
            await Save();
            await OpenForm("Assign");
            Get<ComboBox>("OrgChoice").SelectedIndex=0;
            await Shot("65-atribuicao");
            await Save();
            Check(Shown("Responsável · Clara"),"assignee");
            await OpenForm("Depend");
            Get<ComboBox>("OrgChoice").SelectedIndex=1;
            await Save();
            Check(Shown("Aguarda etapa") && Shown("Selecionar fotos"),"dependency");
            await Shot("66-aguarda");
            await OpenForm("EditMission");
            Fill("Name","Não deve ser salvo");
            lab.RemoveGrant(edit);
            Tap("OrgSave");
            await Wait(()=>Has("OrgStatus") && !Has("OrgEditMission"),"grant removed during editing");
            Check(Shown("Montar mural") && !Shown("Não deve ser salvo"),"no stale write");
            lab.CheckManagement();
            view.Back(); view.Back(); view.Back();
            await Wait(()=>Has("Draft"),"chat");
            Check(Get<TextBox>("Draft").Text=="Vou guardar um lugar.","keep chat draft");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp chat, organization rename, child, relationship, agent v2, create/edit/assign/depend, nine audited writes, withdrawal, no grant issued to agent or job");
            return true;
        }
        if (scenario=="--guard")
        {
            await lab.Guards();
            view.Dispose(); window.Close();
            Console.WriteLine("PASS exact grant, expiry, replay, changed payload, stale edit, duplicate title, cycle, cross-scope, no assignment to agent without budget, no jobs");
            return true;
        }
        if (scenario=="--page")
        {
            Tap("Connect");
            await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"rooms");
            Get<TextBox>("Search").Text="viagem";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"thread");
            Get<TextBox>("Draft").Text="Guardar para depois";
            Tap("RoomInfo"); Tap("WorkPlan");
            Get<TextBox>("PlanName").Text="Passeio local";
            Tap("SavePlan");
            Check(Has("NewMission"),"stored plan");
            view.Back(); view.Back(); view.Back();
            await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"return");
            lab.FillRoster();
            Tap("Reload");
            await Wait(()=>Get<Button>("Reload").IsEnabled && !Has("Conversation"),"outside roster cap");
            Check(store.ReadDrafts()!.Contains("Guardar para depois") && store.ReadDrafts()!.Contains("Passeio local"),
                "encrypted slot retained");
            lab.Reply("Vamos agora?");
            Tap("Reload");
            await Wait(()=>Has("Conversation") && Get<Button>("Reload").IsEnabled,"listed again");
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"reopened");
            Check(Get<TextBox>("Draft").Text=="Guardar para depois","draft restored");
            Tap("RoomInfo"); Tap("WorkPlan");
            Check(Has("NewMission") && lab.Keys.Count==0,"restored existing plan without sending");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 303 rooms, conversation hidden beyond cap, personal plan and unsent draft restored on new activity");
            return true;
        }
        if (scenario=="--board")
        {
            window.Width=360;
            window.Height=704;
            bool Shown(string part)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(part)==true);
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"board roster");
            Get<TextBox>("Search").Text="fotografia";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"open group");
            Get<TextBox>("Draft").Text="Escolhi a foto da praça.";
            Tap("RoomInfo");
            Tap("OrgOpen");
            await Wait(()=>Has("OrgUnavailable"),"membership without grants");
            Check(!Shown("Oficina") && !Has("OrgMission"),"not an authority");
            lab.AuthorizeBoard();
            Tap("BoardRefresh");
            await Wait(()=>Named<Button>("OrgMission").Count()==2,"allowed read");
            Check(!Shown("Não exibir") && Shown("Oficina do bairro"),"scoped");
            await Shot("57-organizacao");
            Tap("OrgPeople");
            await Wait(()=>Shown("Coordenação · Curadoria"),"multiple roles grouped");
            Check(Shown("Revisora") && Shown("sem provedor"),"agent not active for inference");
            await Shot("58-pessoas");
            view.Back();
            await Wait(()=>Has("OrgMission"),"team return");
            Tap("OrgMission");
            await Wait(()=>Has("OrgStatus"),"revalidated mission");
            Check(Get<TextBlock>("OrgStatus").Text=="Aguarda etapa" && Shown("Selecionar fotos"),"actual dependency");
            await Shot("59-espera");
            Tap("OrgDependency");
            await Wait(()=>Shown("Seis fotos"),"open prerequisite");
            lab.SubmitPhotos();
            view.Back();
            await Wait(()=>Shown("Em revisão") && Shown("Uma legenda"),"return to dependent");
            view.Back();
            await Wait(()=>Shown("Em revisão"),"review is not acceptance");
            Tap("OrgMission");
            await Wait(()=>Has("OrgStatus"),"revalidated mission");
            Check(Get<TextBlock>("OrgStatus").Text=="Aguarda etapa","review does not release");
            lab.AcceptPhotos();
            view.SetActive(true);
            await Wait(()=>Has("OrgStatus") && Get<TextBlock>("OrgStatus").Text=="Pronta para iniciar","approved releases dependent");
            await Shot("60-pronta");
            Check(Shown("Selecionar fotos") && Shown("Concluída") && Shown("Revisora · Agente sem provedor") && lab.Queued==0,"no automatic worker");
            view.SetActive(false);
            Check(!Has("OrgStatus") && !Shown("Oficina"),"suspend clears projection");
            view.SetActive(true);
            Tap("OrgOpen");
            await Wait(()=>Has("OrgMission"),"revalidated");
            lab.ExpireMembership(true);
            Tap("OrgPeople");
            await Wait(()=>Has("OrgUnavailable"),"expired membership denies new level");
            lab.ExpireMembership(false);
            Tap("BoardRefresh");
            await Wait(()=>Has("OrgMission"),"renewed membership");
            lab.RevokeBoard();
            Tap("OrgMission");
            await Wait(()=>Has("OrgUnavailable"),"access withdrawn");
            Check(!Shown("Oficina") && !Has("OrgMission") && view.Back() && view.Back() &&
                Get<TextBox>("Draft").Text=="Escolhi a foto da praça." && lab.Keys.Count==0 &&
                !store.ReadDrafts()!.Contains("Oficina"),"clear projection only");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS existing organization, no grant denial, grouped roles, scoped dependency navigation, membership expiry, human review advances mission, zero runs, suspend and click after withdrawal without chat loss");
            return true;
        }
        if(scenario is "--copies" or "--my-files")
        {
            window.Width=360;
            window.Height=704;
            const string phrase="viagem sintética 2026";
            void Fill(string name,string text)=>Get<TextBox>(name).Text=text;
            bool Shown(string text)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(text)==true);
            async Task Room(string name)
            {
                await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"rooms");
                Fill("Search",name);
                await Wait(()=>Named<Button>("Conversation").Count()==1,"destination");
                Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
            }
            async Task<PersonalCopy> SaveCopy(string action)
            {
                Tap(action);
                Fill("CopyPassword",phrase); Fill("CopyConfirm",phrase); Tap("CopyProceed");
                await Wait(()=>Shown("Cópia salva") || Get<TextBlock>("CopyStatus").Text!="","write");
                Check(Shown("Cópia salva"),"saved: "+Get<TextBlock>("CopyStatus").Text);
                Tap("CopyBack");
                return PersonalCopy.Open(File.ReadAllBytes(copyPath),phrase);
            }
            async Task ReadCopy()
            {
                Tap("PersonalFiles"); Tap("CopyOpen");
                await Wait(()=>Has("CopyPassword"),"picked");
                Fill("CopyPassword",phrase); Tap("CopyProceed");
                await Wait(()=>Has("CopyRestore") || Shown("será mantido") || Shown("somente leitura"),"preview");
            }
            if(scenario=="--my-files")
            {
                lab.DeliveryCase();
                await lab.Respond(OrgOp.Submit,title:"Catálogo inicial",detail:"Folha um",self:true);
                await lab.Respond(OrgOp.Return,detail:"Comentário de outra pessoa");
                await lab.Respond(OrgOp.Submit,title:"Catálogo revisto",detail:"Folha dois",self:true);
                Tap("Connect"); await Room("fotografia");
                Tap("RoomInfo"); Tap("OrgOpen");
                await Wait(()=>Has("OrgMission"),"missions");
                Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Preparar catálogo.")==true));
                await Wait(()=>Has("OrgTimeline"),"activity"); Tap("OrgTimeline");
                await Wait(()=>Has("OwnSubmissions"),"my work");
                var receipt=await SaveCopy("OwnSubmissions");
                Check(receipt.Submissions is [{Round:1},{Round:2}] && receipt.Plan==null && receipt.Text==null,"two rounds");
                view.Dispose(); view=Open(); window.Content=view;
                await Room("fotografia"); Tap("RoomInfo");
                onPicker=()=>{ view.SetActive(false); Dispatcher.UIThread.Post(()=>view.SetActive(true)); };
                await ReadCopy();
                Check(Shown(receipt.Submissions![0].Sent.ToLocalTime().ToString("dd/MM/yyyy")) && Shown("Catálogo inicial") && Shown("Folha dois") && !Shown("outra pessoa") && !Has("CopyRestore"),"own text only");
                await Shot("190-envios");
                Console.WriteLine("PASS 360dp picker resume, own two rounds reopened read-only from file, reviewer comment excluded");
            }
            else
            {
                Tap("Connect"); await Room("viagem");
                const string note="Conferir o horário da trilha.";
                if(Has("Quote")) Tap("Quote");
                Fill("Draft",note); Tap("RoomInfo"); Tap("WorkPlan");
                Fill("PlanName","Roteiro"); Tap("SavePlan");
                Tap("Team"); Tap("NewPerson"); Fill("RoleName","Lia"); Fill("Brief","Logística"); Tap("SaveRole"); view.Back();
                Tap("NewMission"); Fill("MissionTitle","Escolher trajeto"); Fill("Acceptance","Mapa atualizado"); Tap("SaveMission");
                Tap("Mission"); Tap("BeginMission"); Tap("SubmitMission"); Fill("WorkNote","Ônibus"); Fill("Evidence","Mapa"); Tap("CommitStep");
                Tap("ReviseMission"); Fill("WorkNote","Confirmar linha"); Tap("CommitStep");
                Tap("SubmitMission"); Fill("WorkNote","Linha 5"); Fill("Evidence","Mapa novo"); Tap("CommitStep");
                view.Back(); view.Back();
                Tap("PersonalFiles"); await Shot("187-copias");
                var draftCopy=await SaveCopy("CopyDraft");
                Check(draftCopy==new PersonalCopy(Text:note),"only draft");
                var firstFile=File.ReadAllBytes(copyPath);
                await ReadCopy(); Check(!Has("CopyRestore"),"draft retained"); Tap("CopyBack");
                Tap("PersonalFiles");
                var plan=await SaveCopy("CopyPlan");
                Check(plan.Plan?.Team.Single().Current.Name=="Pessoa local 1" && plan.Plan.Missions.Single().Attempts is [{Correction:"Confirmar linha"},{Result:"Linha 5"}],"personal history");
                await ReadCopy(); Check(!Has("CopyRestore"),"plan retained"); Tap("CopyBack");
                view.Dispose(); view=Open(); window.Content=view;
                await Room("estúdio"); Tap("RoomInfo");
                onPicker=()=>{ view.SetActive(false); Dispatcher.UIThread.Post(()=>view.SetActive(true)); };
                await ReadCopy(); await Shot("188-destino");
                Tap("CopyRestore"); Tap("CopyView"); Check(Shown("Restaurado de arquivo"),"local provenance"); Tap("Mission");
                Check(Has("PastReviews") && Shown("Linha 5"),"review state restored");
                view.Back(); view.Back();
                File.WriteAllBytes(copyPath,firstFile);
                await ReadCopy(); await Shot("189-rascunho"); Tap("CopyRestore");
                Check(Get<TextBox>("Draft").Text==note && !Body(note) && store.ReadDrafts()!.Contains("\"Audience\":\""),"unsent with destination");
                view.Dispose(); view=Open(); window.Content=view;
                await Room("estúdio"); Check(Get<TextBox>("Draft").Text==note,"persisted");
                Tap("RoomInfo"); Tap("WorkPlan"); Tap("Mission");
                Check(Has("PastReviews") && Shown("Linha 5"),"plan persisted");
                Console.WriteLine("PASS 360dp picker resume, protected files, private draft only, existing destinations retained, anonymized profile, two attempts and adjustment restored after restart without sending");
            }
            view.Dispose(); window.Close(); File.Delete(copyPath); return true;
        }
        if (scenario=="--plan")
        {
            window.Width=360;
            window.Height=704;
            void Fill(string field,string value)=>Get<TextBox>(field).Text=value;
            bool TextShown(string piece)=>view.GetLogicalDescendants().OfType<TextBlock>()
                .Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(piece)==true);
            async Task Chat(string query)
            {
                await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
                Fill("Search",query);
                await Wait(()=>Named<Button>("Conversation").Count()==1,"room match");
                Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"ready");
            }
            Tap("Connect");
            await Chat("viagem");
            Fill("Draft","Depois a gente se encontra.");
            Tap("RoomInfo");
            await Shot("50-conversa");
            Tap("WorkPlan");
            Fill("PlanName","Viagem à serra");
            store.FailWrite=true;
            Tap("SavePlan");
            Check(Has("PlanError") && !Has("NewMission") && Get<TextBox>("PlanName").Text=="Viagem à serra","no partial plan");
            store.FailWrite=false;
            Tap("SavePlan");
            Tap("Team");
            Tap("NewAgent");
            Fill("RoleName","Guia");
            Fill("Brief","Compare trajetos acessíveis e cite as fontes.");
            await Shot("51-agente");
            Tap("SaveRole");
            Tap("NewPerson");
            Fill("RoleName","Lia");
            Fill("Brief","Logística");
            Tap("SaveRole");
            await Shot("52-equipe");
            view.Back();
            Tap("NewMission");
            Fill("MissionTitle","Conferir trajetos");
            Fill("Acceptance","Dois trajetos acessíveis.");
            Tap("SaveMission");
            Tap("NewMission");
            Fill("MissionTitle","Montar roteiro");
            Fill("Acceptance","Incluir trajeto e horários.");
            Named<RadioButton>("ChooseRole").ElementAt(1).IsChecked=true;
            Get<CheckBox>("DependsOn").IsChecked=true;
            await Shot("53-dependencia");
            Tap("SaveMission");
            await Shot("54-plano");
            Tap("Mission");
            Tap("EditMission");
            Get<CheckBox>("DependsOn").IsChecked=true;
            Tap("SaveMission");
            Check(TextShown("circular"),"cycle stopped");
            view.Back();
            Tap("PlanDiscard");
            view.Back();
            Tap("Team");
            Tap("Profile");
            Fill("Brief","Revisar distâncias.");
            Tap("SaveRole");
            view.Back();
            Tap("Mission",1);
            Check(!Has("BeginMission") && TextShown("Aguarda") && TextShown("Compare trajetos") && !TextShown("Revisar distâncias"),"frozen role and prerequisite");
            Tap("Dependency");
            Check(Has("BeginMission") && view.Back() && Has("TakeOver"),"back to dependent");
            view.Back();
            Tap("Mission");
            Tap("BeginMission");
            Tap("BlockMission");
            Fill("WorkNote","Falta o mapa da estação.");
            Tap("CommitStep");
            await Shot("55-impedimento");
            Check(Has("ResumeMission") && !Has("SubmitMission"),"blocked");
            view.Dispose();
            view=Open();
            window.Content=view;
            await Chat("estúdio");
            Tap("RoomInfo"); Tap("WorkPlan");
            Check(Has("PlanName") && !TextShown("Viagem à serra"),"other room has no plan");
            Fill("PlanName","Plano do estúdio");
            Tap("SavePlan");
            view.Back(); view.Back(); view.Back();
            await Chat("viagem");
            Tap("RoomInfo"); Tap("WorkPlan"); Tap("Mission");
            Check(TextShown("Falta o mapa"),"resumed impediment");
            Tap("ResumeMission"); Tap("SubmitMission");
            Fill("WorkNote","Trilha e ônibus");
            Tap("CommitStep");
            Check(Has("PlanError") && !Has("AcceptMission"),"require evidence");
            Fill("Evidence","Mapa do parque");
            Tap("CommitStep");
            Tap("ReviseMission");
            Fill("WorkNote","Incluir deslocamento até a estação.");
            Tap("CommitStep");
            Tap("SubmitMission");
            Fill("WorkNote","Ônibus direto e trilha da estação.");
            Fill("Evidence","Mapa atualizado do parque");
            Tap("CommitStep");
            await Shot("56-revisao");
            var history=Get<Expander>("PastReviews");
            Check(!history.IsExpanded && TextShown("Resultado atual"),"distinguish current attempt");
            history.IsExpanded=true;
            await Wait(()=>TextShown("Mapa do parque") && TextShown("Incluir deslocamento"),"previous attempt retained");
            Tap("AcceptMission");
            view.Back();
            Tap("Mission");
            Check(!Has("BeginMission") && Has("TakeOver") && TextShown("Sem execução"),"never simulate agent");
            Tap("TakeOver"); Tap("BeginMission"); Tap("CancelMission");
            Check(Has("ConfirmCancel"),"cancel confirmation");
            view.Back();
            Check(Has("SubmitMission"),"cancel aborted");
            Tap("CancelMission"); Tap("ConfirmCancel");
            Check(TextShown("Cancelada") && !Has("SubmitMission"),"terminal");
            view.Back(); view.Back(); view.Back();
            Check(Get<TextBox>("Draft").Text=="Depois a gente se encontra." && lab.Keys.Count==0 && lab.Queued==0,"no side effects, keep draft");
            Tap("RoomInfo"); Tap("WorkPlan");
            lab.DroppedRoom=lab.DenyRoom=true;
            view.SetActive(true);
            await Wait(()=>Has("Search") && !store.ReadDrafts()!.Contains("Viagem"),"room access withdrawn");
            Check(lab.Revocations==0 && !Has("Mission"),"resource scope only");
            await Chat("estúdio");
            Tap("RoomInfo"); Tap("WorkPlan");
            Check(TextShown("Plano do estúdio"),"other organization still private and available");
            view.Back(); view.Back(); view.Back();
            Tap("Account");
            Check(TextShown("apaga os planos"),"visible logout effect");
            Tap("Logout"); Tap("ConfirmLogout");
            await Wait(()=>Has("Connect") && store.EmptyDrafts,"session wipe");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS room-scoped plan, write failure, roles and version pin, dependency cycle, block/reopen, evidence/rework, personal acceptance, takeover, cancel, no jobs, revocation");
            return true;
        }
        if (scenario=="--reply-session")
        {
            window.Width=360; window.Height=704;
            lab.Invite(answers:true);
            using var authority=new CancellationTokenSource();
            bool wrong=true, outage=false;
            CancellationToken lifetime=default;
            replies=(binding,ended)=>{
                lifetime=ended;
                if(outage) throw new IOException();
                return new(wrong?binding with {Subject="outra"}:binding,lab.Receipts!,authority.Token);
            };
            async Task Room()
            {
                await Wait(()=>Named<Button>("Conversation").Count()==4,"roster");
                Get<TextBox>("Search").Text="planejamento"; Tap("Conversation");
                await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"thread");
            }
            Tap("Connect"); await Room();
            Get<TextBox>("Draft").Text="Cancelar antes de processar"; Tap("Send");
            await Wait(()=>Has("OrderDetails") && Get<TextBox>("Draft").IsEnabled,"queued");
            Tap("OrderDetails"); Tap("Cancel"); lab.DropCancel=true; Tap("ConfirmCancel");
            await Wait(()=>Has("RunState") && Get<TextBlock>("RunState").Text=="Cancelado","cancel reconciled");
            Check(!Has("FindResult") && lab.CancelEffects==1,"no result after lost cancellation receipt");
            view.Back();
            Get<TextBox>("Draft").Text="Qual o último trem?"; Tap("Send");
            await Wait(()=>Named<Button>("OrderDetails").Count()==2 && Get<TextBox>("Draft").IsEnabled,"second queued");
            Get<TextBox>("Draft").Text="Checar a volta"; view.SetActive(false); view.Dispose();
            await Task.Run(()=>lab.DeliverAnswersAsync(1));
            view=Open(); window.Content=view; await Room();
            Tap("OrderDetails",1);
            Check(Get<Button>("FindResult").Content?.ToString()=="Buscar documento","wrong account rejected");
            view.Back(); wrong=false; outage=true; Tap("OrderDetails",1);
            Check(Has("RetryReceipts") && !Has("AnswerText"),"receipt service offline");
            await Shot("289-indisponivel");
            outage=false; Tap("RetryReceipts");
            Check(Get<Button>("FindResult").Content?.ToString()=="Buscar resposta","source recovered");
            outage=true; Tap("FindResult");
            await Wait(()=>Has("RetryResult") && !Has("AnswerText"),"outage between tap and lookup");
            outage=false; Tap("RetryResult");
            await Wait(()=>Has("AnswerText"),"verified reply");
            Check(Get<SelectableTextBlock>("AnswerText").Text=="O último trem sai às 17h.","exact reply");
            await Shot("290-resposta");
            authority.Cancel();
            await Wait(()=>Has("RunState") && !Has("AnswerText"),"revoke clears open answer");
            Check(Get<Button>("FindResult").Content?.ToString()=="Buscar documento" && !lifetime.IsCancellationRequested,"independent scope");
            view.Back();
            Check(Get<TextBox>("Draft").Text=="Checar a volta" && lab.Keys.Count==2 && lab.CancelEffects==1 &&
                lab.ReceiptCount==1 && lab.Queued==0,"no repeat or loss");
            view.Dispose(); window.Close();
            Check(lifetime.IsCancellationRequested,"host notified");
            Console.WriteLine("PASS 360dp host: cancellation reply lost, one worker receipt after close, wrong subject, outage before and during lookup, retry, revoke, draft and session lifetime");
            return true;
        }
        if (scenario=="--answer")
        {
            window.Width=360;
            window.Height=704;
            lab.Invite(answers:true);
            Tap("Connect");
            async Task EnterRoom()
            {
                await Wait(()=>Named<Button>("Conversation").Count()==4,"ready");
                Get<TextBox>("Search").Text="planejamento";
                Tap("Conversation");
                await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"room");
            }
            await EnterRoom();
            const string market="A que horas abre a feira?";
            const string train="Qual o último trem?";
            var sentCount=0;
            foreach(var question in new[]{market,train})
            {
                Get<TextBox>("Draft").Text=question;
                Tap("Send");
                ++sentCount;
                await Wait(()=>Named<Button>("OrderDetails").Count()==sentCount && Get<TextBox>("Draft").IsEnabled,"sent");
            }
            await Task.Run(()=>lab.DeliverAnswersAsync());
            view.SetActive(true);
            await Wait(()=>Body("A feira abre às 8h, na praça.") && Body("O último trem sai às 17h."),"ordinary history");
            Tap("OrderDetails");
            Check(Get<Button>("FindResult").Content?.ToString()=="Buscar documento","v1 without explicit receipt capability");
            Check(Get<TextBlock>("RunState").Text=="Processamento concluído" && !Has("AnswerText"),"completion alone is not verified delivery");
            Tap("FindResult");
            await Wait(()=>Has("ReturnToChat"),"no unverified association");
            Check(!Has("AnswerText") && !Has("DocumentText"),"do not infer from history");
            Tap("ReturnToChat");
            Get<TextBox>("Draft").Text="Vamos combinar o horário.";
            Check(view.Back(),"close room");
            view.Dispose();
            view=Open();
            window.Content=view;
            await EnterRoom();
            await Shot("45-historico");
            Tap("OrderDetails");
            Check(Get<Button>("FindResult").Content?.ToString()=="Buscar resposta","receipt capability");
            await Shot("46-consultar");
            lab.ForgeAnswer=true;
            Tap("FindResult");
            await Wait(()=>Has("DocumentError"),"wrong text in otherwise real message");
            Check(!Has("AnswerText") && Get<TextBlock>("DocumentRequest").Text==market,"keep own prompt only, no forged bytes");
            lab.ForgeAnswer=false;
            Tap("RetryResult");
            await Wait(()=>Has("AnswerText"),"verified text");
            Check(Get<SelectableTextBlock>("AnswerText").Text=="A feira abre às 8h, na praça." &&
                Get<TextBlock>("DocumentRequest").Text==market,"exact first execution");
            await Shot("47-resposta");
            Tap("LocateAnswer");
            await Wait(()=>Has("ReplyContext"),"locate exact original reply");
            Check(Get<TextBlock>("ReplyContext").Text!.Contains(market) &&
                Get<TextBox>("Draft").Text=="Vamos combinar o horário." && !Has("AnswerText") &&
                Get<TextBlock>("ReplyContext").Parent is StackPanel bubble &&
                bubble.Children.OfType<SelectableTextBlock>().Single().Text=="A feira abre às 8h, na praça.",
                "verified jump, adjacent citation and draft");
            await Shot("48-na-conversa");
            Tap("OrderDetails");
            Tap("FindResult");
            await Wait(()=>Has("AnswerText"),"reopen");
            var restoreReceipt=lab.CrossReceipt(market);
            view.SetActive(true);
            await Wait(()=>Has("DocumentError"),"crossed receipt while reading");
            Check(!Has("AnswerText") && view.Back() && view.Back(),"drop stale result");
            Tap("OrderDetails");
            Tap("FindResult");
            await Wait(()=>Has("ReturnToChat"),"no answer when receipt invalid");
            Check(!Has("AnswerText"),"same agent and room insufficient");
            Tap("ReturnToChat");
            Tap("OrderDetails",1);
            Tap("FindResult");
            await Wait(()=>Has("ReturnToChat"),"same delivery claimed by both receipts");
            Check(!Has("AnswerText"),"even the matching text must have a unique source");
            restoreReceipt();
            Tap("ReturnToChat");
            Tap("OrderDetails",1);
            Tap("FindResult");
            await Wait(()=>Has("AnswerText"),"verified second answer");
            Check(Get<SelectableTextBlock>("AnswerText").Text=="O último trem sai às 17h." &&
                Get<TextBlock>("DocumentRequest").Text==train,"no cross-talk");
            lab.WithdrawWork();
            view.SetActive(true);
            await Wait(()=>Has("DocumentError"),"withdraw grant during read");
            Check(!Has("AnswerText") && !Has("DocumentRequest") && view.Back() && !Has("FindResult") && !Has("RunState") && view.Back() &&
                Get<TextBox>("Draft").Text=="Vamos combinar o horário." && !store.ReadDrafts()!.Contains("praça") &&
                lab.ReceiptCount==2 && lab.Keys.Count==2 && lab.FileReads==0,"no replay, persisted reply or attachment probe");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS two worker receipts, v1 fallback, forged body, exact answer after reopen, jump with draft, crossed receipt, revocation, no replay");
            return true;
        }
        if (scenario=="--roster")
        {
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"initial roster");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"ready");
            Get<TextBox>("Draft").Text="Avise quando estiver pronto.";
            Tap("Send");
            await Wait(()=>Has("OrderDetails"),"active task");
            Check(view.Back(),"list");
            await Wait(()=>Has("Orders") && Get<Button>("Reload").IsEnabled,"room and order");
            Get<TextBox>("Search").Text="roteiro";
            var old=Get<Button>("Conversation");
            lab.DroppedRoom=true;
            lab.HoldOrders=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Tap("Reload");
            await Wait(()=>lab.WaitingForOrders,"membership received while work query outstanding");
            Check(!Has("Conversation"),"removed before secondary request finishes");
            old.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Get<TextBox>("Search").Text="";
            Check(!Has("Draft") && Named<Button>("Conversation").Count()==3,"stale click ignored");
            Tap("Account");
            Check(Has("Logout"),"safe account view");
            lab.HoldOrders.SetResult();
            Check(view.Back(),"return to refreshed list");
            await Wait(()=>Get<Button>("Reload").IsEnabled,"complete older read");
            Check(Named<Button>("Conversation").Count()==3 && lab.Keys.Count==1,"no resurrection");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS revoked room while refreshing orders, stale tap, search, account, no resurrection");
            return true;
        }
        if (scenario=="--boundary")
        {
            lab.CreationEnabled=lab.DuplicateDeclaration=true;
            Tap("Connect");
            async Task Room()
            {
                await Wait(()=>Named<Button>("Conversation").Count()==3,"inbox");
                Check(!Has("NewRoom"),"a contradictory grant cannot expose a creation action");
                Get<TextBox>("Search").Text="roteiro";
                Tap("Conversation");
                await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"ready");
            }
            await Room();
            const string retryBody="Confirme o embarque.";
            Get<TextBox>("Draft").Text=retryBody;
            lab.OtherReceipt=true;
            Tap("Send");
            await Wait(()=>Has("Resend") && Get<Button>("Resend").IsEnabled,"discard crossed receipt");
            Check(Get<TextBox>("Draft").Text==retryBody && lab.Count(retryBody)==1,"retain uncertain send");
            view.Dispose();
            lab.OtherReceipt=false;
            view=Open();
            window.Content=view;
            await Room();
            Check(Has("Resend") && lab.Keys.Count==1,"no automatic resend");
            Tap("Resend"); Tap("RetryText");
            await Wait(()=>Has("Send") && Body(retryBody) && Get<TextBox>("Draft").Text=="","confirmed");
            Check(lab.Keys.Count==2 && lab.Keys.Distinct().Count()==1 && lab.Count(retryBody)==1,"same key after restart");
            lab.WrongSubject=true;
            view.SetActive(true);
            await Wait(()=>!Has("Body") && store.Load()==null,"reject changed identity");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS catalog ambiguity, receipt from another chat, restart with same key, account change");
            return true;
        }
        if (scenario=="--again")
        {
            var waiting=new Mai.Client.MessagesInbox.Work("exec","agent","Mai","waiting");
            var fingerprint=Request.Fingerprint("room","message",waiting);
            Check(fingerprint!=null && Request.Status(waiting.State)=="Aguardando" &&
                Request.Fingerprint("room","message",waiting with {State="paused"})!=fingerprint &&
                Request.Fingerprint("room","message",waiting with {State="running"})==null,"waiting is actionable, not a grant");
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"inbox");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"compose");
            Get<TextBox>("Draft").Text="Confira o roteiro.";
            Tap("Send");
            await Wait(()=>Has("OrderDetails"),"request");
            Tap("OrderDetails");
            await Wait(()=>Has("PauseTask"),"queue");
            Tap("PauseTask");
            bool Stored()=>System.Text.Json.Nodes.JsonNode.Parse(store.ReadDrafts()!)!["Viewed"]!=null;
            await Wait(()=>Has("ResumeTask") && Stored(),"pause acknowledged");
            Tap("ResumeTask");
            await Wait(()=>Has("PauseTask") && !Stored(),"same open room, revision changed");
            Check(view.Back(),"detail to chat");
            await lab.PauseElsewhereAsync();
            view.SetActive(false);
            view.SetActive(true);
            await Wait(()=>Get<TextBlock>("Progress").Text!.Contains("Pausado"),"second pause");
            Check(view.Back(),"inbox");
            await Wait(()=>Has("OrderUpdates") && Has("OrderNotice"),"fresh update on a later pause");
            Check(lab.ControlCount==3 && lab.Keys.Count==1 && !Stored(),"one job, no inferred consent");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS waiting notice and repeat pause after resumed execution within the same room");
            return true;
        }
        if (scenario=="--updates")
        {
            window.Width=360;
            window.Height=700;
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"open inbox");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"compose");
            for(var i=1;i<=2;i++)
            {
                Get<TextBox>("Draft").Text=i==1 ? "Organize os passeios de sábado." : "Veja o horário do trem.";
                Tap("Send");
                await Wait(()=>Named<Button>("OrderDetails").Count()==i && Get<TextBox>("Draft").IsEnabled,"queued");
            }
            Get<TextBox>("Draft").Text="Vou confirmar com a turma.";
            Check(view.Back(),"leave room");
            await Wait(()=>Has("Orders") && Has("Drafts"),"running");
            Check(!Has("OrderUpdates") && !Has("OrderNotice") &&
                Get<Button>("Orders").Content?.ToString()=="Pedidos · 2","pending count preserved");
            view.Dispose();
            await Task.Run(()=>lab.DeliverManyAsync(2));
            view=Open();
            window.Content=view;
            await Wait(()=>Has("OrderNotice") && Has("OrderUpdates") && Has("NewCount"),"distinct notices on restart");
            Check(Get<TextBlock>("OrderNotice").Text=="Pedidos atualizados" &&
                Avalonia.Automation.AutomationProperties.GetName(Get<Button>("Orders"))!.Contains("2 atualizações"),"visible and accessible");
            await Shot("42-avisos");
            Tap("Orders");
            await Wait(()=>Named<TextBlock>("UnseenOrder").Count()==2 && !Has("MoreSummaries"),"two unseen");
            await Shot("43-atualizacoes");
            Get<TextBox>("Search").Text="passeios";
            await Wait(()=>Named<Button>("Order").Count()==1,"filter");
            Tap("Order");
            await Wait(()=>Named<Button>("OrderDetails").Count()==2,"anchored");
            Check(view.Back(),"leave without consulting state");
            await Wait(()=>Has("UnseenOrder"),"opening conversation is not acknowledgment");
            Get<TextBox>("Search").Text="";
            Check(Named<TextBlock>("UnseenOrder").Count()==2,"filter did not hide updates");
            Tap("Order");
            await Wait(()=>Named<Button>("OrderDetails").Count()==2,"two completed tasks");
            int Stored()=>System.Text.Json.Nodes.JsonNode.Parse(store.ReadDrafts()!)!["Viewed"]?.AsArray().Count ?? 0;
            store.FailWrite=true;
            Tap("OrderDetails");
            await Wait(()=>Get<TextBlock>("RunState").IsLoaded,"visible despite storage failure");
            store.FailWrite=false;
            Check(Stored()==0 && view.Back(),"failed local acknowledgement preserves notice");
            Tap("OrderDetails");
            await Wait(()=>Has("RunState") && Stored()==1,"acknowledge exact visible detail");
            Check(!store.ReadDrafts()!.Contains("completed") && !store.ReadDrafts()!.Contains("passeios") &&
                !store.ReadDrafts()!.Contains("Feira do parque"),"no stored task data");
            view.Dispose();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("OrderNotice"),"persistent notice");
            Check(Get<TextBlock>("OrderNotice").Text=="Processamento concluído","one update remains");
            Tap("Orders");
            await Wait(()=>Named<TextBlock>("UnseenOrder").Count()==1,"only unacknowledged");
            await Shot("44-restante");
            Check(Get<Button>("Order").GetLogicalDescendants().OfType<TextBlock>().Any(x=>x.Name=="UnseenOrder"),
                "unseen ordered first");
            lab.WithdrawWork();
            view.SetActive(false);
            view.SetActive(true);
            await Wait(()=>!Has("Order") && !Has("OrderUpdates") && Stored()==0,"revoke and purge");
            Tap("All");
            Check(!Has("OrderNotice") && Has("Drafts") && store.ReadDrafts()!.Contains("confirmar") &&
                lab.Keys.Count==2 && lab.FileReads==0,"no stale notices, lost drafts, resend or file probes");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS live updates, active and unread counts distinct, exact foreground acknowledgment, restart, grant loss, zero file reads");
            return true;
        }
        if (scenario is "--far" or "--same")
        {
            window.Width=360;
            window.Height=704;
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"chat");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"room");
            const string prompt="Envie o roteiro.";
            Get<TextBox>("Draft").Text=prompt;
            Tap("Send");
            await Wait(()=>Has("OrderDetails") && Get<TextBox>("Draft").IsEnabled,"sent");
            const string farDraft="Confirmar horário";
            Get<TextBox>("Draft").Text=farDraft;
            Get<TextBox>("Draft").SelectionStart=10;
            Get<TextBox>("Draft").SelectionEnd=farDraft.Length;
            if (scenario=="--same")
            {
                await Task.Run(lab.DeliverAsync);
                view.SetActive(true);
                await Wait(()=>Has("OpenDocument") && Has("OrderDetails"),"same page delivery");
                Tap("OrderDetails");
                Tap("FindResult");
                await Wait(()=>Has("LocateAnswer"),"confirmed link");
                Tap("LocateAnswer");
                await Wait(()=>Has("ReplyContext"),"context");
                var open=Get<Button>("OpenDocument");
                Check(open.IsFocused && Avalonia.Automation.AutomationProperties.GetName(open)!.Contains(prompt),
                    "focus document action with prompt");
                Tap("OpenDocument");
                await Wait(()=>Has("DocumentText"),"direct file");
                lab.WithdrawWork();
                view.SetActive(true);
                await Wait(()=>Has("DocumentError"),"access interrupted");
                Check(view.Back() && !Has("ReplyContext") && !Has("OrderDetails") && Body(prompt) &&
                    Get<TextBox>("Draft").Text==farDraft,"no stale work, chat available");
                view.Dispose();
                window.Close();
                Console.WriteLine("PASS same page: accessible document focus, remove stale work and context on revocation, retain chat");
                return true;
            }
            Check(view.Back(),"leave");
            view.Dispose();
            lab.Advance(peerOnly:true);
            await Task.Run(lab.DeliverAsync);
            lab.Advance();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Orders"),"index");
            Tap("Orders");
            await Wait(()=>Has("Order"),"find original");
            Tap("Order");
            await Wait(()=>Has("OrderDetails") && Has("Newer"),"old window");
            Check(!Has("OpenDocument"),"delivery elsewhere");
            Tap("OrderDetails");
            Tap("FindResult");
            await Wait(()=>Has("MoreResults"),"next");
            Tap("MoreResults");
            await Wait(()=>Has("DocumentText") && Has("LocateAnswer"),"verified remote page");
            Tap("LocateAnswer");
            await Wait(()=>Has("ReplyContext") && Has("OpenDocument"),"resolved contiguous window");
            Check(Get<TextBlock>("ReplyContext").Text!.Contains(prompt) && Has("Older") && Has("Newer") &&
                !Body(prompt) && Get<TextBox>("Draft").SelectedText=="horário" && lab.Keys.Count==1,
                "no spliced delivery or lost selection");
            await Shot("49-entrega");
            Tap("OpenDocument");
            await Wait(()=>Has("DocumentText"),"from history");
            lab.WithdrawWork();
            view.SetActive(true);
            await Wait(()=>Has("DocumentError"),"withdraw executions.read only");
            Check(!Has("DocumentText") && !Has("DocumentRequest") && view.Back(),"no stale file");
            Tap("Older");
            await Wait(()=>Body(prompt),"previous window");
            Check(!Has("OrderDetails") && !Has("ReplyContext") && Get<TextBox>("Draft").Text==farDraft &&
                lab.Keys.Count==1 && !store.ReadDrafts()!.Contains("Feira do parque"),"one send, no stale metadata or export");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS jump across 42 messages, contiguous earlier/later pages, selection, revoke executions.read during document, no replay");
            return true;
        }
        if (scenario=="--result")
        {
            window.Width=360;
            window.Height=704;
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"chat");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"chat open");
            const string original="Organize os passeios de sábado.";
            const string later="Qual o último trem para o centro?";
            async Task SendOrder(string prompt,int count)
            {
                Get<TextBox>("Draft").Text=prompt;
                Tap("Send");
                await Wait(()=>Named<Button>("OrderDetails").Count()==count && Get<TextBox>("Draft").IsEnabled,"queued");
            }
            await SendOrder(original,1);
            Tap("OrderDetails");
            Check(!Has("FindResult") && view.Back(),"never suggest results on queued work");
            await SendOrder(later,2);
            Get<TextBox>("Draft").Text="Vou confirmar com a turma.";
            Get<TextBox>("Draft").SelectionStart=4;
            Get<TextBox>("Draft").SelectionEnd=13;
            Check(view.Back(),"preserve draft");
            view.Dispose();
            lab.Advance(peerOnly:true);
            await Task.Run(()=>lab.DeliverManyAsync(2));
            var first=lab.OldestDelivered;
            Check(first is original or later,"worker identifies original message");
            int index=first==original ? 0 : 1;
            var expected=index==0 ? "Feira do parque" : "Trem das 17h";
            lab.Advance();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Orders"),"restore orders");
            Tap("Orders");
            Get<TextBox>("Search").Text=index==0 ? "passeios" : "trem";
            await Wait(()=>Named<Button>("Order").Count()==1,"own request");
            Tap("Order");
            await Wait(()=>Named<Button>("OrderDetails").Count()==2 && Has("Newer"),"old request");
            Tap("OrderDetails",index);
            Check(Get<SelectableTextBlock>("RequestText").Text==first && Has("FindResult") && lab.FileReads==0,"explicit lookup only");
            await Shot("39-pedido");
            Tap("FindResult");
            await Wait(()=>Has("MoreResults"),"bounded page");
            Check(Get<TextBlock>("DocumentRequest").Text==first && !Has("FindResult") && lab.FileReads==0 && !Has("DocumentText"),"no eager download");
            await Shot("40-buscar");
            lab.Offline=true;
            Tap("MoreResults");
            await Wait(()=>Has("RetryResult"),"offline, try same page");
            lab.Offline=false;
            Tap("RetryResult");
            await Wait(()=>Has("DocumentText"),"matched result");
            Check(Get<SelectableTextBlock>("DocumentText").Text!.Contains(expected) &&
                Get<TextBlock>("DocumentRequest").Text==first && lab.FileReads==2,"ignored other task's newer document");
            await Shot("41-resultado");
            var opened=Get<SelectableTextBlock>("DocumentText");
            view.SetActive(true);
            await Wait(()=>lab.FileReads==3,"exact visible delivery rechecked");
            Check(ReferenceEquals(opened,Get<SelectableTextBlock>("DocumentText")),"no redraw on unchanged file");
            lab.Alter=true;
            view.SetActive(true);
            await Wait(()=>Has("DocumentError"),"changed bytes while reading");
            Check(!Has("DocumentText") && !Has("DocumentRequest"),"clear on failed validation");
            lab.Alter=false;
            Check(view.Back() && Has("FindResult") && !Has("DocumentText") && view.Back() && Has("Draft"),"document to task to chat");
            Check(Get<TextBox>("Draft").SelectedText=="confirmar" && Has("Newer") && !Has("OpenDocument"),
                "preserve draft, selection and original timeline");
            Tap("OrderDetails",1-index);
            lab.HoldFile=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Tap("FindResult");
            await Wait(()=>Has("MoreResults"),"second request");
            Tap("MoreResults");
            await Wait(()=>lab.FileReads==5,"delayed artifact");
            Check(view.Back(),"cancel read");
            lab.HoldFile.SetResult();
            lab.HoldFile=null;
            Tap("FindResult");
            await Wait(()=>Has("MoreResults"),"fresh read");
            lab.BlockAfterFile=true;
            Tap("MoreResults");
            await Wait(()=>Has("DocumentError"),"revoked in flight");
            Check(!Has("DocumentText") && !Has("DocumentRequest") && lab.Keys.Count==2 &&
                !store.ReadDrafts()!.Contains(expected),"no stale or persisted result, no new mutation");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS two orders, late delivery across pages, bounded lookup and retry, exact source, foreground recheck, back stack, draft, late response and revocation");
            return true;
        }
        if (scenario=="--recipient")
        {
            window.Width=360;
            window.Height=660;
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"home");
            Get<TextBox>("Search").Text="roteiro";
            Tap("Conversation");
            await Wait(()=>Has("Attach") && Get<Button>("Attach").IsEnabled,"picker");
            lab.Offline=true;
            Tap("Attach");
            await Wait(()=>Has("InsertText"),"compose offline");
            Check(Get<TextBlock>("Destination").Text=="Roteiro de viagem" &&
                !Get<TextBlock>("Recipients").Text!.Contains("Lia"),"initial audience");
            await Shot("37-destino");
            Tap("InsertText");
            var body=Get<TextBox>("Draft").Text!;
            view.SetActive(false);
            view.Dispose();
            lab.AddParticipant();
            lab.Offline=false;
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Drafts"),"reopen");
            Tap("Drafts");
            Tap("Conversation");
            await Wait(()=>Has("Send") && Get<Button>("Send").IsEnabled,"recover");
            Tap("Send");
            await Wait(()=>Has("ConfirmAudience"),"stop for new recipients");
            Check(Get<TextBlock>("Recipients").Text!.Contains("Lia") && lab.Keys.Count==0,"no post");
            await Shot("38-conferir");
            Check(view.Back() && Get<TextBox>("Draft").Text==body,"retain original");
            Tap("Send");
            await Wait(()=>Has("ConfirmAudience"),"still unconfirmed");
            Tap("ConfirmAudience");
            Check(lab.Keys.Count==0 && Has("Draft"),"no send on acknowledgment");
            Tap("Send");
            await Wait(()=>Body(body),"explicit re-send");
            Check(lab.Keys.Count==1 && lab.Count(body)==1 && store.EmptyDrafts,"sent once");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS offline attachment, roster changed after restart, back retains draft, only explicit send after review");
            return true;
        }
        if (scenario=="--mobile")
        {
            var safe=new Thickness(8,24,12,20);
            var docked=new Rect(0,300,360,440);
            Check(MainView.ContentInsets(new Size(360,740),safe,docked)==new Thickness(8,24,12,440) &&
                MainView.ContentInsets(new Size(360,300),safe,docked)==safe &&
                MainView.ContentInsets(new Size(360,740),safe,new Rect(90,200,190,100))==safe,"IME overlay, resize and floating");
            lab.CreationEnabled=lab.LargeRoster=true;
            window.Width=360;
            window.Height=300;
            Tap("Connect");
            await Wait(()=>Has("NewRoom") && Get<Button>("NewRoom").IsEnabled,"home");
            Tap("NewRoom");
            await Wait(()=>Named<Button>("PickPerson").Count()==12,"scrollable roster");
            Tap("PickPerson");
            Tap("PickPerson",1);
            var title=Get<TextBox>("RoomTitle");
            title.Text="Organizar a viagem";
            title.Focus();
            window.UpdateLayout();
            var people=Get<ScrollViewer>("PeopleList");
            Check(people.Viewport.Height>=140 && people.Extent.Height>people.Viewport.Height,"contact selection remains reachable");
            void Inside(string name)
            {
                var b=Get<Button>(name);
                var point=b.TranslatePoint(default,view)!.Value;
                Check(point.X>=0 && point.Y>=0 && point.X+b.Bounds.Width<=view.Bounds.Width+1 &&
                    point.Y+b.Bounds.Height<=view.Bounds.Height+1 && b.Bounds.Height>=48,name+" visible and tappable");
            }
            Inside("CreateRoom");
            await Shot("33-grupo-teclado");
            Check(Get<Button>("PickPerson").TranslatePoint(default,people)!.Value.Y+
                Get<Button>("PickPerson").Bounds.Height<=people.Viewport.Height,"first person visible");
            Tap("RevealSearch");
            Check(Has("PeopleSearch"),"recover search while naming");
            people.ScrollToEnd();
            window.UpdateLayout();
            Check(people.Offset.Y>0 && view.Back(),"leave group");
            Get<TextBox>("Search").Text="roteiro";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"thread");
            Tap("Quote");
            Tap("Attach");
            await Wait(()=>Has("InsertText"),"choose");
            Tap("InsertText");
            var inputBox=Get<TextBox>("Draft");
            const string message="Na entrada do museu\nÀs oito?\nVamos juntos.\nLevo o mapa.";
            inputBox.Text=message;
            inputBox.SelectionStart=3;
            inputBox.SelectionEnd=10;
            store.FailWrite=true;
            view.SetActive(false);
            await Wait(()=>Has("SaveLocal"),"local save failure");
            window.UpdateLayout();
            Check(Get<ScrollViewer>("History").Viewport.Height>=60,"history above keyboard");
            foreach(var control in new[]{"SaveLocal","RemovePdf","Unquote","Send","Attach"}) Inside(control);
            await Shot("34-compositor-compacto");
            store.FailWrite=false;
            Tap("SaveLocal");
            view.SetActive(true);
            window.Width=740;
            window.Height=360;
            await Wait(()=>view.Bounds.Width==740 && view.Bounds.Height==360,"landscape");
            window.UpdateLayout();
            Inside("Send");
            window.Width=412;
            window.Height=820;
            await Wait(()=>view.Bounds.Width==412 && view.Bounds.Height==820,"portrait");
            window.UpdateLayout();
            Check(inputBox.MaxLines==5 && inputBox.Text==message && inputBox.SelectedText=="entrada" && !Has("SaveLocal"),"rotate without losing selection");
            await Shot("35-compositor");
            Tap("FindToggle");
            Check(Has("Find") && view.Back() && !Has("Find") && Has("Draft") && lab.Keys.Count==0,"back closes only search");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS 360x300, 740x360, 412x820, safe area/IME, group scrolling, quote + PDF + save failure, caret and back");
            return true;
        }
        if (scenario=="--cold")
        {
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"home");
            Get<TextBox>("Search").Text="roteiro";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"in room");
            Get<TextBox>("Draft").Text="Chego às oito.";
            Get<TextBox>("Draft").SelectionStart=6;
            Get<TextBox>("Draft").SelectionEnd=8;
            view.SetActive(false);
            view.Dispose();
            lab.Offline=true;
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Reconnect"),"waiting for network");
            Check(!Has("Conversation") && !Has("Draft") && !Has("Connect") && lab.Visits==1 &&
                store.Load()!=null && !store.EmptyDrafts,"private until identity is current");
            await Shot("36-reconectar");
            lab.Offline=false;
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(6));
            while (!Has("Drafts")) await Task.Delay(25,deadline.Token);
            Check(lab.Visits==1 && lab.Renewals==1 && lab.Keys.Count==0,"silent retry only once");
            Tap("Drafts");
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"restored");
            Check(Get<TextBox>("Draft").SelectedText=="às" && Get<TextBox>("Draft").Text=="Chego às oito.","draft intact");
            view.SetActive(false);
            view.Dispose();
            lab.Offline=true;
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Reconnect"),"second network outage");
            view.SetActive(false);
            lab.Offline=false;
            lab.Revoked=true;
            view.SetActive(true);
            await Wait(()=>Has("Connect"),"revocation");
            Check(!Has("Conversation") && !Has("Reconnect") && store.Load()==null && store.ReadDrafts()==null &&
                lab.Visits==1 && lab.Keys.Count==0,"no further retry, disclosure or login on denial");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS offline reopen, foreground reconnect without tap, draft/selection, revoked on resume, no implicit send");
            return true;
        }
        if (scenario=="--text-recovery")
        {
            window.Width=360; window.Height=704;
            store.Journal=copyPath;
            async Task Room()
            {
                await Wait(()=>Has("Conversation"),"inbox");
                Get<TextBox>("Search").Text="roteiro"; Tap("Conversation");
                await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"thread");
            }
            async Task Restart()
            {
                view.SetActive(false); view.Dispose();
                var session=store.Load();
                store=new Device{Journal=copyPath}; store.Save(session);
                view=Open(); window.Content=view; await Room();
            }
            async Task Lose(string body)
            {
                Get<TextBox>("Draft").Text=body;
                lab.Drop=true; Tap("Send");
                await Wait(()=>Has("Resend") && Get<Button>("Resend").IsEnabled,"ambiguous delivery");
                Check(lab.Count(body)==1,"committed");
            }
            Tap("Connect"); await Room();
            const string first="Levo os ingressos.";
            await Lose(first); await Restart();
            Tap("Resend"); await Shot("296-resolver");
            Check(view.Back() && Has("Resend") && lab.Keys.Count==1,"back without dispatch");
            Tap("Resend"); store.FailWrite=true; Tap("EndTextAttempt");
            Check(Has("SaveLocal") && Has("Resend") && Get<TextBox>("Draft").IsReadOnly,"rollback");
            store.FailWrite=false; Tap("SaveLocal"); await Restart();
            lab.AddParticipant();
            Tap("Resend"); Tap("RetryText");
            await Wait(()=>Has("ConfirmAudience"),"changed audience");
            Check(lab.Keys.Count==1 && Get<TextBlock>("Recipients").Text!.Contains("Lia"),"no silent retry");
            Tap("ConfirmAudience"); Tap("Resend"); Tap("RetryText");
            await Wait(()=>!Has("Resend") && Body(first),"receipt");
            Check(lab.Keys.Count==2 && lab.Keys.Distinct().Count()==1 && lab.Count(first)==1,"original key");
            const string next="Podemos sair às nove?";
            await Lose(next); Tap("Resend"); Tap("EndTextAttempt"); await Restart();
            var editor=Get<TextBox>("Draft");
            Check(!Has("Resend") && !editor.IsReadOnly && editor.Text==next && lab.Keys.Count==3 &&
                lab.Count(next)==1,"editable after restart without replay");
            await Shot("297-retorno");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp HTTP SQLite text: restart, back, failed write, membership change, original key, explicit exit and editable draft without replay");
            return true;
        }
        if (scenario=="--private-image")
        {
            window.Width=360; window.Height=720;
            store.Journal=copyPath;
            async Task Room()
            {
                await Wait(()=>Has("Conversation"),"roster");
                Get<TextBox>("Search").Text="roteiro"; Tap("Conversation");
                await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"file room");
            }
            async Task Restart()
            {
                view.SetActive(false); view.Dispose();
                var session=store.Load();
                store=new Device{Journal=copyPath}; store.Save(session);
                view=Open(); window.Content=view; await Room();
            }
            Tap("Connect"); await Room();
            await Wait(()=>Has("Retry"),"offline attachment");
            Check(!Has("ViewPicture"),"no unverified preview");
            lab.LinkOffline=false; Tap("Retry");
            await Wait(()=>Has("ViewPicture"),"retry without a new message");
            Tap("ViewPicture"); await Wait(()=>Has("BackPicture"),"received PNG");
            await Shot("346-recebida");
            Tap("SavePdf");
            await Wait(()=>saved.ToArray().SequenceEqual(File.ReadAllBytes(Samples("343-incerta"))),"explicit verified copy");
            Tap("BackPicture");
            Tap("Attach"); await Wait(()=>Has("ImagePreview"),"select real file");
            await Shot("347-destino");
            Tap("DiscardText"); Check(lab.FileCount==1 && !Has("RemovePdf"),"cancel selection");
            Tap("Attach"); await Wait(()=>Has("ImagePreview"),"select again"); Tap("InsertText");
            lab.LoseFileReceipt=true; Tap("Send");
            await Wait(()=>Has("Resend") && Get<Button>("Resend").IsEnabled,"lost image receipt");
            await Restart(); Tap("Resend"); await Shot("348-retomar"); Tap("RetryPdf");
            await Wait(()=>!Has("Resend") && Named<Button>("ViewPicture").Count()==2,"same pair recovered");
            Check(lab.FileCount==2 && lab.PdfKeys.Count==2 && lab.PdfKeys.Distinct().Count()==1,"same key and no extra file");
            await lab.CheckPrivateImage(File.ReadAllBytes(Samples("343-incerta")));
            await lab.CheckLegacyFileReceipt();
            Console.WriteLine("PASS 360dp SQLite: received PNG, offline metadata retry, preview, explicit copy, cancel, lost ACK, restart, same key, sender and bytes, size and integrity checks, audience revision, namesake blocked, cancelled read, revoked membership, legacy receipt only");
            view.Dispose(); window.Close(); return true;
        }
        if (scenario=="--pdf-recovery")
        {
            window.Width=360; window.Height=704;
            store.Journal=copyPath;
            async Task Room()
            {
                await Wait(()=>Has("Conversation"),"roster");
                Get<TextBox>("Search").Text="roteiro"; Tap("Conversation");
                await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"file room");
            }
            async Task Restart()
            {
                view.SetActive(false); view.Dispose();
                var session=store.Load();
                store=new Device{Journal=copyPath}; store.Save(session);
                view=Open(); window.Content=view; await Room();
            }
            async Task Lose(string caption)
            {
                Get<TextBox>("Draft").Text=caption; Tap("Attach");
                await Wait(()=>Has("InsertText"),"preview"); Tap("InsertText");
                lab.LoseFileReceipt=true; Tap("Send");
                await Wait(()=>Has("Resend") && Get<Button>("Resend").IsEnabled,"missing ack");
            }
            Tap("Connect"); await Room();
            const string first="Mapa do parque";
            await Lose(first);
            Check(lab.FileCount==1 && lab.PdfKeys.Count==1,"first commit");
            await lab.CheckWrongPdfAccount();
            lab.FileOffline=true; await Restart();
            Check(Get<Button>("Resend").IsEnabled && Get<TextBox>("Draft").IsReadOnly &&
                lab.PdfKeys.Count==1 && store.ReadDrafts()!.Contains(Convert.ToBase64String(sample)),"pending survives without transport");
            await Shot("291-pendente"); Tap("Resend");
            Check(Has("EndPdfAttempt") && !Has("RetryPdf"),"unavailable offers local exit");
            await Shot("292-indisponivel"); view.Back();
            var undo=lab.AlterPdf(); lab.FileOffline=false;
            Tap("Resend"); Tap("RetryPdf");
            await Wait(()=>Has("Resend") && Get<Button>("Resend").IsEnabled && lab.PdfKeys.Count==2,"mismatched stored bytes");
            Check(lab.FileCount==1 && Get<TextBox>("Draft").Text==first,"preserve bytes and caption");
            undo(); await Restart(); Tap("Resend"); await Shot("293-retomar"); Tap("RetryPdf");
            await Wait(()=>!Has("Resend") && Has("SavePdf"),"receipt recovered");
            Check(lab.FileCount==1 && lab.PdfKeys.Count==3 && lab.PdfKeys.Distinct().Count()==1 &&
                lab.Count("PDF\n\n"+first)==1,"single pair");
            await Shot("294-confirmado");
            await Lose("Outro mapa"); lab.FileOffline=true; await Restart();
            Tap("Resend"); store.FailWrite=true; Tap("EndPdfAttempt");
            Check(Has("Resend") && Get<TextBox>("Draft").IsReadOnly && Has("SaveLocal"),"failed write preserves attempt");
            store.FailWrite=false; Tap("SaveLocal"); Tap("Resend"); Tap("EndPdfAttempt");
            await Restart();
            Check(!Has("Resend") && !Has("RemovePdf") && !Get<TextBox>("Draft").IsReadOnly &&
                Get<TextBox>("Draft").Text=="Outro mapa" && lab.PdfKeys.Count==4 && lab.FileCount==2,"local exit preserves text only");
            await Shot("295-texto");
            lab.FileOffline=false; await Lose("Somente nesta conta");
            lab.Revoked=true; view.SetActive(true);
            await Wait(()=>Has("Connect") && !File.Exists(copyPath),"revoked, private journal gone");
            Check(lab.PdfKeys.Count==5 && lab.FileCount==3,"no automatic retries");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp SQLite + Messages HTTP, lost PDF receipt, restart without capability, other account refused, same-key retry, changed bytes rejected, local exit rollback and recovery, revocation");
            return true;
        }
        if (scenario=="--pdf")
        {
            window.Width=350;
            window.Height=710;
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"home");
            async Task Room()
            {
                Get<TextBox>("Search").Text="roteiro";
                Tap("Conversation");
                await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"in file room");
            }
            await Room();
            Get<TextBox>("Draft").Text="O mapa do parque";
            Tap("Attach");
            await Wait(()=>Has("InsertText"),"select PDF");
            Check(Has("PdfCard") && Get<TextBlock>("Destination").Text=="Roteiro de viagem","preview confirms destination");
            await Shot("31-anexar");
            Tap("InsertText");
            Check(Has("RemovePdf") && lab.FileCount==0,"draft only");
            view.Dispose();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Drafts"),"restore PDF");
            await Room();
            Check(Has("RemovePdf"),"attachment restored");
            lab.LoseFileReceipt=true;
            Tap("Send");
            await Wait(()=>Has("Resend") && Get<Button>("Resend").IsEnabled,"receipt lost");
            Check(lab.FileCount==1,"committed once");
            Tap("Resend"); Tap("RetryPdf");
            await Wait(()=>Has("SavePdf") && !Has("RemovePdf"),"downloadable");
            Check(lab.FileCount==1 && lab.Count("PDF\n\nO mapa do parque")==1,"single pair");
            Check(Has("PdfCard") && Body("O mapa do parque"),"caption separate from file");
            await Shot("32-anexo");
            Tap("SavePdf");
            await Wait(()=>saved.ToArray().Length>0,"save received bytes");
            Check(saved.ToArray().SequenceEqual(sample),"byte-for-byte");
            await Wait(()=>Avalonia.Automation.AutomationProperties.GetName(Get<Button>("SavePdf"))?.Contains("salvo")==true,
                "accessible export receipt");
            await lab.CheckRecipient(sample);
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS draft PDF, recovered receipt, single atomic message+file, exact save, second reader, altered bytes and revocation rejected");
            return true;
        }
        if (scenario=="--stop-held")
        {
            lab.Invite();
            window.Width=340;
            window.Height=700;
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"home");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"new order");
            const string first="Faça uma lista de compras.";
            const string second="Crie uma tabela de preços.";
            foreach(var message in new[]{first,second})
            {
                Get<TextBox>("Draft").Text=message;
                Tap("Send");
                await Wait(()=>Named<Button>("OrderDetails").Count()==(message==first?1:2),"order");
                Tap("OrderDetails",message==first?0:1);
                await Wait(()=>Has("PauseTask"),"can pause");
                if (message==first) await Shot("27-na-fila");
                Tap("PauseTask");
                await Wait(()=>Has("ResumeTask") && Has("Cancel"),"direct cancel from pause");
                if (message==first) await Shot("28-em-pausa");
                Tap("Cancel");
                Check(!lab.Claim() && !Has("ResumeTask"),"confirmation cannot resume");
                if (message==second) lab.WithdrawCancel();
                Tap("ConfirmCancel");
                if (message==first)
                {
                    await Wait(()=>Has("RunState") && Get<TextBlock>("RunState").Text=="Cancelado","terminal state");
                    Check(!lab.Claim() && lab.CancelEffects==1 && lab.ControlCount==1,"no transient resume");
                    Tap("DetailBack");
                }
                else
                {
                    await Wait(()=>Has("ResumeTask") && !Has("Cancel"),"permission disappeared");
                    Check(lab.CancelEffects==1 && lab.ControlCount==2 && lab.StateOf(second)=="paused" &&
                        !lab.Claim(),"remains paused after denial");
                }
            }
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS cancel from paused atomically, no lease, grant revocation during confirmation leaves second job paused");
            return true;
        }
        if (scenario is "--hold" or "--pause-copy")
        {
            window.Width=350;
            window.Height=704;
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"home");
            async Task ShowRoom()
            {
                Get<TextBox>("Search").Text="planejamento";
                Tap("Conversation");
                await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"queue room");
            }
            await ShowRoom();
            const string body="Compare as duas opções de roteiro.";
            Get<TextBox>("Draft").Text=body;
            Tap("Send");
            await Wait(()=>Has("OrderDetails"),"queued");
            Tap("OrderDetails");
            await Wait(()=>Has("PauseTask"),"consented queue action");
            if(scenario=="--pause-copy")
            {
                bool Copy(string part)=>view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.Contains(part)==true);
                Check(Copy("só para este pedido") && lab.StateOf(body)=="queued","queue scope");
                await Shot("185-pedido");
                Tap("PauseTask");
                await Wait(()=>Has("ResumeTask") && Copy("Pedido pausado antes de iniciar"),"pause note");
                Check(lab.StateOf(body)=="paused","real pause");
                await Shot("186-pausado");
                Tap("ResumeTask");
                await Wait(()=>Has("PauseTask") && lab.StateOf(body)=="queued","resume same request");
                view.Dispose(); window.Close();
                Console.WriteLine("PASS 350dp queue-only scope before dispatch, real paused state and resume on the same request");
                return true;
            }
            await Shot("24-fila");
            lab.DropPause=true;
            Tap("PauseTask");
            await Wait(()=>Has("ResumeTask"),"recover pause without acknowledgement");
            Check(lab.StateOf(body)=="paused" && lab.ControlCount==1 && !lab.Claim(),"paused before lease");
            view.Dispose();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Orders"),"restored index");
            Tap("Orders");
            await Wait(()=>Has("Order"),"paused order");
            await Shot("25-pedido");
            Tap("Order");
            await Wait(()=>Has("OrderDetails"),"order anchor");
            Tap("OrderDetails");
            await Wait(()=>Has("ResumeTask"),"paused across restart");
            await Shot("26-retomar");
            Tap("ResumeTask");
            await Wait(()=>Has("PauseTask"),"same job back in queue");
            Check(lab.StateOf(body)=="queued" && lab.ControlCount==2 && lab.Keys.Count==1,"no new request");
            await lab.ReplayAsync();
            Check(lab.ControlCount==2 && lab.StateOf(body)=="queued","old revision refused");
            lab.WithdrawControl();
            Tap("PauseTask");
            await Wait(()=>!Has("PauseTask") && Has("RunState") && Has("Cancel"),"grant withdrawn before pause");
            Check(lab.ControlCount==2 && lab.Claim() && !lab.Claim() && lab.StateOf(body)=="acquired","original job claimable only once");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS one pinned SQL job, paused across lost ACK and restart, worker blocked, resume, stale revision and grant withdrawn, single claim");
            return true;
        }
        if (scenario=="--create")
        {
            window.Width=340;
            window.Height=710;
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"v1 inbox");
            Check(!Has("NewRoom"),"no operation in default contract");
            lab.CreationEnabled=true;
            Tap("Reload");
            await Wait(()=>Has("NewRoom") && Get<Button>("NewRoom").IsEnabled,"room operations");
            Tap("NewRoom");
            await Wait(()=>Named<Button>("PickPerson").Count()==2,"authorized roster only");
            Tap("PickPerson");
            Check(!Has("RoomTitle") && Get<Button>("CreateRoom").Content?.ToString()=="Iniciar conversa","direct without title");
            Tap("PickPerson",1);
            Check(!Get<Button>("CreateRoom").IsEnabled,"group needs a title");
            Get<TextBox>("RoomTitle").Text="Organizar a viagem";
            await Shot("23-grupo");
            lab.HideContact=true;
            Tap("CreateRoom");
            await Wait(()=>Get<TextBlock>("CreationState").Text?.Contains("alterados")==true,"roster withdrawn");
            Check(lab.RoomKeys.Count==0 && lab.Rooms==3,"changed recipient blocked");
            lab.HideContact=false;
            lab.DropCreation=true;
            Tap("CreateRoom");
            await Wait(()=>Get<TextBlock>("CreationState").Text=="Criação sem confirmação.","receipt lost");
            Check(lab.Rooms==4 && lab.RoomKeys.Count==1,"one creation");
            view.Dispose();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("NewRoom") && Get<Button>("NewRoom").IsEnabled,"reopen");
            Tap("NewRoom");
            await Wait(()=>Has("CreateRoom") && Get<Button>("CreateRoom").IsEnabled,"frozen invitation");
            Check(Get<TextBox>("RoomTitle").IsReadOnly && lab.RoomKeys.Count==1,"no passive replay");
            Tap("CreateRoom");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"enter created room");
            Check(lab.Rooms==4 && lab.RoomKeys.Count==2 && lab.RoomKeys.Distinct().Count()==1,"same request");
            Get<TextBox>("Draft").Text="Roteiro pronto?";
            Tap("Send");
            await Wait(()=>Body("Roteiro pronto?"),"send to created room");
            Check(view.Back(),"back");
            await Wait(()=>Has("NewRoom") && Get<Button>("NewRoom").IsEnabled,"new direct");
            Tap("NewRoom");
            await Wait(()=>Has("PickPerson"),"select recipient");
            Tap("PickPerson");
            Tap("CreateRoom");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"enter direct");
            Check(lab.Rooms==5 && lab.RoomKeys.Distinct().Count()==2,"separate key");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS absent by default, scoped contacts, withdrew selection, SQLite group + direct, lost receipt and restart, one room per intention, first message");
            return true;
        }
        if (scenario=="--file")
        {
            window.Width=345;
            window.Height=680;
            Tap("Connect");
            await Wait(()=>Has("Conversation"),"inbox");
            Get<TextBox>("Search").Text="roteiro";
            Tap("Conversation");
            await Wait(()=>Has("Attach") && Get<Button>("Attach").IsEnabled,"picker");
            var draftInput=Get<TextBox>("Draft");
            draftInput.Text="Para sábado";
            Tap("Attach");
            await Wait(()=>Has("PreviewText"),"text preview");
            await Shot("21-texto");
            Check(view.Back() && draftInput.Text=="Para sábado" && lab.Keys.Count==0,"dismiss without change");
            Tap("Attach");
            await Wait(()=>Has("InsertText"),"insertable");
            Tap("InsertText");
            const string payload="Para sábado\n\nLista.md\n# Trilha\nÁgua e lanche";
            Check(draftInput.Text==payload && lab.Keys.Count==0,"explicit insert");
            view.Dispose();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Drafts"),"reopen attached draft");
            Tap("Drafts");
            Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").Text==payload,"whole draft recovered");
            Tap("Send");
            await Wait(()=>Body(payload),"text received");
            Check(lab.Count(payload)==1 && lab.Keys.Count==1,"one authorized send");
            foreach(var (name,bytes) in new (string,byte[])[]{("a.pdf",[65]),("../a.txt",[65]),
                ("a.txt",[0,65]),("b.md",[0xC0]),("x.txt",new byte[65537])})
            {
                try { await TextAttachment.ReadAsync(name,new MemoryStream(bytes),default); throw new Exception("invalid attachment"); }
                catch(Exception ex) when(ex is InvalidDataException or System.Text.DecoderFallbackException) {}
            }
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS UTF-8 picker stream, preview, discard, insert, recover, send once, binary and unsafe names refused");
            return true;
        }
        if (scenario=="--storage")
        {
            window.Width=320;
            window.Height=620;
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==3,"home");
            Get<TextBox>("Search").Text="roteiro";
            Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").IsEnabled,"ready");
            var input=Get<TextBox>("Draft");
            const string prompt="Encontro na praça, às oito.";
            input.Text=prompt;
            store.FailWrite=true;
            Tap("Send");
            Check(Has("SaveLocal") && lab.Keys.Count==0 && input.Text==prompt,"block before dispatch");
            store.FailWrite=false;
            Tap("SaveLocal");
            Check(!Has("SaveLocal") && lab.Keys.Count==0 && !store.EmptyDrafts,"local retry never sends");
            store.FailClear=true;
            Tap("Send");
            await Wait(()=>Has("SaveLocal") && Body(prompt),"accepted while local cleanup unavailable");
            Check(input.IsReadOnly && input.Text=="" && !Has("Resend") && lab.Count(prompt)==1,"no resend after receipt");
            await Shot("20-salvar");
            store.FailClear=false;
            Tap("SaveLocal");
            Check(!Has("SaveLocal") && !input.IsReadOnly && store.EmptyDrafts && lab.Keys.Count==1,"cleanup only");
            view.Dispose();
            window.Close();
            var oversize=new Mai.Client.SharedConversation("room",(_,_,_,_,_)=>throw new Exception(),default,null!);
            oversize.Restore(new Mai.Client.Draft(new string('a',100000),new("Lia","Oi"),null));
            Check(!oversize.Fits && oversize.Draft.Length==100000,"large citation restored for editing");
            oversize.Quote=null;
            Check(oversize.Fits,"removing quote recovers draft");
            Console.WriteLine("PASS local-only retry before and after receipt, single send, recoverable oversized citation");
            return true;
        }
        if (scenario=="--summaries")
        {
            window.Width=350;
            window.Height=720;
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"four rooms");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").IsEnabled,"enter request room");
            string[] work=["Liste as trilhas curtas.","Separe os horários do trem.","Confira as reservas.",
                "Prepare a lista de bagagem.","Organize os comprovantes.","Faça um mapa do roteiro."];
            for(int i=0;i<work.Length;i++)
            {
                Get<TextBox>("Draft").Text=work[i];
                Tap("Send");
                await Wait(()=>Named<Button>("OrderDetails").Count()==i+1,"queued item");
            }
            Check(lab.Queued==6 && lab.Keys.Count==6,"six live tasks");
            async Task ResetList()
            {
                view.Dispose();
                view=Open();
                window.Content=view;
                await Wait(()=>Has("Orders"),"reopen without room visit");
            }
            bool HasTitle(string title)=>Named<Button>("Order").Any(b=>b.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==title));
            await ResetList();
            Check(lab.SingleRowReads==0,"login does not scan conversations");
            Tap("Orders");
            await Wait(()=>Has("MoreSummaries") && work.Count(HasTitle)==4,"four scoped titles at a time");
            Check(lab.SingleRowReads==4,"bounded reads");
            Tap("MoreSummaries");
            await Wait(()=>!Has("MoreSummaries") && work.All(HasTitle),"batch 2");
            Check(lab.SingleRowReads==6 && lab.Keys.Count==6,"one read per task and no replay");
            await Shot("19-simultaneos");
            Get<TextBox>("Search").Text="horarios";
            Check(Named<Button>("Order").Count()==1 && HasTitle(work[1]),"task found by recovered text");
            Check(!store.ReadDrafts()!.Contains("trem"),"no persisted prompt");
            await ResetList();
            lab.TamperPrompt=true;
            Tap("Orders");
            await Wait(()=>Has("MoreSummaries"),"identity mismatch is recoverable");
            Check(!work.Any(HasTitle),"no leaked preview");
            lab.TamperPrompt=false;
            lab.HideWorkAfterRead=true;
            Tap("MoreSummaries");
            await Wait(()=>!Has("Order"),"revocation during batch");
            Check(!work.Any(HasTitle) && lab.Keys.Count==6 && lab.CancelKeys.Count==0,"no stale title or side effect");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS 6 queued orders after restart, 4+2 on-demand previews, searchable, foreign author rejected and grant withdrawn mid-read");
            return true;
        }
        if (scenario=="--compose")
        {
            window.Width=320;
            window.Height=640;
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==3,"compact home");
            await Shot("16-conversas");
            async Task Travel()
            {
                Get<TextBox>("Search").Text="roteiro";
                Tap("Conversation");
                await Wait(()=>Get<TextBox>("Draft").IsEnabled,"trip ready");
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            await Travel();
            var history=Get<ScrollViewer>("History");
            history.Offset=new(0,379);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var start=history.Offset.Y;
            Check(start>100,"read away from end");
            Tap("FindToggle");
            Get<TextBox>("Find").Text="inexistente";
            Check(!Has("Draft") && !Has("Locate") && Has("Older"),"empty search with older page");
            Check(view.Back(),"return without jumping to newest");
            for (int i=0;i<5;i++) { window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            Check(Math.Abs(start-history.Offset.Y)<2,"same offset after search "+start+" / "+history.Offset.Y);
            Tap("FindToggle");
            Get<TextBox>("Find").Text="clara anotacao 1";
            Tap("Older");
            await Wait(()=>Body("Anotação 1"),"search extends to oldest page");
            Check(Get<TextBlock>("MatchCount").Text=="11 resultados","full result count");
            Get<TextBox>("Find").Text="cafe";
            Check(Get<TextBlock>("MatchCount").Text=="1 resultado","accent-insensitive query");
            await Shot("17-busca");
            Tap("Quote");
            Check(!Has("Find") && Has("Unquote") && !Has("MatchCount"),"reply in context");
            var input=Get<TextBox>("Draft");
            const string multiline="Pode ser.\nVamos às oito e meia?";
            input.Text=multiline;
            await Shot("18-responder");
            Check(view.Back() && Has("Search"),"back preserves reply");
            await Travel();
            Check(Has("Unquote") && Get<TextBox>("Draft").Text==multiline,"multiline reply and citation resumed");
            Tap("Send");
            await Wait(()=>Has("ConfirmAudience"),"local citation");
            Tap("ConfirmAudience"); Tap("Send");
            const string expected=multiline;
            await Wait(()=>Body(expected),"one exact reply without citation");
            Check(lab.Keys.Count==1 && lab.Count(expected)==1,"one explicit reply");
            // With only peer rows in this page there is no executions.list fallback.
            for(int i=0;i<8;i++) lab.Reply("Noite "+i);
            view.SetActive(false);
            view.SetActive(true);
            await Wait(()=>Body("Noite 7"),"later peer rows");
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Get<ScrollViewer>("History").ScrollToEnd();
            window.UpdateLayout();
            view.SetActive(false);
            for(int i=0;i<50;i++) lab.Reply("Segundo dia "+i);
            view.Dispose();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Conversation"),"reopen");
            await Travel();
            Check(Has("Newer"),"older page with unseen tail");
            view.SetActive(false);
            view.SetActive(true);
            await Wait(()=>lab.SingleRowReads==1 && Get<Button>("Newer").IsEnabled,"one-row validation");
            Check(!Body("Segundo dia 49"),"resume did not drain backlog");
            view.SetActive(false);
            lab.Revoked=true;
            view.SetActive(true);
            await Wait(()=>Has("Connect"),"revocation on older page");
            Check(!Has("Body") && store.ReadDrafts()==null && store.Load()==null,"no stale history or drafts");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS compact search, offset, paging, quoted draft, exact multiline send and old-page revocation");
            return true;
        }
        if (scenario=="--mobile")
        {
            window.Width=320;
            window.Height=650;
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"mobile inbox");
            var searchBox=Get<TextBox>("Search");
            searchBox.Text="estudio";
            Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").IsEnabled,"pin another room");
            Tap("RoomInfo");
            Tap("Pin");
            Tap("InfoBack");
            Get<TextBox>("Draft").Text="Você pode mandar as imagens de ontem?";
            Check(view.Back(),"leave draft");
            searchBox.Text="";
            Tap("Drafts");
            Check(Named<Button>("Conversation").Count()==1,"draft only");
            Tap("All");
            searchBox.Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").IsEnabled,"delivery chat");
            const string prompt="Organize os passeios de sábado.";
            Get<TextBox>("Draft").Text=prompt;
            Tap("Send");
            await Wait(()=>Has("OrderDetails"),"indexed request");
            Check(view.Back(),"leave while processing");
            view.Dispose();
            lab.Advance(peerOnly:true);
            await Task.Run(lab.DeliverAsync);
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Orders") && Has("Drafts"),"protected index and filters");
            Check(Named<Button>("Conversation").First().GetLogicalDescendants().OfType<TextBlock>().Any(b=>b.Text=="Estúdio"),
                "pinned survives reopen");
            await Shot("13-caixa-compacta");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Has("OpenDocument") || Has("Jump"),"late updates");
            if (!Has("OpenDocument")) Tap("Jump");
            await Wait(()=>Has("OpenDocument"),"late attachment");
            Check(!Body(prompt),"request is older than current page");
            Tap("RoomInfo");
            await Shot("14-arquivos");
            Tap("RoomDocument");
            await Wait(()=>Has("DocumentText"),"open late delivery from index");
            Check(Get<TextBlock>("DocumentRequest").Text==prompt,"resolve original request from earlier page");
            await Shot("15-origem");
            Check(view.Back() && Has("RoomDocument"),"back to files");
            lab.Withdraw();
            Tap("RoomDocument");
            await Wait(()=>Has("DocumentError"),"changed read permission");
            Check(!Has("DocumentText") && !Has("DocumentRequest"),"no residual bytes");
            Check(view.Back() && view.Back() && view.Back(),"files, chat, inbox");
            Get<TextBox>("Search").Text="";
            Tap("Drafts");
            Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").IsEnabled,"draft on another room");
            Check(Get<TextBox>("Draft").Text=="Você pode mandar as imagens de ontem?" && lab.Keys.Count==1,"independent draft");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS 320px, pinned conversation, draft filter, delayed delivery 42 messages later, scoped source and revocation");
            return true;
        }
        if (scenario=="--resume")
        {
            async Task OpenTrip()
            {
                await Wait(()=>Has("Conversation"),"inbox");
                Get<TextBox>("Search").Text="roteiro";
                Tap("Conversation");
                await Wait(()=>Get<TextBox>("Draft").IsEnabled,"room");
                await Layout();
            }
            async Task Layout()
            {
                for (int i=0;i<6;i++) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); await Task.Delay(8); }
            }
            async Task Reopen()
            {
                view.Dispose();
                view=Open();
                window.Content=view;
                await Wait(()=>Has("Conversation"),"restored inbox");
            }
            Tap("Connect");
            await OpenTrip();
            var compose=Get<TextBox>("Draft");
            compose.Text="Entrada pelo portão azul";
            compose.SelectionStart=8;
            compose.SelectionEnd=12;
            view.SetActive(false);
            Check(!store.ReadDrafts()!.Contains("Anotação"),"no transcript cache");
            for (int i=1;i<=52;i++) lab.Reply("Atualização "+i);
            await Reopen();
            Check(((TextBlock)Get<Border>("NewCount").Child!).Text=="52","new since last visit");
            await OpenTrip();
            Check(Has("Unread") && Body("Atualização 1") && !Body("Atualização 52") && Has("Newer"),"unread boundary before latest page");
            Check(Get<TextBox>("Draft").SelectedText=="pelo","draft selection");
            await Shot("12-retomada");
            var offset=Get<ScrollViewer>("History").Offset.Y;
            view.SetActive(false);
            view.SetActive(true);
            await Layout();
            Check(!Body("Atualização 52") && Math.Abs(offset-Get<ScrollViewer>("History").Offset.Y)<2,"no forced drain");
            Tap("Newer");
            await Wait(()=>Body("Atualização 52") && !Has("Newer"),"next batch");
            await Layout();
            Check(Named<SelectableTextBlock>("Body").Select(b=>b.Text).Distinct().Count()==56,"contiguous history");
            Tap("Jump");
            await Layout();
            Get<TextBox>("Draft").Text="";
            await Reopen();
            Check(!Has("NewCount"),"read through end");
            await OpenTrip();
            var history=Get<ScrollViewer>("History");
            history.RaiseEvent(new Avalonia.Input.KeyEventArgs {RoutedEvent=Avalonia.Input.InputElement.KeyDownEvent,Key=Avalonia.Input.Key.Home});
            history.Offset=new Vector(0,360);
            await Layout();
            string FirstVisible()=>Named<SelectableTextBlock>("Body").First(b=>b.TranslatePoint(default,Get<ScrollViewer>("History"))!.Value.Y>=0).Text!;
            var first=FirstVisible();
            var expectedY=Named<SelectableTextBlock>("Body").Single(b=>b.Text==first).TranslatePoint(default,history)!.Value.Y;
            await Reopen();
            await OpenTrip();
            Check(FirstVisible()==first && Math.Abs(expectedY-Named<SelectableTextBlock>("Body").Single(b=>b.Text==first)
                .TranslatePoint(default,Get<ScrollViewer>("History"))!.Value.Y)<2,"resume anchor");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS 52 arrivals across reopen, drafts and selection, unread boundary, forward paging, anchored return and local markers");
            return true;
        }
        if (scenario=="--late-answer")
        {
            window.Width=360; window.Height=704;
            const string prompt="Qual o último trem?";
            async Task Enter()
            {
                await Wait(()=>Named<Button>("Conversation").Count()==4,"rooms");
                Get<TextBox>("Search").Text="planejamento"; Tap("Conversation");
                await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"ready");
            }
            Tap("Connect"); await Enter();
            lab.LoseWorkRead=true;
            Get<TextBox>("Draft").Text=prompt; Tap("Send");
            await Wait(()=>lab.LostReads>0 && Body(prompt) && Has("Retry"),"confirmed, lookup lost");
            var original=lab.SentWork(prompt);
            Get<TextBox>("Draft").Text="Anotar o horário";
            view.SetActive(false); view.Dispose();
            await Task.Run(async ()=>{
                await lab.DeliverAnswersAsync(1);
                lab.MoveWorkWindow();
            });
            lab.LoseWorkRead=false;
            var savedToken=store.Load();
            store=new Device{Journal=copyPath}; store.Save(savedToken);
            view=Open(); window.Content=view; await Enter();
            var journal=System.Text.Json.Nodes.JsonNode.Parse(store.ReadDrafts()!)!;
            Check(journal["Bookmarks"]!.AsArray().Any(b=>b!["Message"]!.ToString()==original.Message &&
                b["At"]!.ToString().Length>0),"receipt survived successful read outside recent window");
            Check(Body(prompt) && Has("PastWork") && !Has("Resend") && lab.Lookups==0,"explicit recovery only");
            lab.ForgeAnswer=true; Tap("PastWork");
            await Wait(()=>Get<Button>("PastWork").Content?.ToString()=="Andamento indisponível","wrong answer rejected");
            Check(!Has("PastAnswer"),"no unverified attribution");
            lab.ForgeAnswer=false; Tap("PastWork");
            await Wait(()=>Has("PastAnswer"),"verified reply");
            Check(Get<TextBlock>("PastAnswer").Text!.Contains(prompt) &&
                Named<SelectableTextBlock>("Body").Count(b=>b.Text=="O último trem sai às 17h.")==1 &&
                Get<TextBox>("Draft").Text=="Anotar o horário","same answer and draft");
            await Shot("328-resposta");
            lab.EndHistory();
            await Wait(()=>!Has("PastWork") && !Has("PastAnswer"),"revoked");
            Check(lab.Keys.Count==1 && lab.SentWork(prompt)==original && lab.Queued==101 && lab.ReceiptCount==1 &&
                !store.ReadDrafts()!.Contains("17h"),"no replay or transcript");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS late-answer: lost first read, worker completed offline, 101 intervening jobs, restart, exact verified answer, draft, revocation, one send, one receipt");
            return true;
        }
        if (scenario=="--work-history")
        {
            window.Width=360; window.Height=704;
            Tap("Connect"); await Wait(()=>Named<Button>("Conversation").Count()==4,"rooms");
            Get<TextBox>("Search").Text="planejamento"; Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").IsEnabled,"room");
            const string prompt="Conferir roteiro da viagem.";
            Get<TextBox>("Draft").Text=prompt; Tap("Send");
            await Wait(()=>Has("OrderDetails"),"known request");
            view.SetActive(false);
            await Task.Run(()=>lab.HistoryWindow(prompt));
            view.SetActive(true);
            await Wait(()=>Has("PastWork"),"old link preserved");
            Check(lab.Lookups==0 && lab.Keys.Count==1,"no background history");
            var find=Get<Button>("PastWork");
            Get<ScrollViewer>("History").ScrollToHome();
            Tap("PastWork");
            await Wait(()=>find.Content?.ToString()?.StartsWith("Na fila")==true,"explicit historical lookup");
            Check(lab.Lookups==1 && lab.Queued==108,"one targeted read");
            await Shot("305-historico");
            lab.RevokeHistory(); Tap("PastWork");
            await Wait(()=>find.Content?.ToString()=="Andamento indisponível","revoked status hidden");
            Check(lab.Lookups==2 && lab.Keys.Count==1 && lab.Queued==108,"no fallback or dispatch");
            await Shot("306-indisponivel");
            lab.EndHistory(); await Wait(()=>!Has("PastWork"),"port removed");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 107 own jobs + concurrent WAL insert: 100+0+7 stable, exact oldest outside v1, wrong sequence/room/account denied, refresh 108, explicit 360dp lookup, grant withdrawn between snapshots, no replay or provider");
            return true;
        }
        if (scenario=="--first-status")
        {
            window.Width=360; window.Height=704;
            lab.Invite(); store.Journal=copyPath;
            async Task Restart()
            {
                view.SetActive(false); view.Dispose();
                var token=store.Load();
                store=new Device{Journal=copyPath}; store.Save(token);
                view=Open(); window.Content=view;
                await Wait(()=>Has("Orders") && Get<Button>("Reload").IsEnabled,"roster restored");
            }
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"roster");
            Get<TextBox>("Search").Text="planejamento"; Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").IsEnabled,"ready");
            const string prompt="Separe as fotos de domingo.";
            lab.LoseWorkRead=true; Get<TextBox>("Draft").Text=prompt; Tap("Send");
            await Wait(()=>lab.LostReads>0 && Body(prompt) && !Get<TextBox>("Draft").IsReadOnly,"lost read");
            var receipt=lab.SentWork(prompt);
            var json=store.ReadDrafts()??"";
            Check(json.Contains(receipt.Message) && !json.Contains(prompt) && !json.Contains(receipt.Run),
                "durable message pointer without prompt or run");
            Check(!Has("Resend") && !Has("OrderDetails") && Has("Retry") && lab.Queued==1,"read only retry");
            await Shot("302-enviado");
            lab.LoseWorkRead=false; await Restart();
            Get<TextBox>("Search").Text="roteiro"; Tap("Conversation");
            await Wait(()=>Has("Draft") && Get<TextBox>("Draft").IsEnabled,"different room");
            Check(!Body(prompt) && !Has("OrderDetails"),"other room isolated");
            view.Back(); await Wait(()=>Has("Orders") && Get<Button>("Reload").IsEnabled,"back");
            Tap("Orders");
            await Wait(()=>Named<Button>("Order").Count()==1 &&
                Avalonia.Automation.AutomationProperties.GetName(Get<Button>("Order"))!.Contains(prompt),"own prompt from service");
            await Shot("303-recuperado"); Tap("Order");
            await Wait(()=>Has("OrderDetails") && Body(prompt),"linked request"); Tap("OrderDetails");
            Check(Get<SelectableTextBlock>("RequestText").Text==prompt && Has("Cancel"),"same request");
            Tap("Cancel"); Tap("ConfirmCancel");
            await Wait(()=>Has("RunState") && Get<TextBlock>("RunState").Text=="Cancelado","cancelled");
            Check(lab.SentWork(prompt)==receipt && lab.Keys.Count==1 && lab.CancelEffects==1 && lab.Cancelled==1,"same receipt and execution");
            lab.WithdrawWork(); await Restart(); Tap("Orders");
            Check(!Has("Order") && !Has("Cancel") && lab.Keys.Count==1,"no stale work");
            await Shot("304-sem-acesso");
            lab.WrongSubject=true; view.SetActive(true);
            await Wait(()=>store.Load()==null && !File.Exists(copyPath),"account change");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS HTTP SQLite: lost first executions.list response, durable receipt pointer, restart, room isolation, exact prompt, one message and run, single cancellation, revocation and identity change");
            return true;
        }
        if (scenario=="--tasks")
        {
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"inbox");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").IsEnabled,"chat ready");
            string[] bodies=["Monte um roteiro para sábado.","Faça uma lista para a viagem.","Separe as opções de almoço."];
            for (var i=0;i<bodies.Length;i++)
            {
                Get<TextBox>("Draft").Text=bodies[i];
                Tap("Send");
                await Wait(()=>Named<Button>("OrderDetails").Count()==i+1 && Get<TextBox>("Draft").IsEnabled,"parallel requests");
            }
            Check(lab.Queued==3,"real queue");
            Tap("OrderDetails",1);
            Check(Get<SelectableTextBlock>("RequestText").Text==bodies[1],"exact request");
            Tap("Cancel");
            Tap("Keep");
            Check(lab.CancelKeys.Count==0,"keep did not dispatch");
            Tap("Cancel");
            await Shot("09-confirmacao");
            lab.DropCancel=lab.FailReconciliation=true;
            Tap("ConfirmCancel");
            await Wait(()=>Has("CheckStatus"),"ambiguous cancellation");
            Check(!Has("Cancel") && !Has("RunState") && lab.CancelEffects==1 && lab.ReconciliationFailures>0,
                "no false status");
            Check(lab.StateOf(bodies[0])=="queued" && lab.StateOf(bodies[1])=="cancelled" &&
                lab.StateOf(bodies[2])=="queued","one execution only");
            await Shot("10-sem-recibo");
            lab.FailReconciliation=false;
            Tap("CheckStatus");
            await Wait(()=>Has("RunState") && Get<TextBlock>("RunState").Text=="Cancelado","reconciled without replay");
            Check(!Has("Cancel") && lab.CancelKeys.Count==1,"no duplicate request");
            Tap("DetailBack");
            Tap("OrderDetails");
            Tap("Cancel");
            lab.WithdrawCancel();
            Tap("ConfirmCancel");
            await Wait(()=>Has("RunState") && !Has("Cancel") && !Has("ConfirmCancel"),"current authority");
            Check(lab.CancelKeys.Count==1 && lab.Queued==2 && lab.Cancelled==1,"revoked before confirm");
            Tap("DetailBack");
            await Shot("11-pedidos-na-conversa");
            view.Dispose();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Orders"),"orders after restart");
            Tap("Orders");
            Check(Named<Button>("Order").Count()==3 && Get<Button>("Orders").Content?.ToString()=="Pedidos · 2","recovered active count");
            Get<TextBox>("Search").Text="cancelado";
            Tap("Order");
            await Wait(()=>Has("OrderDetails"),"navigate to cancelled request");
            Tap("OrderDetails",1);
            Check(Get<TextBlock>("RunState").Text=="Cancelado" && lab.CancelKeys.Count==1 && lab.CancelEffects==1,"read after restart");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS three concurrent requests, keep, one cancellation, lost ACK and failed reconciliation, withdrawal before confirm and restart");
            return true;
        }
        if (scenario=="--order-discovery")
        {
            window.Width=360; window.Height=704;
            lab.Invite();
            await lab.ExistingRequestAsync();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4 && Has("Orders"),"new installation");
            Tap("Orders");
            await Wait(()=>Has("DiscoverRequests") && !Has("Order"),"no local anchor");
            await Shot("271-sem-vinculo");
            Tap("All");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Has("OrderDetails") && Get<TextBox>("Draft").IsEnabled,"recovered from own message");
            Get<TextBox>("Draft").Text="Separar as favoritas";
            Tap("OrderDetails");
            await Wait(()=>Has("WorkChecked"),"observed");
            Check(Get<TextBlock>("RunState").Text=="Aguardando" &&
                Get<TextBlock>("WorkChecked").Text!.Contains("Motivo da espera indisponível"),"no invented reason");
            await Shot("272-pedido");
            Tap("DetailBack");
            Check(Get<TextBox>("Draft").Text=="Separar as favoritas" && view.Back(),"draft retained");
            await Wait(()=>Has("Orders") && Get<Button>("Reload").IsEnabled,"back");
            Tap("Orders");
            await Wait(()=>Named<Button>("Order").Count()==1,"recovered exactly once");
            Check(lab.Keys.Count==0,"nothing sent from new installation");
            view.Dispose(); window.Close();
            Console.WriteLine("PASS 360dp request discovery after reinstall, actual worker wait, last check, draft retained, no resubmission");
            return true;
        }
        if (scenario=="--orders")
        {
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"new chat");
            Check(Has("Orders") && !Has("Order"),"discoverable without fabricating requests");
            Get<TextBox>("Search").Text="planejamento";
            Tap("Conversation");
            await Wait(()=>Get<TextBox>("Draft").IsEnabled,"request entry");
            const string request="Faça um roteiro para sábado.";
            Get<TextBox>("Draft").Text=request;
            Tap("Send");
            await Wait(()=>Has("Progress"),"queued");
            Check(view.Back(),"return to inbox");
            await Wait(()=>Has("Orders"),"filter appears with own work");
            Tap("Orders");
            await Wait(()=>Has("Order"),"one request");
            Check(Named<Button>("Order").Single().GetLogicalDescendants().OfType<TextBlock>()
                .Any(l=>l.Text=="Mai · Na fila"),"queued in list");
            Check(Named<Button>("Order").Single().GetLogicalDescendants().OfType<TextBlock>()
                .Any(l=>l.Text==request),"request preview");
            await Shot("08-pedidos");
            Check(store.ReadDrafts()!=null && !store.ReadDrafts()!.Contains("roteiro"),"no message body in index");
            view.Dispose();
            await Task.Run(lab.DeliverAsync);
            lab.Advance();
            view=Open();
            window.Content=view;
            await Wait(()=>Has("Orders"),"rehydrate after reopen");
            Tap("Orders");
            Get<TextBox>("Search").Text="concluido";
            Check(Named<Button>("Order").Count()==1,"new live state, no peer jobs");
            Tap("Order");
            await Wait(()=>Body(request) && Has("Progress") && Has("OpenDocument"),"request anchor outside latest 40");
            Check(Get<TextBlock>("Progress").Text=="Mai · Processamento concluído","actual state");
            Check(view.Back(),"back to filtered inbox");
            await Wait(()=>Has("Order"),"return to request list");
            lab.WithdrawWork();
            view.SetActive(false);
            view.SetActive(true);
            await Wait(()=>!Has("Order"),"revoke work");
            Check(view.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text=="Não foi possível confirmar pedidos recentes neste aparelho."),"missing access never claims empty history");
            Check(lab.Keys.Count==1,"no duplicate mutation");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS orders from inbox, live status across restart, exact old anchor, no peer tasks or stale grants");
            return true;
        }
        await Shot("01-conta");
        lab.WrongCallback=true;
        Tap("Connect");
        await Wait(()=>Has("Connect"),"invalid callback");
        Check(lab.Commands==0 && store.Load()==null,"state replay");
        lab.WrongCallback=false;
        Tap("Connect");
        await Wait(()=>Named<Button>("Conversation").Count()==3,"inbox");
        Check(store.Load()!=null,"bound account");
        var search=Get<TextBox>("Search");
        search.Text="andre";
        Check(Named<Button>("Conversation").Count()==1,"accent insensitive");
        search.Text="roteiro";
        Tap("Conversation");
        await Wait(()=>Has("Older") && Get<TextBox>("Draft").IsEnabled,"latest page");
        Check(!Body("Anotação 1") && Named<SelectableTextBlock>("Body").Count()==40,"recent first");
        Tap("Older");
        await Wait(()=>Body("Anotação 1"),"older page");
        Tap("FindToggle");
        Get<TextBox>("Find").Text="anotacao 12";
        Check(Named<SelectableTextBlock>("Body").Count()==1,"thread search");
        Tap("Locate");
        await Wait(()=>!Has("Find") && Body("Anotação 11") && Body("Anotação 13"),"jump to matching context");
        Check(view.Back() && Get<TextBox>("Find").Text=="anotacao 12","back to matching results");
        Check(view.Back() && Has("Draft"),"dismiss results");
        Get<TextBox>("Draft").Text="Podemos nos encontrar às oito.";
        Check(view.Back(),"back");
        Get<TextBox>("Search").Text="";
        await Shot("02-conversas");
        Get<TextBox>("Search").Text="roteiro";
        Tap("Conversation");
        await Wait(()=>Get<TextBox>("Draft").IsEnabled,"resume");
        var draft=Get<TextBox>("Draft");
        var text=draft.Text!;
        Check(text=="Podemos nos encontrar às oito.","isolated draft");
        lab.Drop=true;
        Tap("Send");
        await Wait(()=>draft.IsReadOnly && Has("Resend") && Get<Button>("Resend").IsEnabled,"retry");
        Check(lab.Count(text)==1,"stored once");
        await Shot("03-reenvio");
        Check(store.ReadDrafts()!=null,"durable outbox");
        view.Dispose();
        view=Open();
        window.Content=view;
        await Wait(()=>Has("Conversation"),"resume after lost receipt");
        Tap("Conversation");
        await Wait(()=>Has("Resend"),"restore original attempt");
        draft=Get<TextBox>("Draft");
        Check(draft.Text==text && draft.IsReadOnly && lab.Keys.Count==1,"no implicit replay");
        Tap("Resend"); Tap("RetryText");
        await Wait(()=>draft.Text=="" && Body(text),"receipt");
        Check(lab.Keys.Count==2 && lab.Keys.Distinct().Count()==1 && lab.Count(text)==1 && store.EmptyDrafts,"idempotent retry");
        Console.WriteLine("PASS PKCE, discovery, participant list, search, paging, draft, lost receipt and exact re-send");
        view.SetActive(false);
        lab.Reply("Perfeito! Vou levar os ingressos.");
        view.SetActive(true);
        await Wait(()=>Body("Perfeito! Vou levar os ingressos."),"reply on resume");
        Tap("Quote",Named<Button>("Quote").Count()-1);
        draft.Text="Combinado!";
        await Shot("04-conversa");
        Tap("Send");
        await Wait(()=>Has("ConfirmAudience"),"citation stays local");
        Tap("ConfirmAudience"); Tap("Send");
        const string quote="Combinado!";
        await Wait(()=>Body(quote),"reply confirmed");
        Check(lab.Count(quote)==1,"visible reply");
        view.Dispose();
        view=Open();
        window.Content=view;
        await Wait(()=>Has("Conversation"),"restored account");
        Check(lab.Visits==2 && lab.Renewals==2,"no browser on reopen");
        Tap("Conversation");
        await Wait(()=>Body(quote),"received after reopen");
        await Shot("05-historico");
        lab.Reply("Até sábado!");
        lab.Invite();
        Check(view.Back(),"return from chat");
        await Wait(()=>Named<Button>("Conversation").Count()==4,"invited");
        Check(Has("NewCount"),"new reply badge");
        Get<TextBox>("Search").Text="ate sabado";
        Check(Named<Button>("Conversation").Count()==1,"find by preview");
        Get<TextBox>("Search").Text="planejamento";
        Tap("Conversation");
        await Wait(()=>Get<TextBox>("Draft").IsEnabled,"request chat");
        Get<TextBox>("Draft").Text="Organize nossa manhã de sábado em um roteiro.";
        Tap("Send");
        await Wait(()=>Has("Progress") && Get<TextBlock>("Progress").Text!.Contains("Na fila"),"queue");
        await Task.Run(lab.DeliverAsync);
        view.SetActive(false);
        view.SetActive(true);
        await Wait(()=>Has("OpenDocument"),"reference received");
        Check(Get<TextBlock>("Progress").Text!.Contains("Processamento concluído"),"request status");
        await Shot("06-pedido");
        Tap("OpenDocument");
        await Wait(()=>Has("DocumentText"),"authorized text preview");
        Check(Get<SelectableTextBlock>("DocumentText").Text!.Contains("Feira do parque"),"actual bytes");
        await Shot("07-documento");
        Check(view.Back() && !Has("DocumentText"),"back to conversation");
        lab.Alter=true;
        Tap("OpenDocument");
        await Wait(()=>Has("DocumentError"),"tampered document");
        Check(!Has("DocumentText") && Get<TextBlock>("DocumentError").Text!.Contains("verificar"),"reject altered text");
        Tap("CloseDocument");
        lab.Alter=false;
        lab.Withdraw();
        Tap("OpenDocument");
        await Wait(()=>Has("DocumentError"),"revoked document");
        Check(!Has("DocumentText") && Get<TextBlock>("DocumentError").Text!.Contains("indisponível"),"no cached grant");
        Tap("CloseDocument");
        lab.Offline=true;
        var sent=lab.Keys.Count;
        Get<TextBox>("Draft").Text="Rascunho privado";
        Tap("Send");
        await Wait(()=>Get<TextBox>("Draft").IsEnabled && Get<Button>("Send").IsEnabled,"offline draft");
        Check(!Get<TextBox>("Draft").IsReadOnly && lab.Keys.Count==sent,"keep editable before dispatch");
        lab.Offline=false;
        Console.WriteLine("PASS document read, substitution, grant revocation, offline before dispatch");
        view.SetActive(false);
        Check(store.ReadDrafts()!=null,"save before suspension");
        var prior=lab.Commands;
        lab.WrongSubject=true;
        view.SetActive(false);
        view.SetActive(true);
        await Wait(()=>Has("Connect"),"reject subject change");
        Check(lab.Commands==prior && store.Load()==null && store.ReadDrafts()==null && !Has("Body"),"end on drift");
        lab.WrongSubject=false;
        Tap("Connect");
        await Wait(()=>Has("Conversation"),"fresh sign-in");
        Tap("Account");
        Tap("Logout");
        await Wait(()=>Has("Connect"),"logout");
        Check(store.Load()==null && lab.Revocations==2,"logout revocation");
        view.Dispose();
        window.Close();
        Console.WriteLine("PASS resume, reply, quote, refresh across reopen, subject drift, logout and revocation");
        return true;
    }
}
