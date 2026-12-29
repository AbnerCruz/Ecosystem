using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed record InstructionRevision(long Number,string Text);
internal interface IInstructionHistory
{
    Task<InstructionRevision[]> InstructionsAsync(MessagesBinding binding,string room,OrgProfile profile,CancellationToken ct);
}

internal sealed partial class ThreadView
{
    private void CompareInstructions(StackPanel form,OrgProfile profile,TextBox field,OrgChange edit,Button save)
    {
        if(profile.Revision<2 || _host.Organization is not IInstructionHistory history) return;
        var compare=ActionButton("OrgCompare","Comparar instruções");
        var panel=new StackPanel{Spacing=8,IsVisible=false};
        var staged=Label("",15,Accent,wrap:true);
        staged.IsVisible=false;
        AutomationProperties.SetLiveSetting(staged,AutomationLiveSetting.Polite);
        field.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty) staged.IsVisible=false;};
        form.Children.Add(staged);
        form.Children.Add(compare);
        form.Children.Add(panel);
        void Expand(bool show)
        {
            panel.IsVisible=show;
            save.IsEnabled=!show;
            compare.Content=show?"Fechar comparação":"Comparar instruções";
            AutomationProperties.SetName(compare,compare.Content.ToString());
        }
        compare.Click+=async (_,_)=>{
            if(!_host.InForeground || !ReferenceEquals(_editing,edit)) return;
            Expand(!panel.IsVisible);
            if(!panel.IsVisible || panel.Children.Count>0) return;
            compare.IsEnabled=false;
            InstructionRevision[] versions;
            try
            {
                versions=await history.InstructionsAsync(_inbox.BoundAccount,_room,profile,_close.Token);
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {
                panel.Children.Add(Label("Histórico indisponível. Reabra o perfil.",15,Muted,wrap:true));
                return;
            }
            finally { compare.IsEnabled=true; }
            if(!_host.InForeground || !ReferenceEquals(_editing,edit)) return;
            if(versions.Length<profile.Revision-1)
                panel.Children.Add(Label("Parte do histórico não foi registrada.",14,Muted,wrap:true));
            if(versions.Length==0) return;
            var pick=new ComboBox{Name="OrgVersion",ItemsSource=versions.Select(v=>"Instruções v"+v.Number).ToArray(),
                HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=48,SelectedIndex=0};
            AutomationProperties.SetName(pick,"Versão anterior");
            var before=Label("",16,wrap:true);
            var explanation=Label("",14,Muted,wrap:true);
            var use=ActionButton("OrgUseVersion","Usar versão");
            use.HorizontalAlignment=HorizontalAlignment.Stretch;
            panel.Children.Add(pick);
            panel.Children.Add(before);
            panel.Children.Add(Label("Atual · v"+profile.Revision,14,Accent,true));
            panel.Children.Add(Label(profile.Instructions,16,wrap:true));
            panel.Children.Add(explanation);
            panel.Children.Add(use);
            void Update()
            {
                if(pick.SelectedIndex<0) { use.IsEnabled=false; return; }
                var chosen=versions[pick.SelectedIndex];
                before.Text=chosen.Text;
                string caption=$"Usar v{chosen.Number} como v{profile.Revision+1}";
                use.Content=caption;
                AutomationProperties.SetName(use,caption);
                bool changed=field.Text!=profile.Instructions;
                bool same=profile.Instructions==chosen.Text;
                bool valid=Creation.Printable(chosen.Text,800) && chosen.Text==chosen.Text.Trim();
                use.IsEnabled=!changed && !same && valid;
                explanation.Text=changed?"Há uma edição em andamento. O texto foi preservado.":
                    same?"Esta versão já corresponde à atual.":!valid?"Versão disponível apenas para leitura.":
                    "Escolha uma versão para carregar o texto no editor.";
            }
            pick.SelectionChanged+=(_,_)=>Update();
            field.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty) Update();};
            Update();
            use.Click+=(_,_)=>{
                if(!use.IsEnabled) return;
                field.Text=versions[pick.SelectedIndex].Text;
                staged.Text=$"Texto da v{versions[pick.SelectedIndex].Number} carregado. Salve para criar a v{profile.Revision+1}.";
                staged.IsVisible=true;
                Expand(false);
                field.BringIntoView();
            };
            panel.BringIntoView();
        };
    }
}

