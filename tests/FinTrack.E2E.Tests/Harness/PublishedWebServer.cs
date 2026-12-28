using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>
/// Serves the published Web app as a static host does: its files, and <c>index.html</c> for a deep link. A missing file is a 404 and
/// never <c>index.html</c>, so a broken publish is seen. <c>/appsettings.json</c> is answered with the suite's Api instead of the file.
/// </summary>
internal sealed class PublishedWebServer : IAsyncDisposable
{
    private readonly WebApplication server;

    private PublishedWebServer(WebApplication server, Uri address)
    {
        this.server = server;
        Address = address;
    }

    /// <summary>The app's address, ending with a slash.</summary>
    public Uri Address { get; }

    /// <summary>Starts the server on <paramref name="webRoot"/>, the published <c>wwwroot</c>.</summary>
    /// <param name="webRoot">The published <c>wwwroot</c>.</param>
    /// <param name="apiBaseUrl">The Web app's <c>Api:BaseUrl</c>, ending with a slash.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    public static async Task<PublishedWebServer> StartAsync(string webRoot, Uri apiBaseUrl, CancellationToken cancellationToken)
    {
        var (server, address) = await LoopbackServer.StartAsync(app => Configure(app, webRoot, apiBaseUrl), cancellationToken);
        return new PublishedWebServer(server, address);
    }

    public ValueTask DisposeAsync() => server.DisposeAsync();

    private static void Configure(WebApplication app, string webRoot, Uri apiBaseUrl)
    {
        var settings = new { Api = new { BaseUrl = apiBaseUrl.ToString() } };
        app.Use((context, next) => context.Request.Path == "/appsettings.json"
            ? context.Response.WriteAsJsonAsync(settings, JsonSerializerOptions.Default, context.RequestAborted)
            : next(context));

        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".dat"] = "application/octet-stream"; // culture data
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(webRoot), ContentTypeProvider = types });

        var index = Path.Combine(webRoot, "index.html");
        app.Run(context =>
        {
            if (Path.HasExtension(context.Request.Path.Value) || !(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            return context.Response.SendFileAsync(index, context.RequestAborted);
        });
    }
}
