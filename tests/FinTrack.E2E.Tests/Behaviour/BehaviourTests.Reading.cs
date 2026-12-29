using System.Globalization;
using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Pages;
using FinTrack.E2E.Tests.Scenario;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>What a page shows: after a reload, in another locale, and a page of the journal at a time.</summary>
public sealed partial class BehaviourTests
{
    [Fact(Explicit = true)]
    public async Task TheJournalsBucketFilter_SurvivesAReload_AndADirectLink()
    {
        var chosen = await Seed.BucketAsync("Chosen");
        await Seed.OpeningBalanceAsync(chosen, 111m);
        var other = await Seed.BucketAsync("Unchosen");
        await Seed.OpeningBalanceAsync(other, 222m);
        await OpenAppAsync();
        var journal = new JournalPage(Page);
        await journal.OpenJournalAsync();

        await journal.ChooseAsync("Bucket", chosen.Name);

        async Task ShowsTheChosenBucketOnlyAsync(IPage page)
        {
            var shown = new JournalPage(page);
            await Expect(shown.BucketFilter).ToHaveValueAsync(chosen.Name, new() { Timeout = Screen.FirstLoad });
            await Expect(shown.Entries).ToHaveCountAsync(1);
            await Expect(shown.Entries).ToContainTextAsync(chosen.Name);
            await Expect(shown.Entries).ToContainTextAsync("+111,00 PLN");
        }

        await ExpectReloadAndDirectLinkKeepAsync($"journal?bucketId={chosen.Id}", ShowsTheChosenBucketOnlyAsync);
    }

    [Fact(Explicit = true)]
    public async Task TheReportsChoices_SurviveAReload_AndADirectLink()
    {
        // Without a bucket in the address the page shows the oldest one, which must not be the one chosen below.
        await Seed.BucketAsync("Older");
        var bucket = await Seed.BucketAsync("History");
        await Seed.OpeningBalanceAsync(bucket, 333m);
        await OpenAppAsync();
        var reports = new ReportsPage(Page);

        // Another month of the monthly report.
        var month = ScenarioMonth.Of(App.Rates.Today).Plus(-1);
        await reports.OpenAsync("Reports");
        await reports.PickMonthAsync("Month", month);
        await ExpectReloadAndDirectLinkKeepAsync(
            $"reports?month={month.First:yyyy-MM}",
            page => Expect(new Screen(page).Select("Month")).ToHaveValueAsync(month.Name, new() { Timeout = Screen.FirstLoad }));

        // A tab, a bucket and a period.
        await reports.OpenTabAsync("Bucket history");
        await reports.ChooseAsync("Bucket", bucket.Name);
        await reports.ChooseAsync("Period", "6 months");

        async Task ShowsTheBucketsHalfYearAsync(IPage page)
        {
            var shown = new Screen(page);
            await Expect(shown.Heading($"Available in {bucket.Name} over time in PLN")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
            await Expect(shown.Select("Bucket")).ToHaveValueAsync(bucket.Name);
            await Expect(shown.Select("Period")).ToHaveValueAsync("6 months");
            await Expect(page.GetByRole(AriaRole.Tab, new() { Name = "Bucket history", Exact = true })).ToHaveAttributeAsync("aria-selected", "true");
        }

        await ExpectReloadAndDirectLinkKeepAsync($"reports?tab=bucket&period=6m&bucket={bucket.Id}", ShowsTheBucketsHalfYearAsync);
    }

    [Fact(Explicit = true)]
    public async Task TheAccountsTab_SurvivesAReload_AndADirectLink()
    {
        await OpenAppAsync();
        await new BucketsPage(Page).OpenAccountsAsync();

        await ExpectReloadAndDirectLinkKeepAsync(
            "buckets?tab=accounts",
            page => Expect(new Screen(page).Button("New account")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad }));
    }

