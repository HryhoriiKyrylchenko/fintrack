using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>Where a form leads after saving, and the message it leaves (plan 2c E20).</summary>
public sealed partial class BehaviourTests
{
    [Fact(Explicit = true)]
    public async Task ContributeFromPlans_EndsOnPlans_AlsoAfterAReload_AndBackDoesNotOpenTheForm()
    {
        var bucket = await Seed.BucketAsync("Plan return");
        await Seed.PlanAsync(bucket, 40m);
        await OpenAppAsync();
        var plans = new PlansPages(Page);
        await plans.OpenPlansAsync();
        await plans.PlanRow(bucket.Name).GetByRole(AriaRole.Link, new() { NameRegex = new("^Contribute: ") }).ClickAsync();
        var form = new EntryForm(Page);
        await Expect(form.Heading("Add entry")).ToBeVisibleAsync();

        await Page.ReloadAsync();
        await Expect(form.Heading("Add entry")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
        await form.AmountAsync("Amount in PLN", "40");
        await form.SaveAsync($"Deposit saved: 40,00 PLN to {bucket.Name}");

        await Expect(Page).ToHaveURLAsync(new Regex("/plans$"));
        await Expect(form.Heading("Plans")).ToBeVisibleAsync();

        await Page.GoBackAsync();
        await SettleAsync();
        await Expect(form.Heading("Plans")).ToBeVisibleAsync();
        await Expect(form.Heading("Add entry")).ToHaveCountAsync(0);
    }

    [Fact(Explicit = true)]
    public async Task RepayFromLoans_EndsOnLoans()
    {
        var bucket = await Seed.BucketAsync("Lender return");
        await Seed.OpeningBalanceAsync(bucket, 300m);
        await Seed.BorrowAsync(bucket, 100m);
        await OpenAppAsync();
        var loans = new LoansPage(Page);
        await loans.OpenLoansAsync();
        await Page.GetByRole(AriaRole.Link, new() { NameRegex = new($"^Repay the loan {bucket.Name} ") }).ClickAsync();

        var form = new EntryForm(Page);
        await form.ChooseAsync("Paid from", "Outside the app");
        await form.AmountAsync("Amount in PLN", "25");
        await form.SaveAsync($"Repayment saved: 25,00 PLN to {bucket.Name}");

        await Expect(Page).ToHaveURLAsync(new Regex("/loans$"));
        await Expect(form.Heading("Loans")).ToBeVisibleAsync();
    }

    [Fact(Explicit = true)]
    public async Task WithoutAStart_OrWithAForeignOne_TheFormEndsOnTheOverview()
    {
        var bucket = await Seed.BucketAsync("No start");
        await OpenAppAsync();
        var form = new EntryForm(Page);

        foreach (var address in new[] { "entries/new", "entries/new?from=https%3A%2F%2Fexample.org" })
        {
            await Page.GotoAsync(address);
            await Expect(form.Heading("Add entry")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
            await form.ChooseAsync("Bucket", bucket.Option);
            await form.AmountAsync("Amount in PLN", "5");
            await form.SaveAsync($"Deposit saved: 5,00 PLN to {bucket.Name}");

            await Expect(Page).ToHaveURLAsync(new Regex(":\\d+/$"));
            await Expect(form.Heading("Overview")).ToBeVisibleAsync();
        }
    }

    // The name is shown as text: no element of it appears in the message.
    [Fact(Explicit = true)]
    public async Task ConfirmAndAddAnother_KeepsTheForm_AndItsMessageClosesByItself()
    {
        var bucket = await Seed.BucketAsync("Another <b>\"bold\"</b>");
        await OpenAppAsync();
        var form = await ReviewDepositAsync(bucket, "12,50");

        await form.Button("Confirm and add another").ClickAsync();

        var message = Page.GetByRole(AriaRole.Status).Filter(new() { HasText = $"Deposit saved: 12,50 PLN to {bucket.Name}" });
        await Expect(message).ToBeVisibleAsync();
        await Expect(message.Locator("b")).ToHaveCountAsync(0);
        await Expect(message.GetByRole(AriaRole.Button, new() { Name = "Overview", Exact = true })).ToBeVisibleAsync();
        await Expect(form.Heading("Add entry")).ToBeVisibleAsync();
        await Expect(form.TextBox("Amount in PLN")).ToHaveValueAsync("");
        // Away from the message: one under the pointer stays.
        await Page.Mouse.MoveAsync(10, 400);
        await Expect(message).ToHaveCountAsync(0, new() { Timeout = 15_000 });
    }

    [Fact(Explicit = true)]
    public async Task AClickOnEachButtonAtOnce_WritesOneEntry()
    {
        var bucket = await Seed.BucketAsync("Both");
        await OpenAppAsync();
        await ReviewDepositAsync(bucket, "7");
        var posts = new List<IRequest>();
        Page.Request += (_, request) =>
        {
            if (request.Method == "POST" && new Uri(request.Url).AbsolutePath == "/api/v1/journal/deposits")
            {
                posts.Add(request);
            }
        };

        // Both clicks in one task of the browser, before the page can draw the buttons as disabled.
        await Page.EvaluateAsync(
            "() => [...document.querySelectorAll('button')].filter(b => /^confirm and /i.test(b.innerText.trim())).forEach(b => b.click())");

        await Expect(Page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Deposit saved:" })).ToHaveCountAsync(1);
        await SettleAsync();
        (await Seed.JournalAsync(bucket)).ShouldHaveSingleItem();
        posts.ShouldHaveSingleItem();
    }

    // "Repay all" on Loans is the second way in, so that the return differs from the default, the Overview.
    [Fact(Explicit = true)]
    public async Task Allocate_AddAnotherKeepsTheFormEmpty_AndConfirmReturnsToWhereItWasOpened()
    {
        var target = await Seed.BucketAsync("Allocate target");
        var lender = await Seed.BucketAsync("Allocate lender");
        await Seed.OpeningBalanceAsync(lender, 300m);
        await Seed.BorrowAsync(lender, 100m);
        await Seed.BorrowAsync(lender, 50m);
        await OpenAppAsync();

        var allocate = new LoansPage(Page);
        await allocate.Link("Allocate a payment").ClickAsync();
        await Expect(allocate.Heading("Allocate a payment")).ToBeVisibleAsync();
        await allocate.ChooseAsync("Paid from", "Outside the app");
        await allocate.ChooseAsync("Goes to", $"One-time: {target.Name} (PLN)");
        await allocate.TextBox("Amount in PLN").FillAsync("15");
        await allocate.PreviewAsync("Payment amount in PLN", "15");
        await allocate.Button("Review the summary").ClickAsync();
        await allocate.Button("Confirm and add another").ClickAsync();

        var first = Page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Allocation saved: 15,00 PLN in 1 line" });
        await Expect(first).ToBeVisibleAsync();
        await Expect(first.GetByRole(AriaRole.Button, new() { Name = "Overview", Exact = true })).ToBeVisibleAsync();
        await Expect(allocate.Heading("Allocate a payment")).ToBeVisibleAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("/allocate\\?"));
        await Expect(allocate.TextBox("Payment amount in PLN")).ToHaveValueAsync("");
        await Expect(allocate.Select("Goes to")).ToHaveValueAsync("");
        await Expect(allocate.TextBox("Amount in PLN")).ToHaveValueAsync("");
        (await Seed.JournalAsync(target)).ShouldHaveSingleItem().Amount.ShouldBe(15m);

        await allocate.OpenLoansAsync();
        await allocate.RepayAll(lender.Name).ClickAsync();
        await Expect(allocate.Heading("Allocate a payment")).ToBeVisibleAsync();
        await Expect(allocate.TextBox("Payment amount in PLN")).ToHaveValueAsync("150,00");
        await allocate.Button("Preview").ClickAsync();
        await Expect(allocate.Heading("Proposed split")).ToBeVisibleAsync();
        await allocate.Button("Review the summary").ClickAsync();
        await allocate.Button("Confirm and save").ClickAsync();

        var second = Page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Allocation saved: 150,00 PLN in 2 lines" });
        await Expect(second).ToBeVisibleAsync();
        await Expect(second.GetByRole(AriaRole.Button, new() { Name = "Overview", Exact = true })).ToHaveCountAsync(0);
        await Expect(Page).ToHaveURLAsync(new Regex("/loans$"));
        await Expect(allocate.Heading("Loans")).ToBeVisibleAsync();
    }

    [Fact(Explicit = true)]
    public async Task RecordBalances_OpenedFromReconcile_ReturnsThere_WithoutAReconcileButton()
    {
        var account = Seed.UniqueName("Return account");
        await Seed.AccountAsync(account);
        await OpenAppAsync();
        await Page.GotoAsync("reconcile");
        var screen = new Screen(Page);
        await Expect(screen.Heading("Reconcile")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
        await screen.Link("Record balances").First.ClickAsync();
        await screen.TextBox($"{account} (PLN)").FillAsync("10");
        await screen.Button("Review").ClickAsync();
        await screen.Button("Record balances").ClickAsync();

        var message = Page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Balances saved: 1 account on " });
        await Expect(message).ToBeVisibleAsync();
        await Expect(message.GetByRole(AriaRole.Button, new() { Name = "Reconcile", Exact = true })).ToHaveCountAsync(0);
        await Expect(Page).ToHaveURLAsync(new Regex("/reconcile\\?asOf="));
    }

    // The overview is held back: the tab of the address must be the selected one before the buckets have loaded.
    [Fact(Explicit = true)]
    public async Task RecordBalances_OpenedFromAccounts_ReturnsToThatTab_BeforeTheBucketsAreRead()
    {
        var account = Seed.UniqueName("Tab account");
        await Seed.AccountAsync(account);
        await OpenAppAsync();
        await new BucketsPage(Page).OpenAccountsAsync();
        var screen = new Screen(Page);
        await screen.Link("Record balances").ClickAsync();
        await screen.TextBox($"{account} (PLN)").FillAsync("10");
        await screen.Button("Review").ClickAsync();
        await using var held = await Interception.HoldAsync(Page, "overview", "GET");

        await screen.Button("Record balances").ClickAsync();

        (await held.ReachedAsync()).ShouldBe(200);
        var message = Page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Balances saved: 1 account on " });
        await Expect(message.GetByRole(AriaRole.Button, new() { Name = "Reconcile", Exact = true })).ToBeVisibleAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("/buckets\\?tab=accounts$"));
        await Expect(Page.GetByRole(AriaRole.Tab, new() { Name = "Accounts", Exact = true })).ToHaveAttributeAsync("aria-selected", "true");
        held.Released.ShouldBeFalse();
    }
}
