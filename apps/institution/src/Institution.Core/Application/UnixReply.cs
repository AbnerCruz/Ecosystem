using System.Net.Sockets;
using System.Text;

namespace Institution.Core.Application;

public sealed partial class Platform
{
    // HTTP supplies the envelope only. Port zero is not a usable provider
    // address and is rejected by every TCP-bound MessageWorker policy.
    public const string UnixReplyOrigin="http://127.0.0.1:0/v1";

    private static bool RestrictedSocket(string path)
    {
        if(!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(path) || path.Any(char.IsControl) ||
           Encoding.UTF8.GetByteCount(path)>107 || Path.GetFullPath(path)!=path ||
           Path.GetFileName(path)!="mai-inference.sock") return false;
        try
        {
            const UnixFileMode other=UnixFileMode.OtherRead|UnixFileMode.OtherWrite|UnixFileMode.OtherExecute;
            var socket=new FileInfo(path);
            if(!socket.Exists || socket.LinkTarget!=null || (socket.UnixFileMode & other)!=0 ||
               socket.Directory is not {} parent || (parent.UnixFileMode & other)!=0) return false;
            for(var dir=parent;dir!=null;dir=dir.Parent)
            {
                if(dir.LinkTarget!=null || !dir.Exists) return false;
                var mode=dir.UnixFileMode;
                if((mode & (UnixFileMode.GroupWrite|UnixFileMode.OtherWrite))!=0 &&
                   (dir==parent || (mode & UnixFileMode.StickyBit)==0)) return false;
            }
            return true;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { return false; }
    }

    public void BindUnixReply(MessageWorkerProfile profile,Func<bool> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if(profile.MaxOutputTokens is <1 or >256 || profile.BaseUrl!=UnixReplyOrigin ||
           profile.UnixSocket is not {} path || !RestrictedSocket(path))
            throw new InvalidDataException("Private inference socket required");

        // The reviewed path is part of the policy, never taken from a request,
        // URL, environment variable or redirect. Do not reuse a stale connection.
        var handler=new SocketsHttpHandler
        {
            UseProxy=false,UseCookies=false,AllowAutoRedirect=false,MaxResponseDrainSize=0,
            PooledConnectionLifetime=TimeSpan.Zero,
            ConnectCallback=async (context,ct)=>{
                if(context.InitialRequestMessage.Method!=HttpMethod.Post ||
                   context.InitialRequestMessage.RequestUri?.AbsoluteUri!=UnixReplyOrigin+"/chat/completions" ||
                   !CurrentWorker()) throw new IOException("Local reply unavailable");
                var socket=new Socket(AddressFamily.Unix,SocketType.Stream,ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(path),ct);
                    if(!CurrentWorker()) throw new IOException("Local reply unavailable");
                    return new NetworkStream(socket,ownsSocket:true);
                }
                catch { socket.Dispose(); throw; }
            }
        };
        var client=new HttpClient(handler) { Timeout=TimeSpan.FromSeconds(180) };
        try
        {
            var adapter=new Runtime.ChatCompletionsAdapter(client,UnixReplyOrigin,null,false) { DirectLocal=true };
            BindReply(profile,()=>current() && RestrictedSocket(path),adapter,loopback:true,unix:true);
        }
        catch { client.Dispose(); throw; }
    }
}
