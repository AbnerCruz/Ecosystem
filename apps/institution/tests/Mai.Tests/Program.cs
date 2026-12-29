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
        internal bool FailWrite, FailClear;
        public void WriteDrafts(string? json)
        {
            if (FailWrite || (FailClear && json==null)) throw new IOException();
            if(Journal==null) drafts=json;
            else if(json==null) File.Delete(Journal);
            else File.WriteAllText(Journal,json);
        }
    }

    public static void Main(string[] args)
    {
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
        bool personal=scenario is "--mine" or "--refine";
        using var lab=new Fixture(empty:personal || scenario is "--start" or "--versions",cancellation:scenario is "--tasks" or "--summaries" or "--hold" or "--pause-copy" or "--stop-held" or "--again", control:scenario is "--hold" or "--pause-copy" or "--stop-held" or "--again");
        if(personal) lab.AllowOwnDraft();
        string myImage="";
        var store=new Device();
        var window=new Window { Width=390,Height=796,CanResize=false };
        var saved=new MemoryStream();
        Action? onPicker=null;
        int saveRequests=0;
        bool chooseDestination=false;
        string copyPath=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".mai");
        if(personal || scenario is "--first-list" or "--undo-text") store.Journal=copyPath;
        string Samples(string file)=>Path.Combine(Environment.GetEnvironmentVariable("MAI_SAMPLES")??".",file+".png");
        byte[]? composition=null;
        byte[] sample=Fixture.PdfSample();
        if(scenario is "--board" or "--manage" or "--focus" or "--brief" or "--teams" or "--roster" or "--unit-profile" or "--roles" or "--planning" or "--impact" or "--agenda" or "--timeline" or "--children" or "--flow" or "--resources" or "--switch" or "--archive" or "--guard" or "--deliver" or "--review" or "--variants" or "--steps" or "--visual" or "--proof" or "--restrict" or "--my-files" or "--host-binding") lab.PrepareBoard();
        ManagementFactory? selected=null;
        bool adapterReady=scenario!="--host-binding";
        CancellationToken sessionEnd=default;
        MainView Open()=>new(lab.Instance,store,lab.Browser,lab) {
            Management=scenario is "--management-host" or "--candidates" or "--assign-human" or "--approval-status" or "--agent-state" or "--cycle-status" or "--agent-options" or "--rename-open" or "--guidance" or "--result-review" ? (b,end)=>selected?.Invoke(b,end) : scenario is "--open-mission" or "--resume-open"?lab.CreationBoard:scenario is "--work-status" or "--mission-file"?lab.ReadOnlyBoard:(_,ended)=>{ sessionEnd=ended; return adapterReady?lab.Board:null; },
            FinalReplies=lab.Receipts,
            QueueControl=scenario is "--hold" or "--pause-copy" or "--stop-held" or "--again" ? lab : null,
            Files=scenario is "--pdf" or "--mobile" ? lab : null,
            SelectPersonalFile=()=>{ onPicker?.Invoke(); return Task.FromResult<Stream?>(File.OpenRead(copyPath)); },
            SaveTarget=scenario=="--mission-file"?()=>{ saveRequests++; return Task.FromResult<Stream?>(chooseDestination?File.Create(copyPath):null); }:()=>Task.FromResult<Stream?>(scenario is "--copies" or "--my-files"?File.Create(copyPath):scenario=="--visual"?saved=new MemoryStream():saved),
            SelectReviewFile=personal?zip=>{ Check(!zip,"capture only"); onPicker?.Invoke(); return Task.FromResult<Stream?>(File.OpenRead(Samples(myImage))); }:scenario=="--visual"?zip=>Task.FromResult<Stream?>(zip?
                new MemoryStream(composition!):File.OpenRead(Samples("61-gestao"))):null,
            SelectText=scenario=="--undo-text"?async ct=>{
                await using var file=File.OpenRead(copyPath+".md");
                return await TextAttachment.ReadAsync("Passeio.md",file,ct);
            }:scenario is "--mission-file" or "--result-review"?async ct=>{
                onPicker?.Invoke();
                return await TextAttachment.ReadAsync("Notas.md",new MemoryStream("Notas pessoais da edição"u8.ToArray()),ct);
            }:scenario is "--pdf" or "--mobile" ? async ct=>new TextAttachment("Mapa.pdf","PDF · 1 KB",
                await PdfPart.LoadAsync("Mapa.pdf",new MemoryStream(sample),ct)) : scenario is "--file" or "--recipient" ? async ct=>await TextAttachment.ReadAsync("Lista.md",
                new MemoryStream("# Trilha\nÁgua e lanche"u8.ToArray()),ct) : null };
        var view=Open();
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
        await Wait(()=>Has("Connect"),"first access");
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
                Tap("Logout");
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
                async Task Resume(ManagementFactory factory)
                {
                    view.Dispose(); selected=factory; view=Open(); window.Content=view;
                    await Chat(); await Wait(()=>Has("ResumeMission"),"resume");
                    Check(Get<TextBox>("Draft").Text=="Checar ordem","draft");
                    Tap("ResumeMission");
                    await Wait(()=>Has("ResultStatus") && Has("ResultCompare"),"comparison restored");
                }
                selected=remote;
                await Chat();
                Get<TextBox>("Draft").Text="Checar ordem";
                Tap("RoomInfo"); Tap("OrgOpen");
                await Wait(()=>Has("OrgMission"),"board");
                Tap("OrgMission",Named<Button>("OrgMission").ToList().FindIndex(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Revisar catálogo.")==true));
                await Wait(()=>Has("OpenResult") && Has("MissionFile"),"result available");
                Tap("MissionFile"); await Wait(()=>Shown("Abrir · Notas.md"),"attached");
                Tap("OpenResult");
                await Wait(()=>Has("ResultCompare"),"http versions");
                Check(Shown("Índice por data") && Shown("Índice por autor") && !Has("OrgAccept") && !Has("OrgReturn"),"read only");
                await Shot("224-resultado");
                Get<ComboBox>("ResultItem").SelectedIndex=1;
                Tap("OrgChat"); await Wait(()=>Has("ResumeMission"),"destination");
                await Resume((_,_)=>lab.Board);
                Check(Has("OrgAccept") && Has("OrgReturn"),"authorized decisions only");
                Check(Shown("Título e data") && Get<ComboBox>("ResultItem").SelectedIndex==1,"second item restored");
                Get<ComboBox>("ResultItem").SelectedIndex=0;
                Tap("OrgAccept"); await Wait(()=>Has("OrgOption"),"review");
                Tap("OrgOption",1); Tap("OrgOption",2);
                view.Back(); await Wait(()=>Has("OrgAccept"),"draft");
                Tap("OrgAccept"); await Wait(()=>Has("OrgSave") && Shown("Resultado v1"),"review draft v1");
                await Shot("225-aceite");
                Tap("OrgSave");
                await Wait(()=>Has("ResultStatus") && Shown("v1 · Aceita"),"accepted older option");
                Tap("OrgChat"); await Wait(()=>Has("ResumeMission"),"saved shortcut");
                await Resume(remote);
                Check(Shown("v1 · Aceita") && Shown("v2 · Última enviada") && !Has("OrgAccept"),"verified selection");
                await Shot("226-recibo");
                withdraw(); Tap("BoardRefresh");
                await Wait(()=>Has("ResultUnavailable") && !Has("ResultCompare") && !Shown("Índice por autor"),"access withdrawn");
                view.Back(); await Wait(()=>Has("MissionFile") && Shown("Abrir · Notas.md") && !Has("OpenResult"),"personal file retained");
                Check(!File.Exists(copyPath) && saveRequests==0 && !store.ReadDrafts()!.Contains("Índice por autor"),"no export or cached result");
            });
            view.Dispose(); window.Close();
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
        if(scenario is "--approval-status" or "--agent-state" or "--cycle-status")
        {
            window.Width=360; window.Height=704;
            await lab.CheckAgentState(scenario=="--cycle-status",scenario=="--approval-status",async (select,allow,waiting,withdraw)=>{
                selected=select;
                Tap("Connect");
                await Wait(()=>Has("Search") && Get<Button>("Reload").IsEnabled,"roster");
                Get<TextBox>("Search").Text="fotografia"; Tap("Conversation");
                await Wait(()=>Has("RoomInfo") && Get<Button>("RoomInfo").IsEnabled,"chat");
                if(scenario=="--approval-status") Get<TextBox>("Draft").Text="Revisar o título";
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
            if(scenario=="--approval-status") Console.WriteLine("PASS 360dp SQLite HTTP approval wait, domain expiry, execution read revoked, draft retained, no send or dispatch");
            else if(scenario=="--cycle-status") Console.WriteLine("PASS 360dp HTTP: reassigned agent, old wait retained only in history, current queue visible");
            else Console.WriteLine("PASS 360dp agent status: dependency to ready, no provider or dispatch, synthetic historical budget wait, scoped withdrawal, lease classifier, chat preserved");
            return true;
        }
        if(scenario is "--candidates" or "--assign-human" or "--agent-options" or "--rename-open")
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
            Console.WriteLine(scenario=="--rename-open" ? "PASS 360dp open title: direct grant, back, draft across unrelated refresh, lost reply, read back, revoked save and replay, draft preserved, idempotence, key conflict, assigned rejected, one concurrent winner, zero jobs" : scenario=="--agent-options" ? "PASS 360dp agent comparison: direct grant, home scope, disabled, no provider, human separation, withdrawal, draft preserved, no assignment or jobs" : scenario=="--assign-human" ? "PASS 360dp human: cancel, confirm, lost reply, read-back, draft, replay, grant revoked, nonparticipant and agent excluded, version conflict, one concurrent winner, zero jobs" : "PASS 360dp candidates over HTTP: read alone hidden, direct grant, human participants only, merged roles, existing work, withdrawal, mission unchanged, zero jobs");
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
                Tap("RoomInfo");
                Check(Has("ManagementUnavailable") && !Has("OrgOpen"),"no management profile");
                view.Back();
                selected=select;
                Tap("RoomInfo"); Tap("OrgOpen");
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
                Check(Has("RoomInfo") && Get<TextBox>("Draft").IsEnabled,"conversation retained");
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
            Check(Shown("Ateliê Aurora") && Shown("Nenhuma missão ativa") && !Has("OrgMission"),"empty organization");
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
            Tap("Logout");
            await Wait(()=>Has("Connect") && store.EmptyDrafts,"session wipe");
            view.Dispose();
            window.Close();
            Console.WriteLine("PASS room-scoped plan, write failure, roles and version pin, dependency cycle, block/reopen, evidence/rework, personal acceptance, takeover, cancel, no jobs, revocation");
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
            await Task.Run(lab.DeliverAnswersAsync);
            view.SetActive(true);
            await Wait(()=>Body("A feira abre às 8h, na praça.") && Body("O último trem sai às 17h."),"ordinary history");
            Tap("OrderDetails");
            Check(Get<Button>("FindResult").Content?.ToString()=="Buscar documento","v1 without explicit receipt capability");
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
            Tap("Resend");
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
            Check(Get<TextBlock>("OrderNotice").Text=="Pedido concluído","one update remains");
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
            Tap("Resend");
            await Wait(()=>Has("SavePdf") && !Has("RemovePdf"),"downloadable");
            Check(lab.FileCount==1 && lab.Count("PDF · Mapa.pdf\n\nO mapa do parque")==1,"single pair");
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
            const string expected="> Clara: Abre às nove. A gente pode tomar café na praça antes.\n\n"+multiline;
            await Wait(()=>Body(expected),"one exact quoted send");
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
        if (scenario=="--orders")
        {
            lab.Invite();
            Tap("Connect");
            await Wait(()=>Named<Button>("Conversation").Count()==4,"new chat");
            Check(!Has("Orders"),"no placeholder");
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
            Check(Get<TextBlock>("Progress").Text=="Mai · Concluído","actual state");
            Check(view.Back(),"back to filtered inbox");
            await Wait(()=>Has("Order"),"return to request list");
            lab.WithdrawWork();
            view.SetActive(false);
            view.SetActive(true);
            await Wait(()=>!Has("Order"),"revoke work");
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
        Tap("Resend");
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
        const string quote="> Clara: Perfeito! Vou levar os ingressos.\n\nCombinado!";
        await Wait(()=>Body(quote),"quote confirmed");
        Check(lab.Count(quote)==1,"visible quote");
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
        Check(Get<TextBlock>("Progress").Text!.Contains("Concluído"),"request status");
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