    // German numbers differ from Polish ones, but both write a date as dd.MM.yyyy: en-US shows that a date follows the locale too.
    [Fact(Explicit = true)]
    public async Task NumbersAndDatesFollowTheLocale_AndGermanMonthNamesStayEnglish()
    {
        var bucket = await Seed.BucketAsync("German");
        await Seed.OpeningBalanceAsync(bucket, 1234.56m);
        // A month whose German name is another than the English one.
        var month = ScenarioMonth.Of(App.Rates.Today);
        while (month.First.Month is 4 or 8 or 9 or 11)
        {
            month = month.Plus(-1);
        }

        try
        {
            await OpenAppAsync();
            var overview = new OverviewPage(Page);
            await Expect(overview.Amount(bucket.Name)).ToHaveTextAsync("1 234,56 PLN");
            var settings = new SettingsPage(Page);
            await settings.OpenSettingsAsync();

            await settings.SaveLocaleAsync("de-DE");

            await overview.OpenOverviewAsync();
            await Expect(overview.Amount(bucket.Name)).ToHaveTextAsync("1.234,56 PLN");

            await Page.GotoAsync($"journal?bucketId={bucket.Id}");
            var journal = new JournalPage(Page);
            await Expect(journal.Entries).ToHaveCountAsync(1, new() { Timeout = Screen.FirstLoad });
            (await journal.ReadAsync()).ShouldHaveSingleItem()
                .ShouldBe($"{ScenarioMonths.Text(App.Rates.Today)} | Opening balance | +1.234,56 PLN");

            await Page.GotoAsync($"reports?month={month.First:yyyy-MM}");
            var reports = new ReportsPage(Page);
            await Expect(reports.Select("Month")).ToHaveValueAsync(month.Name, new() { Timeout = Screen.FirstLoad });
            // The report's own title or the note that the month is empty names the month too.
            await Expect(reports.Main.GetByRole(AriaRole.Heading).Filter(new() { HasText = month.Name })).Not.ToHaveCountAsync(0);

            await settings.OpenSettingsAsync();
            await settings.SaveLocaleAsync("en-US");

            await Page.GotoAsync($"journal?bucketId={bucket.Id}");
            await Expect(journal.Entries).ToHaveCountAsync(1, new() { Timeout = Screen.FirstLoad });
            (await journal.ReadAsync()).ShouldHaveSingleItem()
                .ShouldBe($"{App.Rates.Today.ToString("M/d/yyyy", CultureInfo.InvariantCulture)} | Opening balance | +PLN 1,234.56");
        }
        finally
        {
            await Seed.SettingsAsync();
        }
    }

    // Plan 2 C19. More than two pages of 25, several entries a day, and definitions among them.
    [Fact(Explicit = true)]
    public async Task LoadMore_GivesEachEntryOnce_WithAndWithoutTheEntriesThatMoveNoMoney()
    {
        var today = App.Rates.Today;
        var bucket = await Seed.BucketAsync("Paged");
        var deposits = new List<string>();
        var definitions = new List<string>();
        for (var index = 0; index < 57; index++)
        {
            // Eight a day, each with an amount of its own.
            var day = today.AddDays(-(index / 8));
            var amount = 101 + index;
            await Seed.DepositAsync(bucket, amount, day);
            deposits.Add($"{ScenarioMonths.Text(day)} | Deposit | +{amount},00 PLN");
            // Recorded between the deposits of today, so they lie among them.
            if (index is 2 or 4 or 6)
            {
                await Seed.LimitAsync(bucket, 100_000m + index);
                definitions.Add($"{ScenarioMonths.Text(today)} | Limit changed | ");
            }
        }

        await Seed.PlanAsync(bucket, 50m);
        definitions.Add($"{ScenarioMonths.Text(today)} | Plan created | ");

        await OpenAppAsync();
        var journal = new JournalPage(Page);
        await journal.OpenJournalAsync();
        await journal.ChooseAsync("Bucket", bucket.Name);

        async Task ExpectAllOnceAsync(IEnumerable<string> expected)
        {
            // The first page alone, and "Load more" for the rest.
            await Expect(journal.Entries).ToHaveCountAsync(25);
            await Expect(journal.Entries.First).ToContainTextAsync(bucket.Name);
            await journal.LoadAllAsync();
            (await journal.ReadAsync()).Select(Trimmed).Order(StringComparer.Ordinal)
                .ShouldBe(expected.Select(Trimmed).Order(StringComparer.Ordinal));
        }

        await Expect(journal.DefinitionsSwitch).ToBeCheckedAsync();
        await ExpectAllOnceAsync(deposits.Concat(definitions));

        await journal.DefinitionsSwitch.UncheckAsync();
        await ExpectAllOnceAsync(deposits);

        await journal.DefinitionsSwitch.CheckAsync();
        await ExpectAllOnceAsync(deposits.Concat(definitions));
    }

    // A definition has no amount, and its cell may hold nothing or only white space.
    private static string Trimmed(string row) => row.TrimEnd(' ', '|');

    // Reload of the page, then the same address in a page of its own, which has nothing of the first one's state.
    private async Task ExpectReloadAndDirectLinkKeepAsync(string address, Func<IPage, Task> expect)
    {
        var url = new Uri(App.WebAddress, address).ToString();
        await Expect(Page).ToHaveURLAsync(new Regex($"^{Regex.Escape(url)}$"));
        await expect(Page);

        await Page.ReloadAsync();
        await expect(Page);

        var fresh = await Page.Context.NewPageAsync();
        await fresh.GotoAsync(url);
        await expect(fresh);
        await fresh.CloseAsync();
    }
}
