using System.Text.Json;
using FinTrack.E2E.Tests.Harness;
using Microsoft.Playwright;

namespace FinTrack.E2E.Tests;

/// <summary>
/// The whole app for one test class: rate stub, published Web app, published Api on a database of its own, and a browser. Creating it
/// starts nothing; the first test that runs does (<see cref="E2ETest"/>), so a run that skips the explicit tests starts no process.
/// </summary>
/// <remarks>
/// The safety rules (step 32b, "Safety") are kept here and in <see cref="SuiteDatabase"/>, because no hook sees what a test does: a
/// generated database name, a server on this machine, no local settings in the Api folder, a proof before the first write, and the drop
/// only after the Api has stopped.
/// </remarks>
public sealed class AppFixture : IAsyncLifetime
{
    private static readonly TimeSpan AzuriteTimeout = TimeSpan.FromSeconds(30);
    private const int AzuritePort = 10000;

    private readonly Cleanup cleanup = new();
    private Running? running;
    private bool attempted;

    /// <summary>The invented rates, with the day of the run.</summary>
    public SuiteRates Rates => App.Rates;

    /// <summary>The Web app's address.</summary>
    public Uri WebAddress => App.Web;

    /// <summary>A client on the Api's <c>/api/v1/</c>, for a test's preparation and for what it checks without the browser.</summary>
    public HttpClient Api => App.Api.Http;

    /// <summary>The folder for logs, traces and screenshots.</summary>
    internal string OutputFolder => App.Output;

    private Running App => running ?? throw new InvalidOperationException("The app was not started.");

    /// <summary>Starts nothing: xUnit makes a fixture also when all of its tests are skipped.</summary>
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    /// <summary>Starts everything, once. A start that failed is not tried again for the next test.</summary>
    public async Task EnsureStartedAsync(CancellationToken cancellationToken)
    {
        if (running is not null)
        {
            return;
        }

        if (attempted)
        {
            throw new InvalidOperationException("The app did not start; the first test of this class says why.");
        }

        attempted = true;
        await cleanup.StartAsync(() => StartAsync(cancellationToken));
    }

    /// <summary>
    /// Stops the Api and starts it again on the same database, at the same address, with rates from <paramref name="rates"/>. Nothing else
    /// can be changed. Rates that the Api stored before stay stored.
    /// </summary>
    public async Task RestartApiAsync(RateSource rates, CancellationToken cancellationToken)
    {
        await App.Api.StopAsync();
        await App.Api.StartAsync(rates, App.WriteSession, cancellationToken);
    }

    /// <summary>
    /// Stops the Api, deletes the stored reference rates dated <paramref name="first"/> through <paramref name="last"/> from the suite's
    /// own database, and starts the Api again with rates from <paramref name="rates"/>. Returns how many rate sets were deleted.
    /// </summary>
    public async Task<long> RestartApiWithoutStoredRatesAsync(DateOnly first, DateOnly last, RateSource rates, CancellationToken cancellationToken)
    {
        await App.Api.StopAsync();
        var deleted = await App.Database.DeleteStoredRatesAsync(first, last, cancellationToken);
        await App.Api.StartAsync(rates, App.WriteSession, cancellationToken);
        return deleted;
    }

    /// <summary>Opens a browser page for one test.</summary>
    internal Task<BrowserSession> OpenBrowserAsync() => BrowserSession.OpenAsync(App.Browser, App.Web);

    /// <summary>Stops everything this fixture started and drops its database.</summary>
    public async ValueTask DisposeAsync()
    {
        running = null;
        await cleanup.RunAsync();
    }

