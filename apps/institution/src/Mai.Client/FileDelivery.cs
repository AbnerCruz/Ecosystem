using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static Mai.Client.Elements;

namespace Mai.Client;

// Files are opaque. Never invoke a viewer, follow links, or turn a text marker
// into a download. Selection and export require the platform's file picker.
internal sealed record PdfPart(string Name,byte[] Bytes,string Hash)
{
    internal const int Limit=512*1024;
    internal bool Valid()=>Bytes is {Length:>8 and <=Limit} && Name!=null && Creation.Printable(Name,110) &&
        Name.IndexOfAny(['/','\\',':'])<0 && Name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase) &&
        Bytes.AsSpan().StartsWith("%PDF-"u8) && Bytes.AsSpan().IndexOf("%%EOF"u8)>=0 &&
        Hash==Convert.ToHexStringLower(SHA256.HashData(Bytes));
    internal static async Task<PdfPart> LoadAsync(string name,Stream input,CancellationToken ct)
    {
        byte[] chunk=new byte[Limit+1];
        var n=await input.ReadAtLeastAsync(chunk,chunk.Length,false,ct);
        var bytes=chunk[..n];
        var part=new PdfPart(name,bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)));
        if(!part.Valid()) throw new InvalidDataException();
        return part;
    }
}

internal sealed record FileLink(string Room,string Message,string Sender,string Name,string Hash,int Length);
internal interface IConversationFiles
{
    bool Supports(MessagesBinding binding,string room);
    Task<JsonNode> SendAsync(MessagesBinding binding,string room,string body,PdfPart pdf,string key,CancellationToken ct);
    Task<FileLink[]> ListAsync(MessagesBinding binding,string room,string[] messageIds,CancellationToken ct);
    Task<PdfPart> ReadAsync(MessagesBinding binding,FileLink link,CancellationToken ct);
}

public sealed partial class MainView
{
    internal IConversationFiles? Files {get;init;}
    internal Func<Task<Stream?>>? SaveTarget {get;init;}
}

internal sealed partial class ThreadView
{
    private MessagesInbox.Entry _destination;
    private const string DocumentIcon="M6 3 H14 L19 8 V21 H6 Z M14 3 V8 H19 M9 12 H16 M9 16 H14";
    private static Border PdfCard(string name,int size)
    {
        var doc=Glyph(DocumentIcon,Accent,25);
        return new Border {Name="PdfCard",CornerRadius=new(14),Background=Surface,Padding=new(12),
            Child=Row("Auto,*",doc,new StackPanel {Spacing=4,Children={
                Label(name,16,bold:true,wrap:true),Label($"PDF · {(size+1023)/1024} KB",14,Muted)}})};
    }
    private bool CanAttachPdf=>_host.Files?.Supports(_inbox.BoundAccount,_room)==true;
    private readonly TextBlock _pdfTitle=Label("",14,Accent,true);
    private readonly Grid _attachmentBar,_pdfChip,_textChip;
    private Dictionary<string,FileLink> _links=new();

    private void ReviewAttempt(Outgoing attempt,PdfPart? pdf)
    {
        if (!_chat.IsVisible || _sending || _disposed) return;
        var back=Icon("BackPdfAttempt","Voltar sem alterar",BackPath);
        back.Click+=(_,_)=>ClosePreview();
        var head=Row("Auto,*",back,Label("Envio sem confirmação",19,bold:true));
        head.Margin=new(6,10);
        var panel=new StackPanel {Margin=new(18,8),Spacing=16,Children={
            Label(_destination.Title,17,bold:true,wrap:true),
            pdf==null ? Label("A mensagem pode ter chegado. Confira a conversa.",16,wrap:true) :
            Label("O PDF pode ter chegado. Confira a conversa.",16,wrap:true)}};
        if (pdf!=null) panel.Children.Insert(1,PdfCard(pdf.Name,pdf.Bytes.Length));
        bool Current()=>_ready && !_disposed && !_sending && _host.InForeground && !_inbox.Ended.IsCancellationRequested &&
            _preview.IsVisible && panel.IsEffectivelyVisible && ReferenceEquals(_state.Pending,attempt) && ReferenceEquals(_state.Pdf,pdf);
        if ((pdf==null || CanAttachPdf) && _state.Quote==null)
        {
            var retry=ActionButton(pdf==null ? "RetryText" : "RetryPdf","Tentar novamente",true);
            retry.Click+=async (_,_)=>{
                if (!Current()) return;
                ClosePreview();
                if (pdf==null || CanAttachPdf) await UpdateAsync(send:true,retryAttempt:attempt);
                else ReviewAttempt(attempt,pdf);
            };
            panel.Children.Add(retry);
        }
        else panel.Children.Add(Label("Nova tentativa indisponível.",16,Muted,wrap:true));
        panel.Children.Add(Label(pdf==null ?
            "Encerrar mantém o texto para editar. Um novo envio pode duplicar a mensagem." :
            "Encerrar retira o PDF do rascunho e mantém o texto. Não desfaz uma entrega.",15,Muted,wrap:true));
        var end=pdf==null ? ActionButton("EndTextAttempt","Encerrar e manter texto") :
            ActionButton("EndPdfAttempt","Encerrar e retirar PDF");
        end.Click+=(_,_)=>{
            if (!Current()) return;
            ClosePreview();
            var audience=_state.Audience;
            _state.Pending=null;
            _state.Pdf=null;
            if (!Flush())
            {
                _state.Pending=attempt;
                _state.Pdf=pdf;
                _state.Audience=audience;
            }
            else Notice("Tentativa encerrada neste aparelho.");
            ControlsState();
        };
        panel.Children.Add(end);
        _preview.Children.Add(Column("Auto,*",head,new ScrollViewer {Content=panel}));
        _chat.IsVisible=false;
        _preview.IsVisible=true;
        back.Focus();
    }

