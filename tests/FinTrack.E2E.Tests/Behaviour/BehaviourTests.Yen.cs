using FinTrack.E2E.Tests.Pages;
using FinTrack.E2E.Tests.Scenario;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>A currency without decimals (plan 2 C28).</summary>
public sealed partial class BehaviourTests
{
    // JPY belongs to this test alone, so its currency total is this test's amount.
    [Fact(Explicit = true)]
    public async Task Yen_HasNoDecimals_FromTheFormToTheOverview_AndADecimalIsRefused()
    {
        await OpenAppAsync();
        var buckets = new BucketsPage(Page);
        await buckets.OpenBucketsAsync();
        var bucket = new SeededBucket(Guid.Empty, Seed.UniqueName("Yen"), "JPY");
        await buckets.CreateBucketAsync(bucket.Name, "Japanese yen (JPY)");

        var form = new EntryForm(Page);
        await form.OpenFromOverviewAsync();
        await form.KindAsync("Deposit");
        await form.ChooseAsync("Bucket", bucket.Option);
        var amount = form.TextBox("Amount in JPY");

        // A dot is not Polish, so this is no number at all; a comma is, and yen have no decimals.
        foreach (var (typed, message) in new[]
        {
            ("10.5", "Enter the amount as a number, for example 1 235."),
            ("10,5", "JPY has no decimal places. Enter a whole amount."),
        })
        {
            await amount.FillAsync(typed);
            await form.Button("Review").ClickAsync();
            await Expect(form.Main.GetByText(message, new() { Exact = true })).ToBeVisibleAsync();
            await Expect(form.Heading("Check before saving")).ToHaveCountAsync(0);
        }

        await amount.FillAsync("12345");
        await form.Button("Review").ClickAsync();
        await Expect(form.Heading("Check before saving")).ToBeVisibleAsync();
        await Expect(Screen.Term(form.Main, "Amount")).ToHaveTextAsync("12 345 JPY");
        await form.Button("Confirm and save").ClickAsync();
        await form.SavedAsync($"Deposit saved: 12 345 JPY to {bucket.Name}");

        var journal = new JournalPage(Page);
        await journal.OpenJournalAsync();
        await journal.ChooseAsync("Bucket", bucket.Name);
        await Expect(journal.Entries).ToHaveCountAsync(1);
        (await journal.ReadAsync()).ShouldHaveSingleItem().ShouldBe($"{ScenarioMonths.Text(Today)} | Deposit | +12 345 JPY");

        var overview = new OverviewPage(Page);
        await overview.OpenOverviewAsync();
        await Expect(overview.Amount(bucket.Name)).ToHaveTextAsync("12 345 JPY");
        await Expect(overview.CurrencyTotal("Japanese yen (JPY)")).ToHaveTextAsync("12 345 JPY");
    }
}
