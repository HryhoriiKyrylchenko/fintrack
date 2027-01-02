using System.Text.Json;
using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Scenario;

/// <summary>Rows 1 to 11, those of stage 2a.</summary>
public sealed partial class Phase2Scenario
{
    private const string Euro = "Euro (EUR)";

    private async Task Row1Async()
    {
        var buckets = new BucketsPage(Page);
        await buckets.OpenBucketsAsync();
        await buckets.CreateBucketAsync("Cushion");
        await buckets.CreateBucketAsync("Car");
        await buckets.CreateBucketAsync("Holiday", Euro);
        await Expect(buckets.DataRows).ToHaveCountAsync(3);
        foreach (var (name, currency) in new[] { ("Cushion", "PLN"), ("Car", "PLN"), ("Holiday", "EUR") })
        {
            var cells = Screen.Cells(buckets.DataRows.Filter(new() { HasText = name }));
            await Expect(cells.Nth(0)).ToHaveTextAsync(name);
            await Expect(cells.Nth(1)).ToHaveTextAsync(currency);
            await Expect(cells.Nth(2)).ToHaveTextAsync("Savings");
        }

        await buckets.OpenAccountsAsync();
        await buckets.CreateAccountAsync("Main", "Bank account");
        await buckets.CreateAccountAsync("Cash", "Cash");
        await buckets.CreateAccountAsync("Euro", "Bank account", Euro);
        await buckets.CreateAccountAsync("Spare", "Bank account");
        await Expect(buckets.DataRows).ToHaveCountAsync(4);
        foreach (var (name, currency, kind) in new[] { ("Main", "PLN", "Bank account"), ("Cash", "PLN", "Cash"), ("Euro", "EUR", "Bank account"), ("Spare", "PLN", "Bank account") })
        {
            // By the row's own button: "Cash" is also a kind, and "Euro" a part of other texts.
            var row = buckets.DataRows.Filter(new() { Has = Page.GetByRole(AriaRole.Button, new() { Name = $"Balance history of {name}", Exact = true }) });
            await Expect(Screen.Cells(row).Nth(1)).ToHaveTextAsync(currency);
            await Expect(Screen.Cells(row).Nth(2)).ToHaveTextAsync(kind);
        }
    }

    private async Task Row2Async()
    {
        var entry = new EntryForm(Page);
        foreach (var (bucket, currency, amount) in new[] { ("Cushion", "PLN", "10000,00"), ("Car", "PLN", "2000,00"), ("Holiday", "EUR", "500,00") })
        {
            await entry.OpenFromOverviewAsync();
            await entry.KindAsync("Opening balance");
            await entry.ChooseAsync("Bucket", $"{bucket} · {currency}");
            await entry.AmountAsync($"Amount in {currency}", amount);
            await entry.PickDateAsync("Date", months.M2.First);
            await entry.SaveAsync("Opening balance saved:");
        }

        var overview = new OverviewPage(Page);
        await overview.OpenOverviewAsync();
        await Expect(overview.Amount("Cushion")).ToHaveTextAsync("10 000,00 PLN");
        await Expect(overview.Amount("Car")).ToHaveTextAsync("2 000,00 PLN");
        await Expect(overview.Amount("Holiday")).ToHaveTextAsync("500,00 EUR");
    }

    private async Task Row3Async()
    {
        var entry = new EntryForm(Page);
        await entry.OpenFromOverviewAsync();
        await entry.ChooseAsync("Bucket", "Cushion · PLN");
        await entry.AmountAsync("Amount in PLN", "3000,00");
        await entry.PickDateAsync("Date", months.M2.Day(10));
        await entry.SaveAsync("Deposit saved:");

        await entry.OpenFromOverviewAsync();
        await entry.KindAsync("Spend");
        await entry.ChooseAsync("Bucket", "Cushion · PLN");
        await entry.AmountAsync("Amount in PLN", "1200,00");
        await entry.PickDateAsync("Date", months.M2.Day(20));
        await entry.SaveAsync("Spend saved:");

        var plans = new PlansPages(Page);
        await plans.OpenPlansAsync();
        await plans.CreateAsync("Car", "500,00", months.M2);
        await plans.CreateAsync("Holiday", "100,00", months.M2);

        await DepositToCarsPlanAsync("500,00", months.M2.Day(15));
        await DepositToCarsPlanAsync("300,00", months.M1.Day(15));

        await plans.OpenPlansAsync();
        var car = Screen.Cells(plans.PlanRow("Car"));
        await Expect(car.Nth(1)).ToHaveTextAsync("700,00 PLN");
        // The label and the amount, and nothing before the amount's first digit.
        await Expect(car.Nth(2)).ToHaveTextAsync(new Regex(@"^\s*Shortfall\s*200,00\sPLN\s*$"));
    }

