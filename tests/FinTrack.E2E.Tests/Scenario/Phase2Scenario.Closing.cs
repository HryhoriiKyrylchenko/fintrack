using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Harness;
using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Scenario;

/// <summary>The three closing rows and the offline check (scenario.md, item 3).</summary>
public sealed partial class Phase2Scenario
{
    private async Task ClosingOverviewAsync()
    {
        var overview = new OverviewPage(Page);
        await overview.OpenOverviewAsync();
        await Expect(overview.Amount("Cushion")).ToHaveTextAsync("11 580,00 PLN");
        await Expect(overview.Card("Cushion")).ToContainTextAsync("Lent out: 200,00 PLN in 1 loan");
        await Expect(overview.Amount("Car")).ToHaveTextAsync("3 000,00 PLN");
        await Expect(overview.Card("Car")).Not.ToContainTextAsync("Due by plans");
        // The goal line; the row gives no monthly figure for after row 17.
        await Expect(overview.Card("Car")).ToContainTextAsync(new Regex($@"\d,\d\d\sPLN a month to reach 5\s000,00\sPLN by {months.M.Plus(10).Name}"));
        await Expect(overview.Amount("Unallocated (EUR)")).ToHaveTextAsync("5,00 EUR");
        await ExpectTotalsAsync(overview);

        // No card shows the net contributed: the bucket history does, for today.
        var reports = new ReportsPage(Page);
        await reports.OpenTabAsync("Bucket history");
        await reports.ChooseAsync("Bucket", "Cushion");
        await Expect(reports.Heading("Available in Cushion over time in PLN")).ToBeVisibleAsync();
        await reports.ShowAsTableAsync();
        await Expect(Screen.Cells(reports.TableRow("Today")).Nth(1)).ToHaveTextAsync("11 780,00 PLN");
    }

    // The converted total with its rate date, and the PLN total beside it.
    private async Task ExpectTotalsAsync(OverviewPage overview)
    {
        await Expect(overview.Total("PLN")).ToHaveTextAsync(Rates.OverviewTotal);
        await Expect(overview.Main.GetByText($"Converted at the exchange rates of {ScenarioMonths.Text(Rates.CurrentRateDay)}.")).ToBeVisibleAsync();
        await Expect(overview.CurrencyTotal("Polish złoty (PLN)")).ToHaveTextAsync("14 580,00 PLN");
    }

    private async Task ClosingJournalAsync()
    {
        var m2 = months.M2;
        var m1 = months.M1;
        var today = months.Today;
        // Date, type, amount and the bucket or the sides.
        (DateOnly Date, string Type, string Amount, string? Line)[] moneyMoved =
        [
            (m2.First, "Opening balance", "+10 000,00 PLN", "Cushion"),
            (m2.First, "Opening balance", "+2 000,00 PLN", "Car"),
            (m2.First, "Opening balance", "+500,00 EUR", "Holiday"),
            (m2.Day(10), "Deposit", "+3 000,00 PLN", "Cushion"),
            (m2.Day(20), "Spend", "\u22121 200,00 PLN", "Cushion"),
            (m2.Day(15), "Deposit", "+500,00 PLN", "Car"),
            (m1.Day(15), "Deposit", "+300,00 PLN", "Car"),
            (m1.Day(10), "Borrow", "1 500,00 PLN", "Cushion \u2192 Outside the app"),
            (today, "Borrow", "500,00 PLN", "Cushion \u2192 Outside the app"),
            (today, "Repayment", "750,00 PLN", "Outside the app \u2192 Cushion"),
            (today, "Repayment", "250,00 PLN", "Outside the app \u2192 Cushion"),
            (today, "Adjustment", "\u221220,00 PLN", "Cushion"),
            (today, "Adjustment", "+5,00 EUR", "Unallocated (EUR)"),
            (today, "Deposit", "+200,00 PLN", "Car"),
            (today, "Repayment", "750,00 PLN", "Outside the app \u2192 Cushion"),
            (today, "Repayment", "50,00 PLN", "Outside the app \u2192 Cushion"),
        ];
        // A definition moves no money: no amount, and its line is not compared.
        (DateOnly Date, string Type, string Amount, string? Line)[] definitions =
        [
            (today, "Plan created", "", null),
            (today, "Plan created", "", null),
            (today, "Plan paused", "", null),
            (today, "Plan paused", "", null),
            (today, "Limit changed", "", null),
        ];

        var journal = new BucketsPage(Page);
        await journal.OpenAsync("Journal");
        await ExpectJournalAsync(journal, [.. moneyMoved, .. definitions]);

        // The switch asks the Api again: the request names the types, without those that move no money.
        var request = await Page.RunAndWaitForRequestAsync(
            () => Page.GetByRole(AriaRole.Switch, new() { Name = "Show entries that move no money", Exact = true }).UncheckAsync(),
            asked => asked.Url.Contains("/v1/journal?", StringComparison.Ordinal) && asked.Url.Contains("types=", StringComparison.Ordinal));
        var types = Uri.UnescapeDataString(Regex.Match(request.Url, "[?&]types=([^&]*)").Groups[1].Value).Split(',');
        types.ShouldContain("Deposit");
        foreach (var hidden in new[] { "PlanCreated", "PlanPaused", "LimitChanged", "BalanceObserved" })
        {
            types.ShouldNotContain(hidden);
        }

        await ExpectJournalAsync(journal, moneyMoved);
    }

