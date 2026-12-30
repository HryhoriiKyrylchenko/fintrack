using System.Collections.Concurrent;
using Microsoft.Playwright;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>
/// One test's browser context, as an owner in Poland sees the app. It records a trace and every fault of the app; both the trace and a
/// screenshot are kept only when the test fails.
/// </summary>
internal sealed class BrowserSession
{
    /// <summary>
    /// How long one call of the clean-up may take. Several of Playwright's calls on a page have no limit of their own (asking whether an
    /// element is visible, unrouting), and a page in an endless loop never answers them; the limit of a screenshot does not always fire.
    /// </summary>
    internal static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(30);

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
    /// Waits for a call of the clean-up, at most <paramref name="limit"/>; the <see cref="TimeoutException"/> says what did not answer.
    /// The call is left behind then, and what it throws later is nobody's concern.
    /// </summary>
    internal static async Task WithinAsync(Task call, TimeSpan limit, string what)
    {
        try
        {
            await call.WaitAsync(limit);
        }
        catch (TimeoutException late)
        {
            _ = call.ContinueWith(done => _ = done.Exception, TaskScheduler.Default);
            throw new TimeoutException($"{what} did not answer within {limit.TotalSeconds:0} s.", late);
        }
    }

    /// <summary>
    /// Closes the session and returns what the app did wrong: an unhandled exception, Blazor's error bar on a page, or a page that does
    /// not answer within <paramref name="limit"/> (<see cref="CloseLimit"/> without one). When there is something, or the test failed,
    /// the trace and a screenshot of each page that answers go to <paramref name="files"/> (a path without extension).
    /// </summary>
    public async Task<IReadOnlyList<string>> CloseAsync(bool failed, string files, TimeSpan? limit = null)
    {
        var within = limit ?? CloseLimit;
        var silent = new HashSet<IPage>();
        try
        {
            foreach (var page in context.Pages)
            {
                var visible = page.Locator("#blazor-error-ui").IsVisibleAsync();
                if (!await AnswersAsync(visible, within, $"The page {page.Url}"))
                {
                    silent.Add(page);
                }
                else if (await visible)
                {
                    faults.Enqueue($"{page.Url} shows #blazor-error-ui.");
                }
            }

            if (!failed && faults.IsEmpty)
            {
                await AnswersAsync(context.Tracing.StopAsync(), within, "Stopping the trace");
            }
            else
            {
                // The trace first: a page that no longer answers must not cost it.
                await AnswersAsync(context.Tracing.StopAsync(new() { Path = $"{files}.zip" }), within, "Saving the trace");
                for (var index = 0; index < context.Pages.Count; index++)
                {
                    var page = context.Pages[index];
                    // A page that did not answer cannot be drawn either.
                    if (!silent.Contains(page))
                    {
                        var path = index == 0 ? $"{files}.png" : $"{files}-{index + 1}.png";
                        await AnswersAsync(page.ScreenshotAsync(new() { Path = path, FullPage = true }), within, $"The screenshot of {page.Url}");
                    }
                }
            }
        }
        finally
        {
            await AnswersAsync(context.CloseAsync(), within, "Closing the browser context");
        }

        // Read after the context closed, so that a context that did not close is named too.
        return [.. faults];
    }

    // A call that is too late is a fault of the test, and the clean-up goes on.
    private async Task<bool> AnswersAsync(Task call, TimeSpan limit, string what)
    {
        try
        {
            await WithinAsync(call, limit, what);
            return true;
        }
        catch (TimeoutException late)
        {
            faults.Enqueue(late.Message);
            return false;
        }
    }
}
