using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Pages;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>Where the focus goes when a page replaces its form in place.</summary>
public sealed partial class BehaviourTests
{
    // The pressed button is gone after each step, so the page's heading takes the focus, as after a navigation. Nothing is saved.
    [Fact(Explicit = true)]
    public async Task WhenAPageSwapsItsContent_ItsHeadingTakesTheFocus()
    {
        var bucket = await Seed.BucketAsync("Focus");
        await Seed.PlanAsync(bucket, 100m);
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

    [GeneratedRegex("^Pause [0-9]+ plans?$")]
    private static partial Regex PauseSummary();
}