    private readonly Button _removePdf=Icon("RemovePdf","Remover PDF",Close);
    private Grid PdfBar()
    {
        _removePdf.Click+=(_,_)=>{
            if (_state.Pending!=null || _sending) return;
            _state.Pdf=null;
            Flush();
            ControlsState();
        };
        return ComposerChip(DocumentIcon,_pdfTitle,_removePdf);
    }

    private void ShowAttachment()
    {
        _removePdf.IsVisible=_state.Pending==null;
        _pdfChip.IsVisible=_state.Pdf!=null;
        _textChip.IsVisible=_state.Pdf==null && _state.Insertion!=null && _state.Pending==null;
        _textTitle.Text=_state.Insertion?.Name;
        _attachmentBar.IsVisible=_pdfChip.IsVisible || _textChip.IsVisible;
        _attachmentBar.IsEnabled=_state.Pending==null && !_sending;
        _pdfTitle.Text=_state.Pdf?.Name;
        if (_state.Pdf!=null && _state.Pending==null && !CanAttachPdf)
        {
            _send.IsEnabled=_resend.IsEnabled=false;
            Notice("Envio de PDF indisponível.");
        }
    }

    private async Task<bool> RefreshLinksAsync(CancellationToken ct)
    {
        var next=await ReadLinksAsync(_lines,ct);
        if(next.Count==_links.Count && next.All(p=>_links.GetValueOrDefault(p.Key)==p.Value)) return false;
        _links=next;
        return true;
    }

    private async Task<Dictionary<string,FileLink>> ReadLinksAsync(IReadOnlyCollection<Line> lines,CancellationToken ct)
    {
        var next=new Dictionary<string,FileLink>();
        if (CanAttachPdf && lines.Count>0)
        {
            var rows=lines.Where(l=>!l.Agent).ToDictionary(l=>l.Id);
            try
            {
                foreach(var batch in rows.Keys.Chunk(100))
                {
                    var links=await _host.Files!.ListAsync(_inbox.BoundAccount,_room,batch,ct);
                    foreach(var file in links)
                        if(file.Room!=_room || !batch.Contains(file.Message) || rows[file.Message].Sender!=file.Sender ||
                            file.Length is <=0 or >PdfPart.Limit || !Creation.Printable(file.Name,110) ||
                            !file.Name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase) ||
                            file.Name.IndexOfAny(['/','\\',':'])>=0 || !next.TryAdd(file.Message,file))
                            throw new InvalidDataException();
                }
            }
            catch(Exception ex) when(ex is not OutOfMemoryException && !ct.IsCancellationRequested) { next.Clear(); }
        }
        ct.ThrowIfCancellationRequested();
        return next;
    }

    private Button ExportButton(FileLink link)
    {
        var save=ActionButton("SavePdf","Salvar PDF");
        void Download()
        {
            save.Content=Row("Auto,Auto",Glyph("M12 3 V15 M6 10 L12 16 L18 10 M4 17 V21 H20 V17",Accent,16),
                Label("Salvar PDF",14,Accent,true));
            AutomationProperties.SetName(save,"Salvar "+link.Name);
        }
        Download();
        AutomationProperties.SetLiveSetting(save,AutomationLiveSetting.Polite);
        save.Padding=new(2,4);
        save.Click+=async (_,_)=>{
            if (_disposed || !CanAttachPdf || _links.GetValueOrDefault(link.Message)!=link) return;
            var token=_close.Token;
            save.IsEnabled=false;
            Download();
            try
            {
                using var file=_host.SaveTarget==null ? await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(
                    new FilePickerSaveOptions {Title="Salvar PDF",SuggestedFileName=link.Name,ShowOverwritePrompt=true}) : null;
                if (file==null && _host.SaveTarget==null) return;
                token.ThrowIfCancellationRequested();
                var content=await _host.Files!.ReadAsync(_inbox.BoundAccount,link,token);
                if (!content.Valid() || content.Name!=link.Name || content.Hash!=link.Hash ||
                    content.Bytes.Length!=link.Length || _links.GetValueOrDefault(link.Message)!=link)
                    throw new InvalidDataException();
                token.ThrowIfCancellationRequested();
                await using (var output=file!=null ? await file.OpenWriteAsync() : await _host.SaveTarget!())
                {
                    if(output==null) return;
                    token.ThrowIfCancellationRequested();
                    if(output.CanSeek) output.SetLength(0);
                    await output.WriteAsync(content.Bytes,token);
                    await output.FlushAsync(token);
                }
                save.Content="PDF salvo";
                AutomationProperties.SetName(save,link.Name+" salvo. Salvar outra cópia.");
            }
            catch(Exception ex) when(ex is not OutOfMemoryException)
            {
                if (!_disposed) Notice("Não foi possível salvar o PDF.");
            }
            finally { save.IsEnabled=true; }
        };
        return save;
    }
}