    private async Task DepositToCarsPlanAsync(string amount, DateOnly date)
    {
        var entry = new EntryForm(Page);
        await entry.OpenFromOverviewAsync();
        await entry.ChooseAsync("Bucket", "Car · PLN");
        await entry.ChooseAsync("Plan", $"Car: 500,00 PLN a month from {months.M2.Name}");
        await entry.AmountAsync("Amount in PLN", amount);
        await entry.PickDateAsync("Date", date);
        await entry.SaveAsync("Deposit saved:");
    }

    private async Task Row4Async()
    {
        var report = new MonthlyReportPage(Page);
        await report.OpenMonthAsync(months.M2, months.M);

        await Expect(report.Line("PLN", "Income (deposits)")).ToHaveTextAsync("3 500,00 PLN");
        await Expect(report.Line("PLN", "Opening balances")).ToHaveTextAsync("12 000,00 PLN");
        await Expect(report.Line("PLN", "Spends")).ToHaveTextAsync("1 200,00 PLN");
        var car = report.PlanCells("PLN", "Car");
        await Expect(car.Nth(1)).ToHaveTextAsync("500,00 PLN");
        await Expect(car.Nth(2)).ToHaveTextAsync("500,00 PLN");
        await Expect(car.Nth(4)).ToHaveTextAsync("0,00 PLN");
        await Expect(report.Start("PLN")).ToHaveTextAsync("0,00 PLN");
        await Expect(report.End("PLN", current: false)).ToHaveTextAsync("14 300,00 PLN");

        await Expect(report.Line("EUR", "Opening balances")).ToHaveTextAsync("500,00 EUR");
        var holiday = report.PlanCells("EUR", "Holiday");
        await Expect(holiday.Nth(1)).ToHaveTextAsync("100,00 EUR");
        await Expect(holiday.Nth(4)).ToHaveTextAsync("100,00 EUR");
    }

    private async Task Row5Async()
    {
        await BorrowFromCushionAsync("1500,00", months.M1.Day(10));

        var report = new MonthlyReportPage(Page);
        await report.OpenMonthAsync(months.M1, months.M);
        await Expect(report.Line("PLN", "Income (deposits)")).ToHaveTextAsync("300,00 PLN");
        await Expect(report.Line("PLN", "Loans opened")).ToHaveTextAsync("1 500,00 PLN");
        await Expect(report.PlanCells("PLN", "Car").Nth(4)).ToHaveTextAsync("200,00 PLN");
        await Expect(report.Start("PLN")).ToHaveTextAsync("14 300,00 PLN");
        await Expect(report.End("PLN", current: false)).ToHaveTextAsync("13 100,00 PLN");
        await Expect(report.Change("PLN")).ToHaveTextAsync("\u22121 200,00 PLN");
        await Expect(report.PlanCells("EUR", "Holiday").Nth(4)).ToHaveTextAsync("200,00 EUR");
    }

    /// <summary>A loan from Cushion to outside the app, on <paramref name="date"/> or today.</summary>
    private async Task BorrowFromCushionAsync(string amount, DateOnly? date = null)
    {
        var entry = new EntryForm(Page);
        await entry.OpenFromOverviewAsync();
        await entry.KindAsync("Borrow");
        await entry.ChooseAsync("Borrow from", "Cushion · PLN");
        await entry.ChooseAsync("Money goes to", "Outside the app");
        await entry.AmountAsync("Amount borrowed in PLN", amount);
        if (date is { } day)
        {
            await entry.PickDateAsync("Date", day);
        }

        await entry.SaveAsync("Loan saved:");
    }