    // Exactly these rows, in any order: the count first, which waits, and then each row's cells.
    private static async Task ExpectJournalAsync(BucketsPage journal, (DateOnly Date, string Type, string Amount, string? Line)[] expected)
    {
        await Expect(journal.DataRows).ToHaveCountAsync(expected.Length);
        var left = new List<(string Date, string Type, string Amount, string Line)>();
        foreach (var row in await journal.DataRows.AllAsync())
        {
            var cells = Screen.Cells(row);
            var entry = (await cells.Nth(1).InnerTextAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            // A definition has the "No money moved" label before its line.
            var line = entry.Skip(1).FirstOrDefault(text => text != "No money moved") ?? "";
            left.Add((Plain(await cells.Nth(0).InnerTextAsync()), entry[0], Plain(await cells.Nth(2).InnerTextAsync()), Plain(line)));
        }

        foreach (var (date, type, amount, line) in expected)
        {
            var found = left.FindIndex(row => row.Date == ScenarioMonths.Text(date) && row.Type == type && row.Amount == amount && (line is null || row.Line == line));
            (found >= 0).ShouldBeTrue($"the journal has no {type} of {ScenarioMonths.Text(date)}, '{amount}', {line}; rows not matched yet: {string.Join("; ", left)}");
            left.RemoveAt(found);
        }
    }

    // White space as Playwright's text assertions see it: every run, no-break spaces included, is one space.
    private static string Plain(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private async Task ClosingAccountsAsync()
    {
        var accounts = new AccountsPages(Page);
        await new BucketsPage(Page).OpenAccountsAsync();
        await Expect(accounts.AccountRow("Cash")).ToContainTextAsync("Spending");
        await Expect(accounts.AccountRow("Spare")).ToHaveCountAsync(0);

        await ExpectHistoryAsync(accounts, "Main", "13 580,00 PLN", "12 580,00 PLN");
        // Recorded in row 8 and again in row 19, which gives Cash the same balance.
        await ExpectHistoryAsync(accounts, "Cash", "1 000,00 PLN", "1 000,00 PLN");
        await ExpectHistoryAsync(accounts, "Euro", "505,00 EUR");

        await Page.GetByRole(AriaRole.Switch, new() { Name = "Show archived accounts", Exact = true }).CheckAsync();
        await Expect(accounts.AccountRow("Spare")).ToContainTextAsync("Archived");
        await ExpectHistoryAsync(accounts, "Spare");
    }

    // The balances of an account's history, newest first, all recorded today.
    private async Task ExpectHistoryAsync(AccountsPages accounts, string account, params string[] balances)
    {
        await accounts.Button($"Balance history of {account}").ClickAsync();
        var dialog = accounts.Dialog($"Balances recorded for {account}");
        if (balances.Length == 0)
        {
            await Expect(dialog.GetByText("No balance recorded yet", new() { Exact = true })).ToBeVisibleAsync();
        }
        else
        {
            var rows = dialog.GetByRole(AriaRole.List).GetByRole(AriaRole.Listitem);
            await Expect(rows).ToHaveCountAsync(balances.Length);
            var day = ScenarioMonths.Text(months.Today);
            for (var index = 0; index < balances.Length; index++)
            {
                var row = rows.Nth(index);
                await Expect(row.GetByText(day, new() { Exact = true })).ToBeVisibleAsync();
                await Expect(row.GetByText(balances[index], new() { Exact = true })).ToBeVisibleAsync();
                // A balance that counts, not a reversed one: it can still be reversed.
                await Expect(row.GetByRole(AriaRole.Button)).ToHaveAccessibleNameAsync($"Reverse the balance of {day}: {balances[index]}");
            }
        }

        await dialog.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).Last.ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
    }

    private async Task OfflineAsync()
    {
        Rates.RequireARateOfMForOffline(months);
        var end = months.M1.Last;
        // M-1's end and the seven days before it: the most an earlier rate may bridge (FxRateCoverage), so no other set can answer that day.
        var deleted = await App.RestartApiWithoutStoredRatesAsync(end.AddDays(-7), end, RateSource.Offline, TestContext.Current.CancellationToken);
        (deleted > 0).ShouldBeTrue("there were stored rates of M-1's end to delete");
        // A fresh load: nothing the pages read before is left.
        await Page.GotoAsync("");
        var overview = new OverviewPage(Page);
        await Expect(overview.Amount("Cushion")).ToHaveTextAsync("11 580,00 PLN", new() { Timeout = Screen.FirstLoad });

        // The current total: the newest stored rate, with its date.
        await ExpectTotalsAsync(overview);

        var reports = new ReportsPage(Page);
        await reports.OpenTabAsync("Net worth");
        // The chart leaves M-1 out and says why: M-2's point and today's stay.
        await Expect(ChartPoints(NetWorthChart())).ToHaveCountAsync(2);
        await Expect(reports.Main.GetByText(
            "A month without an exchange rate is a gap. The table says why and keeps each currency's own amount.",
            new() { Exact = true })).ToBeVisibleAsync();
        await reports.ShowAsTableAsync();
        await Expect(Screen.Cells(reports.TableRow(months.M1.Name))).ToHaveTextAsync(
            ["Not available", $"No exchange rate is known for {ScenarioMonths.Text(end)}.", "13 100,00 PLN", "500,00 EUR"]);
        // The other points stay.
        await Expect(Screen.Cells(reports.TableRow(months.M2.Name)).First).ToHaveTextAsync("16 300,00 PLN");
        await Expect(Screen.Cells(reports.TableRow("Today")).First).ToHaveTextAsync(Rates.OverviewTotal);

        var report = new MonthlyReportPage(Page);
        await report.OpenMonthAsync(months.M1, months.M);
        await Expect(report.Main.GetByText(
            $"No exchange rate is known for {ScenarioMonths.Text(end)}, so this total cannot be shown. The figures per currency below are complete.",
            new() { Exact = true })).ToBeVisibleAsync();
        await Expect(report.Start("PLN")).ToHaveTextAsync("14 300,00 PLN");
        await Expect(report.End("PLN", current: false)).ToHaveTextAsync("13 100,00 PLN");
        await Expect(report.End("EUR", current: false)).ToHaveTextAsync("500,00 EUR");
    }
}