internal sealed partial class ThreadView
{
    private void GuidancePage(StackPanel body,OrgView data,OrgMission mission)
    {
        body.Children.Add(Label(mission.Title,18,bold:true,wrap:true));
        if(data.Guidance is not {Length:>0} versions)
        {
            body.Children.Add(Label("Orientações indisponíveis.",15,Muted));
            return;
        }
        string Credit(Mai.Context.GuidanceRevision item)
        {
            var author=item.Author==data.Binding.PrincipalId?"Você":
                data.People.FirstOrDefault(p=>p.Id==item.Author)?.Name??"Autoria indisponível";
            return DateTimeOffset.TryParse(item.At,out var at)?author+" · "+at.LocalDateTime.ToString("dd/MM/yyyy HH:mm"):author;
        }
        static string Content(string text)=>text==""?"Sem orientações":text;
        var current=versions[0];
        var heading=Label($"Atual · v{current.Number}",16,Accent,true);
        heading.Name="GuidanceCurrent";
        body.Children.Add(heading);
        body.Children.Add(Label(Credit(current),14,Muted,wrap:true));
        body.Children.Add(Label(Content(current.Text),16,wrap:true));
        if(versions.Length==1)
        {
            if(current.Number>1) body.Children.Add(Label("Versões anteriores indisponíveis.",14,Muted,wrap:true));
            return;
        }
        var pick=new ComboBox{Name="GuidancePrior",HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=48,
            ItemsSource=versions.Skip(1).Select(v=>"Comparar com v"+v.Number).ToArray(),SelectedIndex=0};
        AutomationProperties.SetName(pick,"Versão anterior das orientações");
        var credit=Label("",14,Muted,wrap:true);
        var before=Label("",16,wrap:true);
        before.Name="GuidanceBefore";
        var use=ActionButton("DraftGuidance","Usar como rascunho");
        body.Children.Add(pick);
        body.Children.Add(credit);
        body.Children.Add(before);
        body.Children.Add(use);
        if(versions[^1].Number>1) body.Children.Add(Label("Últimas 6 versões",14,Muted));
        bool CanStage(Mai.Context.GuidanceRevision prior)=>_host.Organization is IOrganizationActions &&
            data.Controls is {} controls && controls.Editable.Contains(mission.Id) && controls.Allowed.Contains(OrgOp.EditMission) &&
            !_reviewDrafts.ContainsKey(mission.Id) && mission.Instructions==current.Text && current.Text!=prior.Text &&
            (current.Text=="" || Creation.Printable(current.Text,800)) && Creation.Printable(prior.Text,800);
        void Update()
        {
            if(pick.SelectedIndex<0) { use.IsVisible=false; return; }
            var prior=versions[pick.SelectedIndex+1];
            before.Text=Content(prior.Text);
            credit.Text=Credit(prior);
            use.IsVisible=CanStage(prior);
        }
        pick.SelectionChanged+=(_,_)=>Update();
        Update();
        use.Click+=async (_,_)=>{
            if(!_host.InForeground || !ReferenceEquals(_snapshot,data) || !use.IsEffectivelyVisible || pick.SelectedIndex<0) return;
            var prior=versions[pick.SelectedIndex+1];
            if(!CanStage(prior)) return;
            _editing=new(Guid.NewGuid(),data.Controls!.Revision,OrgOp.EditMission,mission.Id,Instructions:prior.Text);
            await NavigateAsync();
        };
    }
}