    private async Task Row6Async()
    {
        var before = await JournalAsync();

        var plans = new PlansPages(Page);
        await plans.OpenPlansAsync();
        await plans.OpenPauseAsync();
        await Expect(Page.GetByRole(AriaRole.Checkbox, new() { Checked = true })).ToHaveCountAsync(2);
        await plans.PickMonthAsync("First paused month", months.M1);
        await plans.ReviewSkipAsync();
        await plans.Button("Pause these plans").ClickAsync();

        var refusal = Page.GetByRole(AriaRole.Alert);
        await Expect(refusal.GetByRole(AriaRole.Paragraph).Nth(0)).ToHaveTextAsync($"Nothing was written. Refused for Car: 500,00 PLN a month from {months.M2.Name}.");
        await Expect(refusal.GetByRole(AriaRole.Paragraph).Nth(1)).ToHaveTextAsync(
            $"This would change what the plan asked for in {months.M1.Name}, which has already passed. Changes can start in the current month at the earliest.");
        (await JournalAsync()).Select(entry => entry.Id).ShouldBe(before.Select(entry => entry.Id), "a refused pause writes nothing");

        // From M to M.
        await plans.Button("Back").ClickAsync();
        await plans.PickMonthAsync("First paused month", months.M);
        await Page.GetByRole(AriaRole.Switch, new() { Name = "Until changed", Exact = true }).UncheckAsync();
        await Expect(plans.Select("Last paused month")).ToHaveValueAsync(months.M.Name);
        await plans.ReviewSkipAsync();
        await plans.Button("Pause these plans").ClickAsync();
        await plans.SavedAsync("Plans paused.");

        var added = (await JournalAsync()).Where(entry => before.All(old => old.Id != entry.Id)).ToList();
        added.Select(entry => entry.Type).ShouldBe(["PlanPaused", "PlanPaused"], "the pause writes two entries");
        added[0].GroupId.ShouldNotBeNull("the two entries are one group");
        added[1].GroupId.ShouldBe(added[0].GroupId, "the two entries are one group");

        foreach (var bucket in new[] { "Car", "Holiday" })
        {
            await plans.OpenPlansAsync();
            await plans.OpenDetailsAsync(bucket);
            await Expect(Screen.Cells(plans.Rows("This month")).Last).ToHaveTextAsync("Skipped - end stays");
            await Expect(Screen.Cells(plans.Rows("This month")).First).ToContainTextAsync(months.M.Name);
        }
    }

    /// <summary>
    /// The journal's entries, newest first, read from the Api: no page shows which entries are one group. Nothing is written this way.
    /// </summary>
    private async Task<IReadOnlyList<(Guid Id, string Type, Guid? GroupId)>> JournalAsync()
    {
        using var answer = JsonDocument.Parse(await App.Api.GetStringAsync("journal?limit=100", TestContext.Current.CancellationToken));
        var page = answer.RootElement;
        (page.TryGetProperty("nextCursor", out var cursor) && cursor.ValueKind != JsonValueKind.Null).ShouldBeFalse("the journal fits one page");
        return [.. page.GetProperty("entries").EnumerateArray().Select(entry => (
            entry.GetProperty("id").GetGuid(),
            entry.GetProperty("type").GetString()!,
            entry.TryGetProperty("groupId", out var group) && group.ValueKind != JsonValueKind.Null ? group.GetGuid() : (Guid?)null))];
    }

