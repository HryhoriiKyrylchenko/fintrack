using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Pages;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>Where the focus goes when a page replaces its form in place, and when a save is refused.</summary>
public sealed partial class BehaviourTests
{
    // The pressed button is gone after each step, so the page's heading takes the focus, as after a navigation. Nothing is saved.
    [Fact(Explicit = true)]
    public async Task WhenAPageSwapsItsContent_ItsHeadingTakesTheFocus()
    {
        var bucket = await Seed.BucketAsync("Focus");
        var plan = await Seed.PlanAsync(bucket, 100m);
        var account = Seed.UniqueName("Focus account");
        await Seed.AccountAsync(account);
        await OpenAppAsync();
        var screen = new Screen(Page);

        await screen.Link("Allocate a payment").ClickAsync();
        await ExpectFocusedAsync("Allocate a payment");
        await screen.ChooseAsync("Paid from", "Outside the app");
        await screen.TextBox("Payment amount in PLN").FillAsync("10,00");
        await screen.ChooseAsync("Goes to", $"One-time: {bucket.Name} (PLN)");
        await screen.TextBox("Amount in PLN").FillAsync("10,00");
        await screen.Button("Preview").ClickAsync();
        await ExpectFocusedAsync("Proposed split");
        await screen.Button("Review the summary").ClickAsync();
        await ExpectFocusedAsync("Check before saving");
        await screen.Button("Back").ClickAsync();
        await ExpectFocusedAsync("Proposed split");

        // The figures change under the proposal: "Preview again" shows a new one on the same stage.
        await Seed.LimitAsync(bucket, 5m);
        await screen.Button("Review the summary").ClickAsync();
        await PressByKeyboardAsync("Preview again");
        await Expect(screen.Button("Review the summary")).ToBeVisibleAsync();
        await ExpectFocusedAsync("Proposed split");

        await screen.Button("Back").ClickAsync();
        await ExpectFocusedAsync("Allocate a payment");

        await new BucketsPage(Page).OpenAccountsAsync();
        await screen.Link("Record balances").ClickAsync();
        await ExpectFocusedAsync("Record balances");
        await screen.TextBox($"{account} (PLN)").FillAsync("10,00");
        await screen.Button("Review").ClickAsync();
        await ExpectFocusedAsync("Check the balances");
        await screen.Button("Back").ClickAsync();
        await ExpectFocusedAsync("Record balances");

        await screen.OpenAsync("Plans");
        await screen.Link("Pause plans").ClickAsync();
        await ExpectFocusedAsync("Pause plans");
        await screen.Button("Review").ClickAsync();
        await Expect(Page.GetByRole(Microsoft.Playwright.AriaRole.Heading, new() { NameRegex = PauseSummary(), Level = 1 })).ToBeFocusedAsync();
        await screen.Button("Back").ClickAsync();
        await ExpectFocusedAsync("Pause plans");

        // "Resume all" is offered only while a pause covers the current month.
        await Seed.PauseAsync(plan);
        await screen.OpenAsync("Plans");
        await screen.Link("Resume all").ClickAsync();
        await ExpectFocusedAsync("Resume plans");
        await screen.Button("Review").ClickAsync();
        await Expect(Page.GetByRole(Microsoft.Playwright.AriaRole.Heading, new() { NameRegex = ResumeSummary(), Level = 1 })).ToBeFocusedAsync();
        await screen.Button("Back").ClickAsync();
        await ExpectFocusedAsync("Resume plans");

        // Two buckets of one priority that want more than there is: the preview asks for their order first.
        var tied = new[] { await Seed.BucketAsync("Tie"), await Seed.BucketAsync("Tie") };
        try
        {
            foreach (var one in tied)
            {
                await Seed.PriorityAsync(one, 1);
                await Seed.PlanAsync(one, 100m);
            }

            await screen.OpenAsync("Overview");
            await screen.Link("Allocate a payment").ClickAsync();
            await screen.ChooseAsync("Paid from", "Outside the app");
            await screen.TextBox("Payment amount in PLN").FillAsync("50,00");
            await screen.Button("Propose for me").ClickAsync();
            await ExpectFocusedAsync("Proposed split");
            await PressByKeyboardAsync("Use this order");
            await Expect(screen.Button("Review the summary")).ToBeVisibleAsync();
            await ExpectFocusedAsync("Proposed split");
        }
        finally
        {
            foreach (var one in tied)
            {
                await Seed.PriorityAsync(one, null);
            }
        }

        async Task ExpectFocusedAsync(string heading) => await Expect(screen.Heading(heading)).ToBeFocusedAsync();

        // The focus is first on the button, so the heading cannot still hold it from before the press.
        async Task PressByKeyboardAsync(string button)
        {
            await screen.Button(button).FocusAsync();
            await Expect(screen.Button(button)).ToBeFocusedAsync();
            await screen.Button(button).PressAsync("Enter");
        }
    }

