using System.Text;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using static Mai.Client.Elements;

namespace Mai.Client;

internal sealed partial class DraftBook
{
    // One personal source per room and mission. Never part of a message, submission or plan export.
    private Dictionary<string,Dictionary<string,TextAttachment>> _missionFiles=new();
    internal TextAttachment? MissionFile(string room,string mission)=>
        _listed.Contains(room)?_missionFiles.GetValueOrDefault(room)?.GetValueOrDefault(mission):null;

    internal bool SetMissionFile(string room,string mission,TextAttachment? file)
    {
        if(_items==null || !_listed.Contains(room) || file?.File!=null) return false;
        var prior=_missionFiles;
        var files=new Dictionary<string,TextAttachment>(prior.GetValueOrDefault(room)??[]);
        if(file==null) files.Remove(mission);
        else files[mission]=file;
        _missionFiles=new(prior);
        if(files.Count==0) _missionFiles.Remove(room);
        else _missionFiles[room]=files;
        try
        {
            if(file!=null && JsonSerializer.SerializeToUtf8Bytes(_missionFiles).Length>384*1024)
                throw new IOException();
            Write(_items,Bookmarks,_positions,_pins);
            return true;
        }
        catch(Exception e) when(e is not OutOfMemoryException) { _missionFiles=prior; return false; }
    }
}

internal sealed partial class ThreadView
{
    private bool _missionPicker;
    private void MissionFile(StackPanel body,OrgView data,string id,StackPanel? slot=null)
    {
        var storage=TopLevel.GetTopLevel(this)?.StorageProvider;
        var book=_inbox.Drafts;
        var file=book.MissionFile(_room,id);
        if(file==null && _host.SelectText==null && storage?.CanOpen!=true) return;
        var panel=slot??new StackPanel{Spacing=8};
        if(slot==null) body.Children.Add(panel);
        var open=ActionButton("MissionFile",file==null?"Anexar texto pessoal":"Abrir · "+file.Name);
        if(file!=null) open.Content=Label("Abrir · "+file.Name,15,Accent,true,true);
        open.HorizontalAlignment=HorizontalAlignment.Stretch;
        panel.Children.Add(open);
        var note=Label("Só nesta missão, neste aparelho. Nada é enviado.",14,Muted,wrap:true);
        AutomationProperties.SetLiveSetting(note,AutomationLiveSetting.Polite);
        panel.Children.Add(note);
        var token=_close.Token;
        bool Current()=>!_disposed && _host.InForeground && ReferenceEquals(_snapshot,data) &&
            open.IsEffectivelyVisible && _path.TryPeek(out var current) && current==id &&
            SupportsManagement() && book.MissionFile(_room,id)==file;

        async Task<bool> Recheck()
        {
            await AfterPicker();
            await _reading;
            // Reuse the board's full access check. A revoked or changed snapshot
            // discards the picker result and hides the previous mission.
            if(!ReferenceEquals(_snapshot,data) || _disposed || _orgSave!=null) return false;
            if(_review!=null)
            {
                note.Text="Aguarde a atualização e tente novamente.";
                return false;
            }
            await ReviewOrganizationAsync();
            return Current();
        }

        void Change(TextAttachment? next)
        {
            if(!Current()) return;
            if(!book.SetMissionFile(_room,id,next))
            {
                note.Text="Não foi possível alterar o anexo. Confira o espaço no aparelho.";
                return;
            }
            panel.Children.Clear();
            MissionFile(body,data,id,panel);
        }

        async Task Pick(Button button,bool save)
        {
            if(_missionPicker || !Current()) return;
            _missionPicker=true;
            button.IsEnabled=false;
            try
            {
                if(!save)
                {
                    var selected=await (_host.SelectText?.Invoke(token) ?? TextAttachment.PickAsync(storage!,token,false));
                    if(!await Recheck() || selected==null) return;
                    if(selected.File!=null) throw new InvalidDataException();
                    Change(selected);
                    return;
                }
                using var chosen=_host.SaveTarget==null?await storage!.SaveFilePickerAsync(new FilePickerSaveOptions{
                    Title="Escolher destino da cópia",SuggestedFileName=file!.Name,ShowOverwritePrompt=true}):null;
                if(_host.SaveTarget==null && (!await Recheck() || chosen==null)) return;
                await using(var output=chosen!=null?await chosen.OpenWriteAsync():await _host.SaveTarget!())
                {
                    if(_host.SaveTarget!=null && !await Recheck()) return;
                    if(output==null || !Current()) return;
                    if(output.CanSeek) output.SetLength(0);
                    await output.WriteAsync(Encoding.UTF8.GetBytes(file!.Body),token);
                    await output.FlushAsync(token);
                }
                if(Current()) note.Text="Cópia salva no destino escolhido.";
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {
                note.Text=save?"Não foi possível confirmar a cópia.":"Confira o acesso e escolha TXT ou Markdown de até 64 KB.";
            }
            finally { button.IsEnabled=true; _missionPicker=false; }
        }

        if(file==null)
        {
            open.Click+=async (_,_)=>await Pick(open,false);
            return;
        }
        var preview=new StackPanel{Spacing=8,IsVisible=false};
        panel.Children.Add(preview);
        open.Click+=(_,_)=>{
            preview.IsVisible=!preview.IsVisible;
            var title=(preview.IsVisible?"Fechar · ":"Abrir · ")+file.Name;
            open.Content=Label(title,15,Accent,true,true);
            AutomationProperties.SetName(open,title);
        };
        preview.Children.Add(new ScrollViewer{MaxHeight=210,Content=Label(file.Body,15,wrap:true)});
        if(storage?.CanSave==true || _host.SaveTarget!=null)
        {
            var save=ActionButton("MissionFileSave","Salvar cópia em…");
            save.Click+=async (_,_)=>await Pick(save,true);
            preview.Children.Add(Label("A cópia em texto fica fora da Mai.",14,Muted,wrap:true));
            preview.Children.Add(save);
        }
        var remove=ActionButton("MissionFileRemove","Remover anexo");
        var confirm=ActionButton("MissionFileConfirm","Confirmar remoção");
        confirm.IsVisible=false;
        remove.Click+=(_,_)=>confirm.IsVisible=!confirm.IsVisible;
        confirm.Click+=(_,_)=>{ if(!_missionPicker) Change(null); };
        preview.Children.Add(remove);
        preview.Children.Add(confirm);
    }
}