    private async Task Row7Async()
    {
        await BorrowFromCushionAsync("500,00");

        var loans = new LoansPage(Page);
        await loans.OpenLoansAsync();
        await Expect(loans.RepayAll("Cushion")).ToHaveAccessibleNameAsync("Repay all loans of Cushion, 2 000,00 PLN still owed");
        await loans.RepayAll("Cushion").ClickAsync();
        await Expect(loans.Heading("Allocate a payment")).ToBeVisibleAsync();
        await Expect(loans.Select("Paid from")).ToHaveValueAsync("Outside the app");
        await loans.PreviewAsync("Payment amount in PLN", "1000,00");

        // The proposal lists each loan under the lender's line: loan, still owed, proposed.
        var older = ScenarioMonths.Text(months.M1.Day(10));
        var newer = ScenarioMonths.Text(months.Today);
        await Expect(Screen.Cells(loans.Rows($"Outside the app: 1 500,00 PLN, {older}")).Nth(2)).ToHaveTextAsync("750,00 PLN");
        await Expect(Screen.Cells(loans.Rows($"Outside the app: 500,00 PLN, {newer}")).Nth(2)).ToHaveTextAsync("250,00 PLN");
        await loans.ConfirmSplitAsync();

        await loans.OpenLoansAsync();
        await Expect(Screen.Cells(loans.LoanRow(older)).Nth(3)).ToHaveTextAsync("750,00 PLN");
        await Expect(Screen.Cells(loans.LoanRow(newer)).Nth(3)).ToHaveTextAsync("250,00 PLN");

        var overview = new OverviewPage(Page);
        await overview.OpenOverviewAsync();
        await Expect(overview.Amount("Cushion")).ToHaveTextAsync("10 800,00 PLN");
    }

    private async Task Row8Async()
    {
        var accounts = new AccountsPages(Page);
        await accounts.RecordTodayAsync(("Main", "PLN", "12580,00"), ("Cash", "PLN", "1000,00"), ("Euro", "EUR", "505,00"));
        await accounts.OpenReconcileAsync();

        await Expect(accounts.TotalLine("PLN", "Difference")).ToHaveTextAsync("Not available");
        await Expect(accounts.Currency("PLN").GetByRole(AriaRole.Status)).ToHaveTextAsync(
            $"Spare has no balance recorded on or before {ScenarioMonths.Text(months.Today)}. Record its balance, or archive it if it is closed.");
        await Expect(accounts.Total("EUR", "In buckets")).ToHaveTextAsync("500,00 EUR");
        await Expect(accounts.Total("EUR", "In accounts")).ToHaveTextAsync("505,00 EUR");
        await Expect(accounts.Total("EUR", "Difference")).ToHaveTextAsync("+5,00 EUR");
    }

    private async Task Row9Async()
    {
        var buckets = new BucketsPage(Page);
        await buckets.OpenAccountsAsync();
        await buckets.ArchiveAccountAsync("Spare");

        var accounts = new AccountsPages(Page);
        await accounts.OpenReconcileAsync();
        await Expect(accounts.Total("PLN", "In buckets")).ToHaveTextAsync("13 600,00 PLN");
        await Expect(accounts.Total("PLN", "In accounts")).ToHaveTextAsync("13 580,00 PLN");
        await Expect(accounts.Total("PLN", "Difference")).ToHaveTextAsync("\u221220,00 PLN");

        await accounts.Resolve("PLN").ClickAsync();
        await Expect(accounts.Heading("Resolve with an adjustment")).ToBeVisibleAsync();
        var form = accounts.Main;
        await Expect(Screen.Term(form, "Direction")).ToHaveTextAsync("Decrease");
        await Expect(Screen.Term(form, "Amount")).ToHaveTextAsync("20,00 PLN");
        await Expect(accounts.Select("Bucket")).ToHaveValueAsync("");
    }