    // A refused save leaves the focus on its explanation (plan 2c E27): the pressed button was disabled while it saved, or is gone.
    [Fact(Explicit = true)]
    public async Task ARefusedEntry_LeavesTheFocusOnTheError_EveryTime()
    {
        var bucket = await Seed.BucketAsync("Refused entry");
        await OpenAppAsync();
        var form = new EntryForm(Page);
        await form.OpenFromOverviewAsync();
        await form.KindAsync("Spend");
        await form.ChooseAsync("Bucket", bucket.Option);
        await form.AmountAsync("Amount in PLN", "50,00");

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await form.Button("Review").ClickAsync();
            await form.Button("Confirm and save").ClickAsync();
            await ExpectErrorFocusedAsync("would make the bucket's balance negative");
            await form.Button("Back").ClickAsync();
            await ExpectFocusedHeadingAsync("Add entry");
        }
    }

    [Fact(Explicit = true)]
    public async Task ARefusedAllocation_LeavesTheFocusOnTheError()
    {
        var bucket = await Seed.BucketAsync("Refused allocation");
        await OpenAppAsync();
        var screen = new Screen(Page);
        await screen.Link("Allocate a payment").ClickAsync();
        await screen.ChooseAsync("Paid from", "Outside the app");
        await screen.TextBox("Payment amount in PLN").FillAsync("10,00");
        await screen.ChooseAsync("Goes to", $"One-time: {bucket.Name} (PLN)");
        await screen.TextBox("Amount in PLN").FillAsync("10,00");

        // Without the Api the preview is refused on the form itself, and again with the same words.
        await using (await Interception.CutOffApiAsync(Page))
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                await screen.Button("Preview").ClickAsync();
                await ExpectErrorFocusedAsync("The server cannot be reached.");
            }
        }

        await screen.Button("Preview").ClickAsync();
        await ExpectFocusedHeadingAsync("Proposed split");
        await screen.Button("Review the summary").ClickAsync();
        await ExpectFocusedHeadingAsync("Check before saving");

        // The limit changes under the summary: the Api refuses the save.
        await Seed.LimitAsync(bucket, 5m);
        await screen.Button("Confirm and save").ClickAsync();
        await ExpectErrorFocusedAsync("above its limit");

        // "Preview again" that cannot be answered goes back to the form, and the error takes the focus there, not the heading.
        await using (await Interception.CutOffApiAsync(Page))
        {
            await screen.Button("Preview again").ClickAsync();
            await ExpectErrorFocusedAsync("The server cannot be reached.");
            await Expect(screen.Heading("Allocate a payment")).ToBeVisibleAsync();
        }
    }

    [Fact(Explicit = true)]
    public async Task AStaleProposal_LeavesTheFocusOnTheNotice()
    {
        var bucket = await Seed.BucketAsync("Stale");
        await OpenAppAsync();
        var screen = new Screen(Page);
        await screen.Link("Allocate a payment").ClickAsync();
        await screen.ChooseAsync("Paid from", "Outside the app");
        await screen.TextBox("Payment amount in PLN").FillAsync("10,00");
        await screen.ChooseAsync("Goes to", $"One-time: {bucket.Name} (PLN)");
        await screen.TextBox("Amount in PLN").FillAsync("10,00");
        await screen.Button("Preview").ClickAsync();
        await ExpectFocusedHeadingAsync("Proposed split");

        await Seed.LimitAsync(bucket, 5m);
        await screen.Button("Review the summary").ClickAsync();
        await ExpectErrorFocusedAsync("The figures changed since the preview");
    }

    [Fact(Explicit = true)]
    public async Task ARefusedRecordingOfBalances_LeavesTheFocusOnTheError()
    {
        var name = Seed.UniqueName("Refused account");
        var account = await Seed.AccountAsync(name);
        await OpenAppAsync();
        var screen = new Screen(Page);
        await new BucketsPage(Page).OpenAccountsAsync();
        await screen.Link("Record balances").ClickAsync();
        await screen.TextBox($"{name} (PLN)").FillAsync("0,00");
        await screen.Button("Review").ClickAsync();
        await ExpectFocusedHeadingAsync("Check the balances");

        await Seed.ArchiveAccountAsync(account);
        await screen.Button("Record balances").ClickAsync();

        await ExpectErrorFocusedAsync("This account is archived");
    }

    [Fact(Explicit = true)]
    public async Task ARefusedBulkPause_LeavesTheFocusOnTheError()
    {
        var bucket = await Seed.BucketAsync("Refused pause");
        var plan = await Seed.PlanAsync(bucket, 100m);
        await OpenAppAsync();
        await Page.GotoAsync($"plans/pause?bucket={bucket.Id}");
        var screen = new Screen(Page);
        await screen.Button("Review").ClickAsync();
        await Expect(screen.Button("Pause these plans")).ToBeVisibleAsync();

        await Seed.PauseAsync(plan);
        await screen.Button("Pause these plans").ClickAsync();

        await ExpectErrorFocusedAsync("Nothing was written.");
    }

    // A lost connection leaves Confirm available, so the same alert is refused twice: it takes the focus both times.
    [Fact(Explicit = true)]
    public async Task ARefusedBulkResume_LeavesTheFocusOnTheError_EveryTime()
    {
        var bucket = await Seed.BucketAsync("Refused resume");
        await Seed.PauseAsync(await Seed.PlanAsync(bucket, 100m));
        await OpenAppAsync();
        await Page.GotoAsync($"plans/resume?bucket={bucket.Id}");
        var screen = new Screen(Page);
        await screen.Button("Review").ClickAsync();
        await Expect(screen.Button("Resume these plans")).ToBeVisibleAsync();
        await using var offline = await Interception.CutOffApiAsync(Page);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await screen.Button("Resume these plans").ClickAsync();
            await ExpectErrorFocusedAsync("The server cannot be reached.");
        }
    }

    // Nothing is saved: the request never reaches the Api.
    [Fact(Explicit = true)]
    public async Task ARefusedSaveOfTheSettings_LeavesTheFocusOnTheError_EveryTime()
    {
        var settings = await OpenSettingsPageAsync();
        await settings.ChooseAsync("When money is left over", "Extra deposit");
        await using var offline = await Interception.CutOffApiAsync(Page);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await settings.Button("Save").ClickAsync();
            await ExpectErrorFocusedAsync("The server cannot be reached.");
        }
    }

    // The focused element is the one that holds the error's words, so it is not the body.
    private async Task ExpectErrorFocusedAsync(string text)
    {
        await Expect(Page.Locator(":focus")).ToContainTextAsync(text);
        (await Page.EvaluateAsync<bool>("() => document.activeElement !== document.body")).ShouldBeTrue("the focus is not on the body");
    }

    private async Task ExpectFocusedHeadingAsync(string heading) => await Expect(new Screen(Page).Heading(heading)).ToBeFocusedAsync();

    [GeneratedRegex("^Pause [0-9]+ plans?$")]
    private static partial Regex PauseSummary();

    [GeneratedRegex("^Resume [0-9]+ plans?$")]
    private static partial Regex ResumeSummary();
}
