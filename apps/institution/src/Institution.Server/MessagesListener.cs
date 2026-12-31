using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Institution.Server;

internal static class MessagesListener
{
    internal static void Configure(WebApplicationBuilder builder, string socket)
    {
        // Isolated Messages has no host-configured endpoints, including on reload.
        builder.Configuration.Sources.Clear();
        builder.WebHost.ConfigureKestrel(server => server.ListenUnixSocket(socket));
    }
}
