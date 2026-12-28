using System.Collections.Concurrent;
using Microsoft.Playwright;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>
/// One test's browser context, as an owner in Poland sees the app. It records a trace and every fault of the app; both the trace and a
/// screenshot are kept only when the test fails.
/// </summary>
internal sealed class BrowserSession
{
    private readonly IBrowserContext context;
    private readonly ConcurrentQueue<string> faults = new();

    private BrowserSession(IBrowserContext context, IPage page)
    {
        this.context = context;
        Page = page;
        context.WebError += (_, error) => faults.Enqueue($"JavaScript: {error.Error}");
        context.Console += (_, message) =>
        {
            // Blazor writes "crit: ... Unhandled exception rendering component: ..." before it shows its error bar.
            if (message.Type == "error" && IsUnhandled(message.Text))
            {
                faults.Enqueue(message.Text);
            }
        };
    }

    /// <summary>The page.</summary>
    public IPage Page { get; }

    /// <summary>Opens an empty page; relative addresses are the Web app's.</summary>
    public static async Task<BrowserSession> OpenAsync(IBrowser browser, Uri webAddress)
    {
        var context = await browser.NewContextAsync(new()
        {
            BaseURL = webAddress.ToString(),
            Locale = "pl-PL",
            TimezoneId = "Europe/Warsaw",
            ViewportSize = new() { Width = 1280, Height = 900 },
        });
        await context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true });
        return new BrowserSession(context, await context.NewPageAsync());
    }

    /// <summary>Whether a console error is an exception that nothing handled.</summary>
    internal static bool IsUnhandled(string text) =>
        text.Contains("unhandled exception", StringComparison.OrdinalIgnoreCase) || text.StartsWith("crit:", StringComparison.Ordinal);

    /// <summary>
    /// Closes the session and returns what the app did wrong: an unhandled exception, or Blazor's error bar on a page. When there is
    /// something, or the test failed, a screenshot of each page and the trace go to <paramref name="files"/> (a path without extension).
    /// </summary>
    public async Task<IReadOnlyList<string>> CloseAsync(bool failed, string files)
    {
        try
        {
            foreach (var page in context.Pages)
            {
                if (await page.Locator("#blazor-error-ui").IsVisibleAsync())
                {
                    faults.Enqueue($"{page.Url} shows #blazor-error-ui.");
                }
            }

            if (!failed && faults.IsEmpty)
            {
                await context.Tracing.StopAsync();
                return [];
            }

            // The trace first: a page that no longer answers must not cost it.
            await context.Tracing.StopAsync(new() { Path = $"{files}.zip" });
            for (var index = 0; index < context.Pages.Count; index++)
            {
                await context.Pages[index].ScreenshotAsync(new() { Path = index == 0 ? $"{files}.png" : $"{files}-{index + 1}.png", FullPage = true });
            }

            return [.. faults];
        }
        finally
        {
            await context.CloseAsync();
        }
    }
}
