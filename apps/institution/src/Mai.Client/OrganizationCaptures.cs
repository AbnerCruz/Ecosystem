using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using static Mai.Client.Elements;

namespace Mai.Client;

internal static class CaptureFile
{
    internal const int Limit=4*1024*1024;
    internal static string Extension(byte[] data)
    {
        if(data.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})) return "png";
        if(data.AsSpan().StartsWith(new byte[]{255,216,255})) return "jpg";
        throw new InvalidDataException();
    }
    internal static string Hash(byte[] data)
    {
        if(data.Length>Limit) throw new InvalidDataException();
        Extension(data);
        return Convert.ToHexString(SHA256.HashData(data));
    }

    internal static async Task<byte[]> Read(Stream input,int limit,CancellationToken ct)
    {
        var buffer=new byte[65536];
        using var output=new MemoryStream();
        int n;
        while((n=await input.ReadAsync(buffer,ct))!=0)
        {
            if(output.Length+n>limit) throw new InvalidDataException();
            output.Write(buffer,0,n);
        }
        return output.ToArray();
    }
}

public sealed partial class MainView
{
    internal Func<bool,Task<Stream?>>? SelectReviewFile {get;init;}
}

internal sealed partial class ThreadView
{
    private async Task<byte[]?> OpenReviewFile(bool archive)
    {
        var token=_close.Token;
        int limit=archive?9*CaptureFile.Limit:CaptureFile.Limit;
        if(_host.SelectReviewFile is {} select)
        {
            await using var stream=await select(archive);
            return stream==null?null:await CaptureFile.Read(stream,limit,token);
        }
        var filter=archive?new FilePickerFileType("Composição Mai"){Patterns=["*.zip"],MimeTypes=["application/zip"]}:
            new FilePickerFileType("PNG ou JPEG"){Patterns=["*.png","*.jpg","*.jpeg"],MimeTypes=["image/png","image/jpeg"]};
        var files=await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new(){
            Title=archive?"Retomar composição":"Anexar captura",AllowMultiple=false,FileTypeFilter=[filter]});
        using var file=files.SingleOrDefault();
        if(file==null) return null;
        await using var input=await file.OpenReadAsync();
        return await CaptureFile.Read(input,limit,token);
    }

    private async Task<byte[]> ImageBytes(string mission,OrgVariant variant,CancellationToken ct)
    {
        var bytes=variant.Upload??await ((IOrganizationActions)_host.Organization!).CaptureAsync(
            _inbox.BoundAccount,_room,mission,variant.Capture!,ct);
        if(CaptureFile.Hash(bytes)!=variant.Capture) throw new InvalidDataException();
        return bytes;
    }

    private Control Thumbnail(string mission,OrgVariant variant,double height)
    {
        var picture=new Image{Name="OrgCapture",MaxHeight=height,Stretch=Stretch.Uniform};
        AutomationProperties.SetName(picture,$"Captura de {variant.Item}, versão {variant.Round}");
        var host=new Border{Child=picture};
        CancellationTokenSource? loading=null;
        Bitmap? bitmap=null;
        host.AttachedToVisualTree+=async (_,_)=>{
            var pending=CancellationTokenSource.CreateLinkedTokenSource(_close.Token);
            loading=pending;
            try
            {
                var bytes=await ImageBytes(mission,variant,pending.Token);
                if(loading!=pending || pending.IsCancellationRequested) return;
                bitmap=Bitmap.DecodeToWidth(new MemoryStream(bytes),480);
                picture.Source=bitmap;
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {
                if(loading==pending) host.Child=Label("Captura indisponível",14,Error,wrap:true);
            }
            finally { if(loading==pending) loading=null; pending.Dispose(); }
        };
        host.DetachedFromVisualTree+=(_,_)=>{
            loading?.Cancel(); loading=null;
            picture.Source=null; bitmap?.Dispose(); bitmap=null;
        };
        return host;
    }

    private sealed record Selection(OrgVariant Variant,string Comment,string? File);
    private sealed record Composition(string Format,string Mission,long Round,string Title,bool Accepted,Selection[] Screens);

    private async Task ExportComposition(OrgMission mission,OrgDelivery delivery,OrgPick[] picks,Button button)
    {
        var snapshot=_snapshot;
        var ct=_close.Token;
        using var memory=new MemoryStream();
        var screens=new List<Selection>();
        using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true))
        {
            foreach(var pick in picks)
            {
                var v=delivery.Options!.SingleOrDefault(v=>v.Item==pick.Item && v.Round==pick.Round)
                    ??throw new OrgConflict("Escolha uma versão por item para exportar.");
                string? path=null;
                if(v.Capture!=null)
                {
                    var bytes=await ImageBytes(mission.Id,v,ct);
                    path=$"tela-{screens.Count+1}-v{v.Round}."+CaptureFile.Extension(bytes);
                    using var entry=zip.CreateEntry(path,CompressionLevel.NoCompression).Open();
                    await entry.WriteAsync(bytes,ct);
                }
                screens.Add(new(v,pick.Comment,path));
            }
            using var manifest=zip.CreateEntry("composicao.json").Open();
            JsonSerializer.Serialize(manifest,new Composition("mai-1",mission.Id,delivery.Round,mission.Title,
                mission.State=="done",screens.ToArray()),new JsonSerializerOptions{WriteIndented=true});
        }
        using var file=_host.SaveTarget==null?await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions{Title="Exportar composição",SuggestedFileName="Composicao-Mai.zip",ShowOverwritePrompt=true}):null;
        if(file==null && _host.SaveTarget==null) return;
        if(!ReferenceEquals(snapshot,_snapshot) || !button.IsEffectivelyVisible || !_host.InForeground) return;
        await using var output=file!=null?await file.OpenWriteAsync():await _host.SaveTarget!();
        if(output==null) return;
        if(output.CanSeek) output.SetLength(0);
        memory.Position=0;
        await memory.CopyToAsync(output,ct);
        await output.FlushAsync(ct);
        button.Content="Composição exportada";
    }

    private async Task<OrgPick[]?> ImportComposition(OrgDelivery delivery)
    {
        var bytes=await OpenReviewFile(true);
        if(bytes==null) return null;
        using var zip=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);
        using var input=zip.GetEntry("composicao.json")!.Open();
        var saved=JsonSerializer.Deserialize<Composition>(await CaptureFile.Read(input,131072,_close.Token));
        if(saved?.Format!="mai-1" || saved.Mission!=delivery.Mission || saved.Round<1 || saved.Round>delivery.Round ||
            !saved.Screens.Select(s=>s.Variant.Item).SequenceEqual(delivery.Latest.Select(v=>v.Item)))
            throw new OrgConflict("Escolha uma composição desta missão.");
        // A package can restore choices, never introduce variants or accept a mission.
        foreach(var s in saved.Screens)
        {
            if(s.Variant.Round>saved.Round || !delivery.Options!.Contains(s.Variant) || (s.Comment!="" && !Creation.Printable(s.Comment,200)))
                throw new InvalidDataException();
            if(s.Variant.Capture==null) continue;
            using var image=zip.GetEntry(s.File!)!.Open();
            if(CaptureFile.Hash(await CaptureFile.Read(image,CaptureFile.Limit,_close.Token))!=s.Variant.Capture)
                throw new InvalidDataException();
        }
        return saved.Screens.Zip(delivery.Latest,(s,current)=>new OrgPick(s.Variant.Item,
            current.Round>saved.Round?0:s.Variant.Round,s.Comment)).ToArray();
    }

    private Button ExportButton(OrgMission mission,OrgDelivery delivery,Func<OrgPick[]> picks)
    {
        var button=ActionButton("OrgExport","Exportar composição");
        button.HorizontalAlignment=HorizontalAlignment.Stretch;
        button.Click+=async (_,_)=>{
            button.IsEnabled=false;
            try { await ExportComposition(mission,delivery,picks(),button); }
            catch(Exception e) when(e is not OutOfMemoryException)
            { button.Content=e is OrgConflict?"Faltam escolhas":"Falha ao exportar. Tentar de novo"; }
            finally { button.IsEnabled=true; }
        };
        return button;
    }
}
