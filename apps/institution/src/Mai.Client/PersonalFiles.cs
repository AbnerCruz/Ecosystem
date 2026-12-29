using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static Mai.Client.Elements;

namespace Mai.Client;

public sealed partial class MainView
{
    internal Func<Task<Stream?>>? SelectPersonalFile {get;init;}
}

internal sealed partial class ThreadView
{
    private Grid? _copies;
    // Android can deliver a picker result before OnResume. Never commit a file
    // operation in the background or discard the result solely for that reason.
    private TaskCompletionSource? _pickerResume;
    internal void ResumePicker()=>_pickerResume?.TrySetResult();
    private async Task AfterPicker()
    {
        if(_host.InForeground || _disposed) return;
        var pending=_pickerResume=new(TaskCreationOptions.RunContinuationsAsynchronously);
        try { await pending.Task.WaitAsync(_close.Token); }
        finally { if(_pickerResume==pending) _pickerResume=null; }
    }
    private void CloseCopies()
    {
        if(_copies==null) return;
        _pickerResume?.TrySetCanceled();
        _info.Children.Remove(_copies);
        _copies=null;
        _info.Children[^1].IsVisible=true;
    }

    private PersonalCopy? MySubmissions(OrgView data,string id)
    {
        if(data.Binding!=_inbox.BoundAccount || data.Room!=_room ||
            data.Controls?.Deliveries.SingleOrDefault(d=>d.Mission==id)?.Options is not {} variants) return null;
        var rounds=new List<WrittenRound>();
        foreach(var e in (data.Activity??[]).Where(x=>x.OwnSubmission).OrderBy(x=>x.Sequence))
        {
            var items=variants.Where(v=>v.Round==e.Round).Select(v=>new WrittenItem(v.Item,v.Result,v.Evidence)).ToArray();
            if(items.Length>0) rounds.Add(new(e.Round,DateTimeOffset.Parse(e.At),items));
        }
        return rounds.Count==0?null:new(Submissions:rounds.ToArray());
    }

