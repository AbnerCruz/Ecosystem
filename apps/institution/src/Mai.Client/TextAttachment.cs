using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static Mai.Client.Elements;

namespace Mai.Client;

// Local undo metadata only. The wire payload remains ordinary editable text.
internal sealed record TextInsertion(string Name,int Start,int End)
{
    internal TextInsertion? AfterEdit(string prior,string next)
    {
        if(next.AsSpan().StartsWith(prior.AsSpan(0,End))) return this;
        // A prefix edit can shift the entire block, including its separator.
        if(Start==0 || !next.AsSpan().EndsWith(prior.AsSpan(Start))) return null;
        int shift=next.Length-prior.Length;
        return Start+shift>0 ? this with {Start=Start+shift,End=End+shift} : null;
    }

    internal bool Matches(string text)=>Name is {Length:>0 and <=120} && Start>=0 && Start<End && End<=text.Length &&
        text.AsSpan(Start,End-Start).StartsWith((Start==0 ? "" : "\n\n")+Name+"\n",StringComparison.Ordinal);
}

internal sealed record TextAttachment(string Name, string Body,PdfPart? File=null)
{
    internal const int ByteLimit=64*1024;
    private static readonly UTF8Encoding Utf8=new(false,true);

    internal static async Task<TextAttachment> ReadAsync(string name,Stream stream,CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length>120 ||
            name.Any(c=>char.IsControl(c) || c is '/' or '\\' or ':' or '\u2028' or '\u2029' ||
                char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format) ||
            !(name.EndsWith(".txt",StringComparison.OrdinalIgnoreCase) ||
              name.EndsWith(".md",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException();
        // Android content providers need not provide Length, Seek or a path.
        var buffer=new byte[ByteLimit+1];
        int used=0;
        while (used<buffer.Length)
        {
            int read=await stream.ReadAsync(buffer.AsMemory(used),token);
            if (read==0) break;
            used+=read;
        }
        token.ThrowIfCancellationRequested();
        if (used>ByteLimit) throw new InvalidDataException();
        var body=Utf8.GetString(buffer,0,used).TrimStart('\uFEFF');
        if (string.IsNullOrWhiteSpace(body) || body.Any(c=>char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            throw new InvalidDataException();
        return new(name,body);
    }

    internal static async Task<TextAttachment?> PickAsync(IStorageProvider storage,CancellationToken token,bool pdf)
    {
        var types=new List<FilePickerFileType> {new("Texto ou Markdown") {
            Patterns=["*.txt","*.md"],MimeTypes=["text/plain","text/markdown","text/x-markdown"] }};
        if (pdf) types.Add(new("Imagem PNG"){ Patterns=["*.png"],MimeTypes=["image/png"] });
        if (pdf) types.Add(new("PDF"){ Patterns=["*.pdf"],MimeTypes=["application/pdf"] });
        var selection=await storage.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title="Escolher documento",AllowMultiple=false,FileTypeFilter=types});
        try
        {
            token.ThrowIfCancellationRequested();
            if (selection.Count!=1) return null;
            var file=selection[0];
            await using var input=await file.OpenReadAsync();
            if (pdf && (PdfPart.Kind(file.Name)=="PNG" || file.Name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)))
            {
                var part=await PdfPart.LoadAsync(file.Name,input,token);
                return new(file.Name,$"{PdfPart.Kind(part.Name)} · {(part.Bytes.Length+1023)/1024} KB",part);
            }
            return await ReadAsync(file.Name,input,token);
        }
        finally { foreach(var file in selection) file.Dispose(); }
    }
}

public sealed partial class MainView
{
    internal Func<CancellationToken,Task<TextAttachment?>>? SelectText { get; init; }
}

internal sealed partial class ThreadView
{
    private readonly Button _attach=Icon("Attach","Anexar texto ou Markdown",
        "M16 7 L8 15 A2.1 2.1 0 0 0 11 18 L20 9 A4.2 4.2 0 0 0 14 3 L4 13 A6 6 0 0 0 13 22 L21 14");
    private readonly Grid _preview=new() { Background=Brushes.White,IsVisible=false };
    private bool _choosing;

    private readonly TextBlock _textTitle=Label("",14,Accent,true);
    private Grid TextBar()
    {
        var remove=ActionButton("RemoveText","Remover texto");
        remove.Padding=new(6,4);
        remove.Click+=(_,_)=>{
            if (!_ready || _disposed || _sending || _confirmedUnsaved || _state.Pending!=null ||
                _state.Insertion is not {} part || !part.Matches(_state.Draft)) return;
            _state.Insertion=null;
            _draft.Text=_state.Draft.Remove(part.Start,part.End-part.Start);
            _draft.CaretIndex=part.Start;
            Flush();
            ControlsState();
        };
        return ComposerChip(DocumentIcon,_textTitle,remove);
    }

    private void UpdateAttach()
    {
        _attach.IsVisible=CanPickFile || HasPersonalMissions;
        var label=HasPersonalMissions ? "Adicionar ao rascunho" : CanAttachPdf ? "Anexar texto, Markdown, PNG ou PDF" : "Anexar texto ou Markdown";
        AutomationProperties.SetName(_attach,label);
        ToolTip.SetTip(_attach,label);
        _attach.IsEnabled=_state.Pdf==null && _ready && !_sending && !_choosing && !_confirmedUnsaved && _state.Pending==null;
    }