    private async Task Row10Async()
    {
        var accounts = new AccountsPages(Page);
        var entry = new EntryForm(Page);
        var note = $"Reconciliation on {ScenarioMonths.Text(months.Today)}";

        await accounts.OpenReconcileAsync();
        await accounts.Resolve("PLN").ClickAsync();
        await Expect(entry.TextBox("Reason")).ToHaveValueAsync(note);
        await entry.ChooseAsync("Bucket", "Cushion · PLN");
        await entry.SaveAsync("Adjustment saved:");

        await accounts.OpenReconcileAsync();
        await accounts.Resolve("EUR").ClickAsync();
        var form = accounts.Main;
        await Expect(Screen.Term(form, "Direction")).ToHaveTextAsync("Increase");
        await Expect(Screen.Term(form, "Amount")).ToHaveTextAsync("5,00 EUR");
        await Expect(entry.Select("Bucket")).ToHaveValueAsync("Unallocated (EUR)");
        await Expect(entry.TextBox("Reason")).ToHaveValueAsync(note);
        await entry.SaveAsync("Adjustment saved:");

        await accounts.OpenReconcileAsync();
        await Expect(accounts.Total("PLN", "Difference")).ToHaveTextAsync("0,00 PLN");
        await Expect(accounts.Total("EUR", "Difference")).ToHaveTextAsync("0,00 EUR");

        var overview = new OverviewPage(Page);
        await overview.OpenOverviewAsync();
        await Expect(overview.Amount("Unallocated (EUR)")).ToHaveTextAsync("5,00 EUR");
        // Row 9's "Unallocated (PLN) holds nothing": no such bucket has ever held anything.
        await Expect(overview.Heading("Unallocated (PLN)")).ToHaveCountAsync(0);
    }

    private async Task Row11Async()
    {
        var report = new MonthlyReportPage(Page);
        await report.OpenMonthAsync(months.M, months.M);

        await Expect(report.Line("PLN", "Income (deposits)")).ToHaveTextAsync("0,00 PLN");
        await Expect(report.Line("PLN", "Spends")).ToHaveTextAsync("0,00 PLN");
        await Expect(report.Line("PLN", "Adjustments down")).ToHaveTextAsync("20,00 PLN");
        await Expect(report.Line("PLN", "Loans opened")).ToHaveTextAsync("500,00 PLN");
        await Expect(report.Line("PLN", "Loans repaid")).ToHaveTextAsync("1 000,00 PLN");
        var car = report.PlanCells("PLN", "Car");
        await Expect(car.Nth(1)).ToHaveTextAsync("0,00 PLN");
        await Expect(car.Nth(4)).ToHaveTextAsync("200,00 PLN");
        await Expect(car.Nth(5)).ToHaveTextAsync("Skipped - end stays");
        await Expect(report.Start("PLN")).ToHaveTextAsync("13 100,00 PLN");
        await Expect(report.End("PLN", current: true)).ToHaveTextAsync("13 580,00 PLN");
        await Expect(report.Change("PLN")).ToHaveTextAsync("+480,00 PLN");
        await Expect(report.Line("EUR", "Adjustments up")).ToHaveTextAsync("5,00 EUR");

        var csv = MonthlyReportPage.ReadCsv(await report.ExportAsync(months.M), ';');
        csv[0].ShouldBe(["Month", "Currency", "Item", "Bucket", "Day", "Amount", "Amount currency", "Rate date", "Note"]);
        foreach (var (currency, item, bucket, amount) in new[]
        {
            ("PLN", "Income (deposits)", "", "0,00"),
            ("PLN", "Spends", "", "0,00"),
            ("PLN", "Adjustments down", "", "20,00"),
            ("PLN", "Loans opened", "", "500,00"),
            ("PLN", "Loans repaid", "", "1000,00"),
            ("PLN", "Plan: accrued", "Car", "0,00"),
            ("PLN", "Plan: shortfall carried over", "Car", "200,00"),
            ("PLN", "Net worth at the start", "", "13100,00"),
            ("PLN", "Net worth at the end", "", "13580,00"),
            ("PLN", "Change in net worth", "", "480,00"),
            ("EUR", "Adjustments up", "", "5,00"),
        })
        {
            var rows = csv.Where(row => row[1] == currency && row[2] == item && row[3] == bucket).ToList();
            rows.Count.ShouldBe(1, $"CSV rows for {currency} {item} {bucket}");
            (rows[0][5], rows[0][6]).ShouldBe((amount, currency), $"CSV amount of {currency} {item} {bucket}");
        }
    }
}
