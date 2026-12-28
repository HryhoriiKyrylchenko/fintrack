using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>A small Kestrel server on a free port of this machine. It reads no settings, so nothing can move it to another address.</summary>
internal static class LoopbackServer
{
    /// <summary>Starts a server with the pipeline of <paramref name="configure"/>.</summary>
    public static async Task<(WebApplication Server, Uri Address)> StartAsync(Action<WebApplication> configure, CancellationToken cancellationToken)
    {
        var port = SuitePorts.Free();
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port, listen => listen.Protocols = HttpProtocols.Http1));
        var server = builder.Build();
        try
        {
            configure(server);
            await server.StartAsync(cancellationToken);
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }

        return (server, new Uri($"http://127.0.0.1:{port}/"));
    }
}
