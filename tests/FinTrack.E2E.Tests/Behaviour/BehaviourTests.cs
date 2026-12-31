using FinTrack.E2E.Tests.Pages;
using FinTrack.E2E.Tests.Scenario;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>
/// Faults that only a browser shows (plan 2 step 32d). One class, so one app and one database; the tests run in any order, share one
/// owner and each makes its own buckets.
/// </summary>
public sealed partial class BehaviourTests(AppFixture app) : E2ETest(app)
{
    /// <summary>
    /// The day this test started, in Europe/Warsaw: what the app or the Api dates itself is compared with it. Not the day of the rate
    /// stub (<c>App.Rates.Today</c>), which is from the start of the run and lies a day back after midnight.
    /// </summary>
    private DateOnly Today { get; set; }

    private Seed Seed => new(App.Api, Today);

    /// <summary>
    /// Saves the owner's settings before every test: preparing data needs them, and whichever test runs first finds none.
    /// </summary>
    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        // After the start of the app, which the first test of the class waits for.
        Today = ScenarioMonths.DayInWarsaw(DateTimeOffset.UtcNow);
        await Seed.SettingsAsync();
    }

    /// <summary>Opens the Overview in a fresh page.</summary>
    private async Task OpenAppAsync()
    {
        await Page.GotoAsync("");
        await Expect(new Screen(Page).Heading("Overview")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
    }

    /// <summary>Returns after the page has drawn two more frames, so that what a key or a click started has had time to show.</summary>
    private Task SettleAsync() =>
        Page.EvaluateAsync("() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => setTimeout(done, 0))))");

    /// <summary>Waits until no CSS transition or animation runs, for example that of a sheet that closes.</summary>
    private async Task AnimationsEndedAsync()
    {
        await SettleAsync();
        await Page.WaitForFunctionAsync("() => document.getAnimations().every(animation => animation.playState !== 'running')");
    }

    /// <summary>Fills "Add entry" with a deposit and stops at "Check before saving".</summary>
    private async Task<EntryForm> ReviewDepositAsync(SeededBucket bucket, string amount)
    {
        var form = new EntryForm(Page);
        await form.OpenFromOverviewAsync();
        await form.KindAsync("Deposit");
        await form.ChooseAsync("Bucket", bucket.Option);
        await form.AmountAsync($"Amount in {bucket.Currency}", amount);
        await form.Button("Review").ClickAsync();
        await Expect(form.Heading("Check before saving")).ToBeVisibleAsync();
        return form;
    }

    private ILocator Alert(string text) => Page.GetByRole(AriaRole.Alert).Filter(new() { HasText = text });
}
