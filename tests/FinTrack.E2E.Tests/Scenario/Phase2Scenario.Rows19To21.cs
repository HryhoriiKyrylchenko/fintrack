using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Scenario;

/// <summary>Rows 19 to 21: home accounts, spending accounts and unbudgeted money.</summary>
public sealed partial class Phase2Scenario
{
    private async Task Row19Async()
    {
        var accounts = new AccountsPages(Page);
        await accounts.RecordTodayAsync(("Main", "PLN", "13580,00"), ("Cash", "PLN", "1000,00"));
        await accounts.OpenReconcileAsync();
        await Expect(accounts.Total("PLN", "Difference")).ToHaveTextAsync("0,00 PLN");

        await accounts.ChangePurposeAsync("Cash", "Spending");
        var buckets = new BucketsPage(Page);
        await buckets.AddHomeAccountsAsync("Cushion", "Main");
        await buckets.AddHomeAccountsAsync("Car", "Main");

        await accounts.OpenReconcileAsync();
        const string Group = "Cushion, Car / Main";
        await Expect(accounts.PartTotal("PLN", Group, "In buckets")).ToHaveTextAsync("14 580,00 PLN");
        await Expect(accounts.PartTotal("PLN", Group, "In accounts")).ToHaveTextAsync("13 580,00 PLN");
        await Expect(accounts.PartTotal("PLN", Group, "Difference")).ToHaveTextAsync("\u22121 000,00 PLN");
        await Expect(accounts.Total("PLN", "Difference")).ToHaveTextAsync("\u22121 000,00 PLN");
        await Expect(accounts.Total("PLN", "Unbudgeted")).ToHaveTextAsync("1 000,00 PLN");
        // Cash is no bucket's home account, so all of it is unbudgeted.
        await Expect(accounts.Currency("PLN")).ToContainTextAsync("Cash is a spending account that is no bucket's home account");

        var before = await JournalAsync();
        await accounts.Resolve(Group).ClickAsync();
        await Expect(accounts.Heading("Resolve with an adjustment")).ToBeVisibleAsync();
        await Expect(Screen.Term(accounts.Main, "Direction")).ToHaveTextAsync("Decrease");
        await Expect(Screen.Term(accounts.Main, "Amount")).ToHaveTextAsync("1 000,00 PLN");
        await Expect(accounts.Select("Bucket")).ToHaveValueAsync("");

        var overview = new OverviewPage(Page);
        await overview.OpenOverviewAsync();
        (await JournalAsync()).Count.ShouldBe(before.Count, "the proposal alone writes nothing");
        await Expect(overview.Amount("Cushion")).ToBeVisibleAsync();
        await Expect(overview.Heading("Unallocated (PLN)")).ToHaveCountAsync(0);
    }

    private async Task Row20Async()
    {
        await new BucketsPage(Page).AddHomeAccountsAsync("Car", "Cash");

        var accounts = new AccountsPages(Page);
        await accounts.OpenReconcileAsync();
        const string Group = "Cushion, Car / Main, Cash";
        await Expect(accounts.PartTotal("PLN", Group, "In accounts")).ToHaveTextAsync("14 580,00 PLN");
        await Expect(accounts.PartTotal("PLN", Group, "In buckets")).ToHaveTextAsync("14 580,00 PLN");
        await Expect(accounts.PartTotal("PLN", Group, "Difference")).ToHaveTextAsync("0,00 PLN");
        await Expect(accounts.Total("PLN", "Difference")).ToHaveTextAsync("0,00 PLN");
        await Expect(accounts.Currency("PLN").GetByRole(AriaRole.Heading, new() { Level = 3 })).ToHaveTextAsync([Group]);
        // Unbudgeted 0,00: the page leaves the line out, in the totals and in the group, when there is nothing unbudgeted.
        await Expect(accounts.Currency("PLN").GetByText("Unbudgeted", new() { Exact = true })).ToHaveCountAsync(0);
    }

    private async Task Row21Async()
    {
        var buckets = new BucketsPage(Page);
        await buckets.AddHomeAccountsAsync("Holiday", "Euro");

        var accounts = new AccountsPages(Page);
        await accounts.OpenReconcileAsync();
        await Expect(accounts.PartTotal("EUR", "Holiday / Euro", "Difference")).ToHaveTextAsync("+5,00 EUR");
        await Expect(accounts.PartTotal("EUR", "Not linked", "In buckets")).ToHaveTextAsync("5,00 EUR");
        await Expect(accounts.PartTotalLine("EUR", "Not linked", "Difference")).ToHaveTextAsync("Not available");
        await Expect(accounts.Currency("EUR")).ToContainTextAsync("Unallocated (EUR) / no account");
        await Expect(accounts.Currency("EUR")).ToContainTextAsync("Some buckets with money in EUR have no account to compare with on this day.");
        await Expect(accounts.TotalLine("EUR", "Difference")).ToHaveTextAsync("Not available");

        await buckets.AddHomeAccountsAsync("Unallocated (EUR)", "Euro");
        await accounts.OpenReconcileAsync();
        const string Group = "Holiday, Unallocated (EUR) / Euro";
        await Expect(accounts.PartTotal("EUR", Group, "Difference")).ToHaveTextAsync("0,00 EUR");
        await Expect(accounts.Total("EUR", "Difference")).ToHaveTextAsync("0,00 EUR");
        await Expect(accounts.Currency("EUR").GetByRole(AriaRole.Heading, new() { Level = 3 })).ToHaveTextAsync([Group]);

        // The last day of M-1: the home accounts of today, with the caption that says so.
        await accounts.PickDayAsync(months.M1.Last);
        await Expect(Page).ToHaveURLAsync(new Regex($"asOf={months.M1.Last:yyyy-MM-dd}$"));
        await Expect(accounts.Main.GetByText("Past days use today's home accounts", new() { Exact = true })).ToBeVisibleAsync();
        // Figures that only that day has, so that the groups below are those of its answer: no balance is recorded on it.
        await Expect(accounts.Total("EUR", "In buckets")).ToHaveTextAsync("500,00 EUR");
        await Expect(accounts.TotalLine("EUR", "Difference")).ToHaveTextAsync("Not available");
        await Expect(accounts.Total("PLN", "In buckets")).ToHaveTextAsync("13 100,00 PLN");
        await Expect(accounts.Part("EUR", Group)).ToBeVisibleAsync();
        await Expect(accounts.Part("PLN", "Cushion, Car / Main, Cash")).ToBeVisibleAsync();
    }
}
