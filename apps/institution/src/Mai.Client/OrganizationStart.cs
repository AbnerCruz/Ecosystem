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
    private void StartOrganization(MessagesInbox inbox,IOrganizationStart source,Action? previous,CancellationToken ct)
    {
        var back=Icon("OrgStartBack",previous==null?"Voltar às conversas":"Voltar à nova conversa",BackPath);
        string? room=null;
        back.Click+=(_,_)=>{
            if(previous==null || room!=null) Back();
            else previous();
        };
        var name=Input("OrgStartName","Nome da organização");
        name.MaxLength=80;
        name.PlaceholderText=null;
        var create=ActionButton("OrgStartSave","Criar e abrir conversa",true);
        create.HorizontalAlignment=HorizontalAlignment.Stretch;
        name.Text=inbox.Drafts.OrganizationName??"";
        create.IsEnabled=name.Text.Length>0;
        var saved=Label("Rascunho neste aparelho",14,Muted,wrap:true);
        saved.Name="OrgStartDraft";
        saved.IsVisible=create.IsEnabled;
        var status=Label("",15,Error,wrap:true);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var heading=Row("Auto,*",back,Label("Nova organização",20,bold:true));
        heading.Margin=new(6,10);
        var form=new StackPanel{Spacing=14,Margin=new(16),Children={
            Label("Só você participa no início. Suas entregas precisam da aprovação de outra pessoa autorizada.",15,Muted,wrap:true),
            Label("Nome da organização",16,bold:true,wrap:true),
            name,saved,create,status}};
        var screen=Column("Auto,*",heading,new ScrollViewer{Content=form});
        Content=screen;
        name.PropertyChanged+=(_,e)=>{
            if(e.Property!=TextBox.TextProperty || ct.IsCancellationRequested || Content!=screen || name.IsReadOnly) return;
            var value=name.Text?.Trim()??"";
            create.IsEnabled=Creation.Printable(value,80);
            saved.IsVisible=false;
            if(value.Length>0 && !create.IsEnabled) { status.Text="Confira o nome antes de continuar."; return; }
            var written=inbox.Drafts.SaveOrganizationName(create.IsEnabled?value:null);
            saved.IsVisible=written && create.IsEnabled;
            status.Text=written?"":"Não foi possível atualizar o rascunho neste aparelho.";
        };
        create.Click+=async (_,_)=>{
            if(ct.IsCancellationRequested || Content!=screen || !create.IsEnabled) return;
            create.IsEnabled=back.IsEnabled=false;
            name.IsReadOnly=true;
            status.Text="";
            try
            {
                bool opening=room!=null;
                room??=await source.StartAsync(inbox.BoundAccount,name.Text!.Trim(),ct);
                ct.ThrowIfCancellationRequested();
                if(Content!=screen) return;
                saved.IsVisible=false;
                if(!inbox.Drafts.SaveOrganizationName(null) && !opening)
                {
                    RetryOpen("Organização criada. O rascunho ainda está neste aparelho. Ao abrir, tentaremos apagá-lo novamente.");
                    return;
                }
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
                if(room!=null) RetryOpen("Organização criada. Tente abrir a conversa novamente.");
                else
                {
                    status.Text="Não foi possível criar a organização. Confira o acesso da conta.";
                    name.IsReadOnly=false;
                    create.IsEnabled=back.IsEnabled=true;
                }
            }
            void RetryOpen(string message)
            {
                status.Text=message;
                create.Content="Abrir conversa";
                AutomationProperties.SetName(create,"Abrir conversa");
                create.IsEnabled=back.IsEnabled=true;
            }
        };
    }
}
