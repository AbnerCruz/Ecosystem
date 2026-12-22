using System.Net.Sockets;

namespace Ecosystem.Sync.Server;

/// <summary>A single listening Unix socket from the service manager. Never bind a TCP fallback.</summary>
internal static class NumaServiceSocket
{
    public const int Descriptor = 3;

    public static void Validate(string url)
    {
        if (!OperatingSystem.IsLinux() || !url.StartsWith("unix:/", StringComparison.Ordinal) ||
            url.Length > 112 || Path.GetFullPath(url[5..]) != url[5..] || !url.EndsWith(".sock", StringComparison.Ordinal) ||
            url[5..].Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('/' or '-' or '.' or '_')))
            throw new ArgumentException("Expected one absolute Linux service socket.");
    }

    public static void RequireListener(string url)
    {
        Validate(url);
        if (Environment.UserName == "root" || Environment.GetEnvironmentVariable("LISTEN_FDS") != "1" ||
            Environment.GetEnvironmentVariable("LISTEN_PID") != Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            throw new InvalidOperationException("Single inherited socket and unprivileged service account required.");
        using var socket = new Socket(new SafeSocketHandle(Descriptor, ownsHandle: false));
        if (socket.AddressFamily != AddressFamily.Unix || socket.SocketType != SocketType.Stream ||
            socket.LocalEndPoint is not UnixDomainSocketEndPoint endpoint || endpoint.ToString() != url[5..] ||
            socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.AcceptConnection) is not 1)
            throw new InvalidOperationException("Unexpected listener.");
    }
}
