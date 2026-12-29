using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

internal interface IOrganizationStart
{
    bool CanStart(MessagesBinding binding);
    Task<string> StartAsync(MessagesBinding binding,string name,CancellationToken ct);
}

public sealed partial class MainView
{
    private void StartOrganization(MessagesInbox inbox,IOrganizationStart source,Control? previous,CancellationToken ct)
    {
        var back=Icon("OrgStartBack","Voltar à nova conversa",BackPath);
        string? room=null;
        back.Click+=(_,_)=>{
            if(previous==null || room!=null) Back();
            else Content=previous;
        };
        var name=Input("OrgStartName","Nome da organização");
        name.MaxLength=80;
        var create=ActionButton("OrgStartSave","Criar e abrir conversa",true);
        create.HorizontalAlignment=HorizontalAlignment.Stretch;
        create.IsEnabled=false;
        var status=Label("",15,Error,wrap:true);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var heading=Row("Auto,*",back,Label("Nova organização",20,bold:true));
        heading.Margin=new(6,10);
        var form=new StackPanel{Spacing=14,Margin=new(16),Children={
            Label("Só você",17,bold:true),
            Label("A conversa começa vazia. Abra os detalhes da conversa para organizar a equipe e as missões.",15,Muted,wrap:true),
            name,create,status}};
        var screen=Column("Auto,*",heading,new ScrollViewer{Content=form});
        Content=screen;
        name.PropertyChanged+=(_,e)=>{
            if(e.Property==TextBox.TextProperty) create.IsEnabled=Creation.Printable(name.Text?.Trim()??"",80);
        };
        create.Click+=async (_,_)=>{
            if(ct.IsCancellationRequested || Content!=screen || !create.IsEnabled) return;
            create.IsEnabled=back.IsEnabled=false;
            name.IsReadOnly=true;
            status.Text="";
            try
            {
                room??=await source.StartAsync(inbox.BoundAccount,name.Text!.Trim(),ct);
                var entries=await inbox.ListAsync(ct,()=>Content==screen && !ct.IsCancellationRequested);
                ct.ThrowIfCancellationRequested();
                var entry=entries.Single(e=>e.Id==room);
                inbox.Drafts.Restore(inbox,entries);
                CloseCreation();
                Content=_home;
                _requests=[];
                SelectOrders(false);
                OpenRoom(entry);
            }
            catch(Exception ex) when(ex is not OutOfMemoryException)
            {
                if(ct.IsCancellationRequested || Content!=screen) return;
                status.Text=room==null?"Não foi possível criar a organização. Confira o acesso da conta.":
                    "Organização criada. Tente abrir a conversa novamente.";
                name.IsReadOnly=room!=null;
                if(room!=null)
                {
                    create.Content="Abrir conversa";
                    AutomationProperties.SetName(create,"Abrir conversa");
                }
                create.IsEnabled=back.IsEnabled=true;
            }
        };
    }
}