    private void PersonalFiles(PersonalCopy? own=null,string? mission=null)
    {
        if(_copies!=null || !_ready || _disposed || !_host.InForeground || !_info.IsVisible || _sending) return;
        var panel=_copies=new Grid{Background=Surface};
        _info.Children[^1].IsVisible=false;
        _info.Children.Add(panel);
        var back=Icon("CopyBack","Voltar",BackPath);
        back.Click+=(_,_)=>CloseCopies();
        var header=Row("Auto,*",back,Label("Cópias pessoais",20,bold:true));
        header.Margin=new(6,8);
        var body=new StackPanel{Margin=new(16),Spacing=12};
        var status=Label("",15,Error,wrap:true);
        status.Name="CopyStatus";
        status.Margin=new(16,8);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        panel.Children.Add(Column("Auto,*,Auto",new Border{Background=Brushes.White,Child=header},new ScrollViewer{Content=body},status));
        bool Current()=>_copies==panel && !_disposed && _ready && !_sending && _host.InForeground &&
            _info.IsVisible && _inbox.Entries.Any(e=>e.Id==_room);
        void Note(string text)=>body.Children.Add(Label(text,15,Muted,wrap:true));
        void Page(string title)
        {
            body.Children.Clear();
            status.Text="";
            body.Children.Add(Label(title,18,bold:true,wrap:true));
        }
        void Action(string name,string text,Func<Task> run,bool primary=false)
        {
            var b=ActionButton(name,text,primary);
            b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.Click+=async (_,_)=>{
                if(!Current() || !body.IsEnabled || !b.IsEffectivelyVisible) return;
                body.IsEnabled=false;
                status.Text="";
                try { await run(); }
                catch(Exception e) when(e is not OutOfMemoryException)
                {
                    status.Text=e is PlanError?e.Message:"Não foi possível concluir. Confira o arquivo, a senha e o espaço disponível.";
                }
                finally { body.IsEnabled=true; }
            };
            body.Children.Add(b);
        }
        bool Empty()=>_state.Draft.Length==0 && _state.Quote==null && _state.Pdf==null && _state.Pending==null && !_confirmedUnsaved;
        void Preview(PersonalCopy copy)
        {
            Page(copy.Summary);
            if(copy.Submissions is {} rounds)
            {
                Note("Arquivo pessoal · somente leitura. Nenhuma decisão é aplicada à missão.");
                foreach(var round in rounds)
                {
                    body.Children.Add(Label($"Envio {round.Round} · {round.Sent.ToLocalTime():dd/MM/yyyy HH:mm}",16,bold:true));
                    foreach(var item in round.Items)
                    {
                        body.Children.Add(Label(item.Item+" · "+item.Result,16,wrap:true));
                        Note(item.Evidence);
                    }
                }
                return;
            }
            var destination=_destination;
            Note("Destino · "+destination.Title);
            if(copy.Text!=null) Note(destination.Participants);
            if(copy.Text is {} draft) body.Children.Add(Label(draft,16,wrap:true));
            if(copy.Plan is {} plan)
            {
                Note("Plano local. Restaurar não cria tarefas na organização.");
                foreach(var m in plan.Missions) Note(m.Title);
            }
            bool Free()=>copy.Text!=null?Empty():_inbox.Drafts.Plan(_room)==null;
            if(!Free())
            {
                Note(copy.Text!=null?"Esta conversa já tem um rascunho. Ele será mantido.":"Esta conversa já tem um plano. Ele será mantido.");
                return;
            }
            Action("CopyRestore",copy.Text!=null?"Restaurar sem enviar":"Restaurar plano pessoal",()=>{
                if(!Free()) throw new PlanError("O destino mudou. Abra a cópia novamente.");
                if(copy.Text is {} text)
                {
                    var saved=new Draft(text,null,null,text.Length,text.Length,Audience:AudienceOf(destination));
                    _inbox.Drafts.Save(_room,saved);
                    _state.Restore(saved);
                    _draft.Text=text;
                    _draft.CaretIndex=text.Length;
                    CloseInfo();
                }
                else
                {
                    _inbox.Drafts.CommitPlan(_room,null,copy.Plan! with {FromFile=true});
                    Page("Plano restaurado");
                    Note(copy.Summary);
                    Action("CopyView","Abrir plano",()=>{ CloseCopies(); OpenPlan(); return Task.CompletedTask; },true);
                }
                return Task.CompletedTask;
            },true);
        }
        void Password(PersonalCopy? copy,byte[]? input=null)
        {
            Page(copy?.Summary??"Abrir arquivo");
            if(copy!=null) Note(copy.Plan!=null?"Inclui missões, entregas e perfis de agentes locais. Os perfis de pessoas ficam anônimos.":
                copy.Text!=null?"Só o texto digitado, sem citações nem anexos.":"Só os textos e referências dos seus envios nesta missão, sem capturas nem pareceres.");
            if(copy?.Text is {} message) body.Children.Add(new ScrollViewer{MaxHeight=112,Content=Label(message,15,wrap:true)});
            if(copy!=null) Note("Confira se o texto contém dados privados. Use uma senha exclusiva de 12 ou mais caracteres. Sem ela, a cópia não pode ser recuperada.");
            var password=Input("CopyPassword","Senha do arquivo");
            password.PasswordChar='●';
            body.Children.Add(password);
            var confirm=Input("CopyConfirm","Repita a senha");
            confirm.PasswordChar='●';
            if(copy!=null) body.Children.Add(confirm);
            Action("CopyProceed",copy==null?"Ver conteúdo":"Salvar arquivo",async ()=>{
                var secret=password.Text??"";
                if(copy!=null && (secret.Trim().Length<12 || secret!=confirm.Text))
                    throw new PlanError("Use ao menos 12 caracteres e repita a mesma senha.");
                password.Text=confirm.Text="";
                var token=_close.Token;
                if(copy==null)
                {
                    var read=await Task.Run(()=>PersonalCopy.Open(input!,secret),token);
                    if(Current()) Preview(read);
                    return;
                }
                var bytes=await Task.Run(()=>copy.Seal(secret),token);
                if(!Current()) return;
                using var file=_host.SaveTarget==null?await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(
                    new FilePickerSaveOptions{Title="Salvar cópia pessoal",SuggestedFileName="Copia-Mai.mai",ShowOverwritePrompt=true}):null;
                await AfterPicker();
                if(!Current() || file==null && _host.SaveTarget==null) return;
                if(mission!=null)
                {
                    if(_host.Organization is not IMissionHistory history) throw new InvalidOperationException();
                    var live=await history.ReadHistoryAsync(_inbox.BoundAccount,_room,mission,token);
                    if(!Current()) return;
                    if(System.Text.Json.JsonSerializer.Serialize(MySubmissions(live,mission))!=System.Text.Json.JsonSerializer.Serialize(copy))
                        throw new PlanError("A missão mudou. Volte à atividade e confira os envios.");
                }
                await using(var output=file!=null?await file.OpenWriteAsync():await _host.SaveTarget!())
                {
                    await AfterPicker();
                    if(output==null || !Current()) return;
                    if(output.CanSeek) output.SetLength(0);
                    await output.WriteAsync(bytes,token);
                    await output.FlushAsync(token);
                }
                if(Current()) { Page("Cópia salva"); Note(copy.Summary); Note("Guarde a senha separada do arquivo."); }
            },true);
        }
        if(own!=null) { Password(own); return; }
        Page("Nesta conversa");
        Note("Escolha um conteúdo por arquivo. A cópia permanece após sair da conta.");
        if(_state.Pending==null && !_confirmedUnsaved && !string.IsNullOrWhiteSpace(_state.Draft))
            Action("CopyDraft","Salvar texto do rascunho",()=>{ Password(new(Text:_state.Draft)); return Task.CompletedTask; });
        if(_inbox.Drafts.Plan(_room) is {} personal)
            Action("CopyPlan","Salvar plano pessoal",()=>{ Password(PersonalCopy.PersonalPlan(personal)); return Task.CompletedTask; });
        Action("CopyOpen","Abrir cópia protegida",async ()=>{
            var bytes=await ReadPersonalFile();
            await AfterPicker();
            if(bytes!=null && Current()) Password(null,bytes);
        },true);
        Note("Você poderá conferir o conteúdo antes de restaurar. Nada será enviado ou substituído.");
    }

    private async Task<byte[]?> ReadPersonalFile()
    {
        var ct=_close.Token;
        if(_host.SelectPersonalFile is {} select)
        {
            await using var stream=await select();
            return stream==null?null:await CaptureFile.Read(stream,PersonalCopy.Limit,ct);
        }
        var files=await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new(){
            Title="Abrir cópia pessoal",AllowMultiple=false});
        using var file=files.SingleOrDefault();
        if(file==null) return null;
        await using var input=await file.OpenReadAsync();
        return await CaptureFile.Read(input,PersonalCopy.Limit,ct);
    }
}
