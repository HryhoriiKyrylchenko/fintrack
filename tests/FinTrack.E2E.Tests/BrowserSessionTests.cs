using System.Diagnostics;
using System.Text.Json;
using FinTrack.E2E.Tests.Harness;
using Microsoft.Playwright;

namespace FinTrack.E2E.Tests;

/// <summary>
/// The harness against a real browser and no app: a page in an endless loop must not hold up the run. Explicit, because it needs the
/// installed browser.
/// </summary>
[Collection("End to end")]
public sealed class BrowserSessionTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    [Theory(Explicit = true)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APageThatLoopsForEver_IsAFaultThatNamesIt_AndClosingStillEnds(bool failed)
    {
        var cancellation = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("fintrack-e2e-hang-").FullName;
        using var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync(new() { Channel = OperatingSystem.IsWindows() ? "msedge" : "chrome" });
        try
        {
            var processes = await browser.NewBrowserCDPSessionAsync();
            var session = await BrowserSession.OpenAsync(browser, new Uri("http://127.0.0.1:9/"));
            await session.Page.SetContentAsync("<p>Loops</p>");
            await session.Page.EvaluateAsync("() => setTimeout(() => { while (true) {} }, 0)");
            var renderers = await RenderersAsync(processes);
            renderers.ShouldNotBeEmpty();
            var files = Path.Combine(folder, "hang");
            var watch = Stopwatch.StartNew();

            var faults = await session.CloseAsync(failed, files, Limit).WaitAsync(TimeSpan.FromMinutes(1), cancellation);

            // One call waits for the whole limit; the others are not tried or answer at once.
            watch.Elapsed.ShouldBeLessThan(Limit * 3);
            faults.ShouldHaveSingleItem().ShouldBe("The page about:blank did not answer within 5 s.");
            File.Exists($"{files}.zip").ShouldBeTrue("the trace is kept");
            File.Exists($"{files}.png").ShouldBeFalse();
            // The looping renderer went with its context, so it takes no processor from the tests that follow.
            foreach (var renderer in renderers)
            {
                await EndsAsync(renderer, cancellation);
            }
        }
        finally
        {
            await BrowserSession.WithinAsync(browser.CloseAsync(), BrowserSession.CloseLimit, "Closing the browser");
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<IReadOnlyList<int>> RenderersAsync(ICDPSession processes)
    {
        JsonElement? answer = await processes.SendAsync("SystemInfo.getProcessInfo");
        return
        [
            .. answer!.Value.GetProperty("processInfo").EnumerateArray()
                .Where(process => process.GetProperty("type").GetString() == "renderer")
                .Select(process => process.GetProperty("id").GetInt32()),
        ];
    }

    private static async Task EndsAsync(int id, CancellationToken cancellationToken)
    {
        Process process;
        try
        {
            process = Process.GetProcessById(id);
        }
        catch (ArgumentException)
        {
            return;
        }

        using (process)
        {
            await process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        }
    }
}