    private void ClosePreview()
    {
        _preview.IsVisible=false;
        _preview.Children.Clear();
        _shownLink=null;
        _photo?.Dispose();
        _photo=null;
        _chat.IsVisible=true;
    }

    private async Task PickTextAsync()
    {
        if (!_attach.IsEnabled || _disposed || !Flush()) return;
        var token=_close.Token;
        _choosing=true;
        UpdateAttach();
        try
        {
            var data=await (_host.SelectText!=null ? _host.SelectText(token) :
                TextAttachment.PickAsync(TopLevel.GetTopLevel(this)!.StorageProvider,token,CanAttachPdf));
            token.ThrowIfCancellationRequested();
            if (data==null || !_chat.IsVisible || _find.IsVisible || _sending ||
                _state.Pending!=null || _confirmedUnsaved) return;
            var stale=false;
            var recipients=_destination;
            try { recipients=await ReadAudienceAsync(token); }
            catch(Exception ex) when(!MainView.Denied(ex) && ex is HttpRequestException or OperationCanceledException)
            { stale=true; }
            token.ThrowIfCancellationRequested();
            if (!_chat.IsVisible || _find.IsVisible || _sending || _state.Pending!=null || _confirmedUnsaved) return;
            var draft=_state.Draft;
            if (data.File!=null && (!CanAttachPdf || !data.File.Valid())) return;
            if(data.File is {} chosen)
            {
                FileAudience scope;
                try { scope=await _host.Files!.AudienceAsync(_inbox.BoundAccount,_room,token); }
                catch(Exception ex) when(ex is not (OutOfMemoryException or OperationCanceledException))
                {
                    // Attachment authority can end while the chat session remains valid.
                    if(!_disposed) Notice("Não foi possível conferir quem pode receber este arquivo.");
                    return;
                }
                token.ThrowIfCancellationRequested();
                if(!_host.InForeground || !_chat.IsVisible || _sending || _state.Draft!=draft || _state.Pending!=null) return;
                recipients=recipients with { Participants=scope.Labels };
                data=data with { File=chosen with { Revision=scope.Revision } };
            }
            var candidate=data.File!=null ? draft : (draft.Length==0 ? "" : draft+"\n\n")+data.Name+"\n"+data.Body;
            if (!_state.FitsWith(candidate))
            {
                Notice("O texto e o rascunho juntos excedem o limite.");
                return;
            }
            var back=Icon("DiscardText","Voltar sem anexar",BackPath);
            back.Click+=(_,_)=>ClosePreview();
            var top=Row("Auto,*",back,Label(data.File==null ? data.Name : "Anexar documento",17,bold:true));
            top.Margin=new(6,10);
            var body=new SelectableTextBlock {Name="PreviewText",Text=data.Body,FontSize=16,Foreground=Ink,
                TextWrapping=TextWrapping.Wrap,Margin=new(18,10)};
            var insert=ActionButton("InsertText",data.File==null ? "Adicionar como texto" : "Anexar "+PdfPart.Kind(data.File.Name),true);
            insert.HorizontalAlignment=HorizontalAlignment.Stretch;
            insert.Click+=(_,_)=>{
                if (_disposed || !_preview.IsVisible || _state.Pending!=null || _sending ||
                    _state.Draft!=draft || !_state.FitsWith(candidate)) return;
                if (data.File!=null && !CanAttachPdf) return;
                ClosePreview();
                IncludeAudience(data.File==null?recipients:_destination);
                _state.Pdf=data.File;
                _draft.Text=candidate;
                if(data.File==null && _state.Draft==candidate)
                    _state.Insertion=new(data.Name,draft.Length,candidate.Length);
                _draft.CaretIndex=candidate.Length;
                Flush();
                ControlsState();
                _draft.Focus();
            };
            if (data.File is {} pdf)
            {
                var card=new StackPanel { Spacing=10,Margin=new(16,4,16,22),
                    Children={PdfCard(pdf.Name,pdf.Bytes.Length),Label("Conversa",14,Muted),
                              Destination(recipients,stale),insert} };
                if(PdfPart.Kind(pdf.Name)=="PNG") card.Children.Insert(0,Picture(pdf));
                card.MaxWidth=460;
                card.VerticalAlignment=VerticalAlignment.Center;
                _preview.Children.Add(Column("Auto,*",top,new ScrollViewer {Content=card}));
            }
            else
            {
                insert.Margin=new(16,6,16,12);
                var audience=Destination(recipients,stale);
                audience.Margin=new(16,4,16,12);
                var page=new StackPanel {Children={audience,new Border {Height=1,Background=Hair},body}};
                _preview.Children.Add(Column("Auto,*,Auto",top,new ScrollViewer {Content=page},insert));
            }
            _chat.IsVisible=false;
            _preview.IsVisible=true;
            back.Focus();
        }
        catch(OperationCanceledException) { }
        catch(RoomUnavailable) { await _host.LeaveDeniedRoomAsync(this,_room); }
        catch(Exception ex) when(MainView.Denied(ex))
        {
            if (!_disposed) await _host.ExitAsync(false);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if (!_disposed) Notice(CanAttachPdf ? "Escolha TXT ou MD de até 64 KB, ou PNG e PDF de até 512 KiB." : "Escolha um TXT ou MD em UTF-8 de até 64 KB.");
        }
        finally { _choosing=false; if (!_disposed) UpdateAttach(); }
    }
}
