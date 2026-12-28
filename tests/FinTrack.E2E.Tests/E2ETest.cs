using FinTrack.E2E.Tests.Harness;
using Microsoft.Playwright;

namespace FinTrack.E2E.Tests;

/// <summary>
/// Base of every test that drives the app. Each class has its own app and database (<see cref="AppFixture"/>), and the classes run one
/// after the other. Every test gets a new browser page, and fails when the app shows <c>#blazor-error-ui</c> or logs an unhandled
/// exception. Its tests are explicit (a guard test requires it).
/// </summary>
[Collection("End to end")]
public abstract class E2ETest(AppFixture app) : IClassFixture<AppFixture>, IAsyncLifetime
{
    // A page reads several answers of the Api before it shows its figures.
    private const float ExpectTimeout = 15_000;

    private BrowserSession? browser;

    /// <summary>The app.</summary>
    protected AppFixture App { get; } = app;

    /// <summary>The test's page; <c>Page.GotoAsync("reports")</c> opens a page of the Web app.</summary>
    protected IPage Page => browser?.Page ?? throw new InvalidOperationException("The browser was not opened.");

    /// <summary>Starts the app when this is the first test of the class, and opens the page.</summary>
    public virtual async ValueTask InitializeAsync()
    {
        // Global in Playwright, so it is set for every test alike and does not depend on their order.
        Assertions.SetDefaultExpectTimeout(ExpectTimeout);
        await App.EnsureStartedAsync(TestContext.Current.CancellationToken);
        browser = await App.OpenBrowserAsync();
    }

    /// <summary>Closes the page; keeps the trace and a screenshot of a failed test.</summary>
    public virtual async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (browser is null)
        {
            return;
        }

        var test = TestContext.Current;
        var failed = test.TestState?.Result == TestResult.Failed;
        var files = Path.Combine(App.OutputFolder, SuiteOutput.FileName(test.Test!.TestDisplayName));
        var faults = await browser.CloseAsync(failed, files);
        faults.ShouldBeEmpty($"The app had a fault (trace: {files}.zip)");
    }
}