    private async Task StartAsync(CancellationToken cancellationToken)
    {
        // Everything that can refuse the run comes before the first process.
        var published = PublishedApp.FromEnvironment();
        var output = SuiteOutput.Folder();
        var database = await SuiteDatabase.CreateAsync(TimeProvider.System, cancellationToken);
        var warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        var rates = new SuiteRates(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, warsaw).DateTime));

        // The session file names what a killed run leaves behind. It is deleted last, and only when all of it is gone.
        var session = Path.Combine(output, $"{database.Name}.session.json");
        int? azuriteId = null;
        ApiHost? api = null;
        void WriteSession() => File.WriteAllText(session, JsonSerializer.Serialize(new { database = database.Name, api = api?.ProcessId, azurite = azuriteId }) + "\n");
        WriteSession();
        cleanup.Add(() => cleanup.Failed ? Task.CompletedTask : DeleteSessionAsync(session, database));

        var stub = await RateStub.StartAsync(rates, cancellationToken);
        cleanup.Add(() => stub.DisposeAsync().AsTask());

        if (!await SuitePorts.AnswersAsync(AzuritePort, cancellationToken))
        {
            var data = Directory.CreateTempSubdirectory("fintrack-e2e-azurite-").FullName;
            cleanup.Add(() => DeleteAsync(data));
            var azurite = SuiteProcess.Start("azurite", ["--silent", "--location", data], data, Path.Combine(output, $"{database.Name}.azurite.log"));
            cleanup.Add(() => azurite.DisposeAsync().AsTask());
            azuriteId = azurite.Id;
            WriteSession();
            await azurite.WaitUntilAsync(token => SuitePorts.AnswersAsync(AzuritePort, token), AzuriteTimeout, cancellationToken);
        }

        var apiPort = SuitePorts.Free();
        var web = await PublishedWebServer.StartAsync(published.WebRoot, new Uri($"http://127.0.0.1:{apiPort}/api/"), cancellationToken);
        cleanup.Add(() => web.DisposeAsync().AsTask());

        api = new ApiHost(published.ApiFolder, apiPort, web.Address.GetLeftPart(UriPartial.Authority), database, stub.Address, Path.Combine(output, $"{database.Name}.api.log"));
        cleanup.Add(() => DropAfterStopAsync(() => api.DisposeAsync().AsTask(), database));
        await api.StartAsync(RateSource.Stub, WriteSession, cancellationToken);
        await api.ProveDatabaseAsync(cancellationToken);

        using (var page = await api.Http.GetAsync(web.Address, cancellationToken))
        {
            page.EnsureSuccessStatusCode();
        }

        var playwright = await Playwright.CreateAsync();
        cleanup.Add(() =>
        {
            playwright.Dispose();
            return Task.CompletedTask;
        });
        // The installed browser: Edge on Windows, Chrome on the CI runner. Nothing is downloaded.
        var browser = await playwright.Chromium.LaunchAsync(new() { Channel = OperatingSystem.IsWindows() ? "msedge" : "chrome" });
        cleanup.Add(() => BrowserSession.WithinAsync(browser.CloseAsync(), BrowserSession.CloseLimit, "Closing the browser"));

        running = new Running(rates, web.Address, api, database, browser, output, WriteSession);
    }

    /// <summary>
    /// Deletes the session file, but looks at the database first: when it is still there, a drop was forgotten or came too early, and
    /// the file must keep naming it.
    /// </summary>
    internal static async Task DeleteSessionAsync(string session, SuiteDatabase database)
    {
        if (await database.HasCollectionsAsync(CancellationToken.None))
        {
            throw new InvalidOperationException($"{database.Name} is still there after the cleanup; {session} is kept.");
        }

        File.Delete(session);
    }

    /// <summary>
    /// Stops the Api and then drops the database. When the Api could not be stopped, the database stays: the Api would make it again.
    /// </summary>
    internal static async Task DropAfterStopAsync(Func<Task> stop, SuiteDatabase database)
    {
        try
        {
            await stop();
        }
        catch (Exception failure)
        {
            throw new InvalidOperationException($"The Api could not be stopped, so {database.Name} is NOT dropped.", failure);
        }

        await database.DropAsync(CancellationToken.None);
    }

    // Azurite's files can stay locked for a moment after its process is gone.
    private static async Task DeleteAsync(string folder)
    {
        for (var attempt = 1; attempt < 10; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500));
            }
        }

        // The last attempt says why it failed.
        Directory.Delete(folder, recursive: true);
    }

    private sealed record Running(SuiteRates Rates, Uri Web, ApiHost Api, SuiteDatabase Database, IBrowser Browser, string Output, Action WriteSession);
}
