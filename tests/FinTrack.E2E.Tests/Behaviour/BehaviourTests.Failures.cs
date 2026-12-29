using FinTrack.E2E.Tests.Harness;
using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>What the owner sees when something outside the page does not answer.</summary>
public sealed partial class BehaviourTests
{
    [Fact(Explicit = true)]
    public async Task WhenTheApiDoesNotAnswer_ThePageSaysSo_AndTryAgainWorksOnceItDoes()
    {
        var bucket = await Seed.BucketAsync("Silent");
        await Seed.OpeningBalanceAsync(bucket, 1500m);
        await OpenAppAsync();
        var overview = new OverviewPage(Page);
        await new BucketsPage(Page).OpenBucketsAsync();

        await using (var cut = await Interception.CutOffApiAsync(Page))
        {
            await overview.OpenOverviewAsync();
            await Expect(Alert("The server cannot be reached.")).ToBeVisibleAsync();
            await Expect(overview.Button("Try again")).ToBeVisibleAsync();
            await Expect(overview.Card(bucket.Name)).ToHaveCountAsync(0);
            cut.Count.ShouldBeGreaterThan(0);
        }

        await overview.Button("Try again").ClickAsync();

        await Expect(overview.Amount(bucket.Name)).ToHaveTextAsync("1 500,00 PLN");
        await Expect(Alert("The server cannot be reached.")).ToHaveCountAsync(0);
    }

    // CHF belongs to this test alone, so its currency total is this test's amount.
    [Fact(Explicit = true)]
    public async Task WhenNoRateWasEverAvailable_EachCurrencyKeepsItsAmount_AndTheTotalSaysWhyItIsMissing()
    {
        var francs = await Seed.BucketAsync("Francs", "CHF");
        await Seed.OpeningBalanceAsync(francs, 1234m);
        var zloty = await Seed.BucketAsync("Zloty");
        await Seed.OpeningBalanceAsync(zloty, 2345m);
        try
        {
            // This deletes the stored sets but not ref_fx_rate_ranges, so tests of this class do not assert converted figures of past days.
            await App.RestartApiWithoutStoredRatesAsync(DateOnly.MinValue, App.Rates.Today, RateSource.Offline, TestContext.Current.CancellationToken);

            await OpenAppAsync();

            var overview = new OverviewPage(Page);
            await Expect(overview.Amount(francs.Name)).ToHaveTextAsync("1 234,00 CHF", new() { Timeout = Screen.FirstLoad });
            await Expect(overview.Amount(zloty.Name)).ToHaveTextAsync("2 345,00 PLN");
            await Expect(overview.CurrencyTotal("Swiss franc (CHF)")).ToHaveTextAsync("1 234,00 CHF");
            var total = Page.GetByRole(AriaRole.Group, new() { Name = "Total in PLN", Exact = true });
            await Expect(total.GetByRole(AriaRole.Status)).ToHaveTextAsync(
                "No exchange rate is available yet, so the total in your reporting currency cannot be shown. It appears once the app can reach the rate service.");
            await Expect(total.GetByText("Converted at the exchange rates of")).ToHaveCountAsync(0);
        }
        finally
        {
            // For the tests that follow, in whatever order they run.
            await App.RestartApiAsync(RateSource.Stub, CancellationToken.None);
        }
    }
}
