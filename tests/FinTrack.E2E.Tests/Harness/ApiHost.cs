using System.Globalization;
using System.Net;
using System.Text.Json;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>The published Api on the run's database: starts it in Core Tools, proves where it writes, and stops it.</summary>
/// <param name="folder">The published Api folder, checked by <see cref="PublishedApp"/>.</param>
/// <param name="port">The port, the same for every start: the Web app knows only this one.</param>
/// <param name="origin">The Web app's origin, for CORS.</param>
/// <param name="database">The run's database.</param>
/// <param name="rates">The rate stub.</param>
/// <param name="logFile">Where the Api's output goes.</param>
internal sealed class ApiHost(string folder, int port, string origin, SuiteDatabase database, Uri rates, string logFile) : IAsyncDisposable
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(2);

    private readonly HttpClient http = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/api/v1/"), Timeout = TimeSpan.FromSeconds(60) };
    private SuiteProcess? process;

    /// <summary>The Web app's <c>Api:BaseUrl</c>.</summary>
    public Uri BaseUrl { get; } = new($"http://127.0.0.1:{port}/api/");

    /// <summary>A client on <c>/api/v1/</c>.</summary>
    public HttpClient Http => http;

    /// <summary>The owner of everything the run writes: a new one each time.</summary>
    public Guid OwnerId { get; } = Guid.NewGuid();

    /// <summary>The process ID of Core Tools, or null while the Api is stopped.</summary>
    public int? ProcessId => process?.Id;

    /// <summary>Starts the Api, says so with <paramref name="started"/>, and waits until it is healthy.</summary>
    public async Task StartAsync(RateSource source, Action started, CancellationToken cancellationToken)
    {
        if (process is not null)
        {
            throw new InvalidOperationException("The Api runs already.");
        }

        _ = SuiteDatabase.VerifiedName(database.Name);
        process = SuiteProcess.Start(
            "func",
            ["start", "--no-build", "--port", port.ToString(CultureInfo.InvariantCulture), "--cors", origin],
            folder,
            logFile,
            environment => ApiEnvironment.Apply(environment, database, OwnerId, rates, source));
        started();
        await process.WaitUntilAsync(IsHealthyAsync, StartTimeout, cancellationToken);
    }

    /// <summary>
    /// Proves, before anything is written, that the Api is on the run's database: its new owner has no settings, and the first request
    /// made the collections there. Otherwise it is on another database, and nothing may be written.
    /// </summary>
    public async Task ProveDatabaseAsync(CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync("settings", cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!IsSettingsNotFound(response.StatusCode, body))
        {
            throw new InvalidOperationException($"GET /api/v1/settings on a new database answered {(int)response.StatusCode}, not 404 settings.not_found. The suite wrote no data, but if the Api is on another database, it may have created its collections and indexes there.");
        }

        if (!await database.HasCollectionsAsync(cancellationToken))
        {
            throw new InvalidOperationException($"The Api answers, but {database.Name} has no collections: it is on another database. The suite wrote no data, but the Api may have created its collections and indexes in the other database.");
        }
    }

    /// <summary>Whether an answer is exactly 404 <c>settings.not_found</c>.</summary>
    internal static bool IsSettingsNotFound(HttpStatusCode status, string body)
    {
        if (status != HttpStatusCode.NotFound)
        {
            return false;
        }

        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String
                && code.GetString() == "settings.not_found";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Stops the Api. When that fails, <see cref="ProcessId"/> stays set and the database must not be dropped.</summary>
    public async Task StopAsync()
    {
        if (process is null)
        {
            return;
        }

        await process.DisposeAsync();
        process = null;
    }

    public async ValueTask DisposeAsync()
    {
        http.Dispose();
        await StopAsync();
    }

    private async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await http.GetAsync("health", limit.Token);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
