using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class Planner
{
    internal Func<Task<Stream?>>? SaveTarget { get; init; }
    internal CancellationToken SessionEnded { get; init; }
    private TaskCompletionSource? _resume;
    internal void ResumePicker()=>_resume?.TrySetResult();

    private static string Markdown(WorkPlan plan)
    {
        // Fields are validated single lines. Indent user text as literal Markdown,
        // including links and image syntax supplied as evidence.
        var text=new StringBuilder("# Mai · Plano pessoal\n\nFormato Markdown v1 · Registro local\n\n");
        void Field(string label,string value)=>text.Append(label).Append("\n\n    ").Append(value).Append("\n\n");
        Field("Plano",plan.Name);
        int number=0;
        foreach(var mission in plan.Missions)
        {
            text.Append("## Missão ").Append(++number).Append("\n\n");
            Field("Objetivo",mission.Title);
            Field("Critério",mission.Acceptance);
            Field("Estado",mission.Suggested!=null && mission.State==Step.Ready && !plan.Waiting(mission).Any()
                ? "Responsável sugerido · Sem execução" : Status(plan,mission));
            foreach(var id in mission.Needs) Field("Depende de",plan.Find(id).Title);
            if(mission.Obstacle!=null) Field("Impedimento",mission.Obstacle);
            int version=0;
            foreach(var attempt in mission.Attempts??[])
            {
                text.Append("### Entrega v").Append(++version).Append("\n\n");
                Field("Resultado",attempt.Result);
                Field("Evidência",attempt.Evidence);
                if(attempt.Correction!=null) Field("Ajuste",attempt.Correction);
            }
        }
        return text.ToString();
    }

    internal static Stream NewDocument(string path)
    {
        try { return new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None); }
        catch(IOException) when(File.Exists(path)) { throw new PlanError("Esse nome já existe. Escolha outro nome."); }
    }

    private void Export(WorkPlan plan)
    {
        if(room!=null || !ReferenceEquals(Plan,plan)) return;
        var stop=CancellationTokenSource.CreateLinkedTokenSource(SessionEnded);
        var ct=stop.Token;
        Page("Exportar plano",()=>{stop.Cancel(); stop.Dispose(); Home();});
        var page=_generation;
        bool Live()=>!ct.IsCancellationRequested && page==_generation && current() && ReferenceEquals(Plan,plan);
        var document=Markdown(plan.Checked());
        _body.Children.Add(Label("Markdown (.md) · Sem senha",17,bold:true,wrap:true));
        _body.Children.Add(Label("Cópia para leitura, sem perfis da equipe. Não restaura o plano na Mai. O destino pode sincronizar o arquivo e mantê-lo após a saída da conta.",15,Muted,wrap:true));
        _body.Children.Add(new ScrollViewer{MaxHeight=228,Content=Label(document,14,wrap:true)});
        var status=Label("",15,Muted,wrap:true);
        status.Name="ExportStatus";
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var save=ActionRow("ChoosePlanFile","Escolher destino",null,true);
        _body.Children.Add(status);
        save.Click+=async (_,_)=>{
            if(!Live() || !save.IsEnabled) return;
            save.IsEnabled=false;
            status.Text="";
            try
            {
                using var file=SaveTarget==null?await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(
                    new FilePickerSaveOptions{Title="Salvar novo arquivo",SuggestedFileName="Plano-Mai.md",
                        DefaultExtension="md",ShowOverwritePrompt=true}):null;
                // On Android the picker result can precede the foreground callback.
                if(!current() && !ct.IsCancellationRequested)
                {
                    _resume=new(TaskCreationOptions.RunContinuationsAsynchronously);
                    await _resume.Task.WaitAsync(ct);
                }
                if(!Live()) return;
                Stream? target=null;
                if(SaveTarget!=null) target=await SaveTarget();
                else if(file?.TryGetLocalPath() is {} path) target=NewDocument(path);
                else if(file!=null)
                {
                    if(!OperatingSystem.IsAndroid() || file.Path.Scheme!="content" ||
                        (await file.GetBasicPropertiesAsync()).Size!=0)
                        throw new PlanError("Escolha um arquivo novo em um destino local.");
                    if(!Live()) return;
                    target=await file.OpenWriteAsync();
                }
                if(target==null) { if(Live()) status.Text="Exportação cancelada."; return; }
                var name=file?.Name ?? (target is FileStream local ? Path.GetFileName(local.Name) : null);
                await using(target)
                {
                    if(!Live()) return;
                    if(target.CanSeek && (target.Position!=0 || target.Length!=0))
                        throw new PlanError("Esse arquivo já tem conteúdo. Escolha outro nome.");
                    await target.WriteAsync(Encoding.UTF8.GetBytes(document),ct);
                    await target.FlushAsync(ct);
                }
                if(Live()) status.Text=string.IsNullOrWhiteSpace(name) ? "Plano exportado." : $"Plano salvo como {name}";
            }
            catch(OperationCanceledException) { if(Live()) status.Text="Exportação cancelada."; }
            catch(Exception e) when(e is not OutOfMemoryException)
            {
                if(Live()) status.Text=e is PlanError ? e.Message : "Falha ao salvar. Confira o destino e escolha um novo arquivo.";
            }
            finally { _resume=null; save.IsEnabled=true; }
        };
    }
}
