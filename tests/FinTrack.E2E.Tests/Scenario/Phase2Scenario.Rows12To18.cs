using System.Globalization;
using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Harness;
using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Scenario;

/// <summary>Rows 12 to 18: the reports, the goal and the payments by priority.</summary>
public sealed partial class Phase2Scenario
{
    private ScenarioRates Rates => new(App.Rates);

    private async Task Row12Async()
    {
        var reports = new ReportsPage(Page);
        await reports.OpenTabAsync("Net worth");
        await Expect(reports.Heading("Net worth over time in PLN")).ToBeVisibleAsync();

        var chart = NetWorthChart();
        var points = ChartPoints(chart);
        await Expect(points).ToHaveCountAsync(3);
        await WaitForMeasuredAxisAsync(chart, points);
        var expected = new[] { $"{ShortName(months.M2)} | 16 300,00 PLN", $"{ShortName(months.M1)} | 15 200,00 PLN", $"Today | {Rates.CurrentNetWorth}" };
        for (var index = 0; index < expected.Length; index++)
        {
            await points.Nth(index).HoverAsync();
            await Expect(chart.GetByText(expected[index])).ToBeVisibleAsync();
        }

        await reports.ShowAsTableAsync();
        await Expect(reports.TableRows).ToHaveCountAsync(3);
        foreach (var (month, total, rateDay, pln, eur) in new[]
        {
            (months.M2.Name, "16 300,00 PLN", SuiteRates.RateDay(months.M2.Last), "14 300,00 PLN", "500,00 EUR"),
            (months.M1.Name, "15 200,00 PLN", SuiteRates.RateDay(months.M1.Last), "13 100,00 PLN", "500,00 EUR"),
            ("Today", Rates.CurrentNetWorth, Rates.CurrentRateDay, "13 580,00 PLN", "505,00 EUR"),
        })
        {
            await Expect(Screen.Cells(reports.TableRow(month))).ToHaveTextAsync([total, $"Rates of {ScenarioMonths.Text(rateDay)}.", pln, eur]);
        }
    }

    private ILocator NetWorthChart() => Page.GetByRole(AriaRole.Img, new()
    {
        Name = $"Line chart of net worth at the end of each month in PLN, from {months.M2.Name} to {months.M.Name}. Show as table gives every figure.",
        Exact = true,
    });

    // The chart's points: each has a marker and, over it, an invisible circle that takes the pointer and shows the month and the
    // converted total. An SVG shape has no role or name to find it by; the pointer's circle is the one with an opacity, whatever its value
    // (hovering changes it).
    private static ILocator ChartPoints(ILocator chart) => chart.Locator("circle[opacity]");

    // MudBlazor draws an axis chart, measures its Y axis labels and, about 200 ms later, draws it again with room for them, which moves
    // every point but the last to the right. A point hovered before that leaves the pointer behind and loses its tooltip. So wait until
    // the first point stands where the labels put it: their width and 10 beside them, and never less than 30.
    private static async Task WaitForMeasuredAxisAsync(ILocator chart, ILocator points)
    {
        var labels = await chart.Locator("g.mud-charts-yaxis").EvaluateAsync<double>("axis => axis.getBBox().width");
        var left = Math.Max(Math.Ceiling(labels) + 10, 30);
        await Expect(points.First).ToHaveAttributeAsync("cx", left.ToString(CultureInfo.InvariantCulture));
    }

    // As the chart labels a month: "Oct 26".
    private static string ShortName(ScenarioMonth month) => month.First.ToString("MMM yy", CultureInfo.InvariantCulture);

    private async Task Row13Async()
    {
        var reports = new ReportsPage(Page);
        await reports.OpenTabAsync("Plan versus actual");
        await reports.ChooseAsync("Show", "Car (PLN)");
        await reports.ShowAsTableAsync();
        await Expect(Screen.Cells(reports.TableRow(months.M2.Name))).ToHaveTextAsync(["500,00 PLN", "500,00 PLN"]);
        await Expect(Screen.Cells(reports.TableRow(months.M1.Name))).ToHaveTextAsync(["500,00 PLN", "300,00 PLN"]);
        await Expect(Screen.Cells(reports.TableRow("Today"))).ToHaveTextAsync(["0,00 PLN", "0,00 PLN"]);
    }

    private async Task Row14Async()
    {
        var reports = new ReportsPage(Page);
        await reports.OpenTabAsync("Bucket history");
        await reports.ChooseAsync("Bucket", "Car");
        await Expect(reports.Heading("Available in Car over time in PLN")).ToBeVisibleAsync();
        await reports.ShowAsTableAsync();
        await Expect(Screen.Cells(reports.TableRow(months.M2.Name)).First).ToHaveTextAsync("2 500,00 PLN");
        await Expect(Screen.Cells(reports.TableRow(months.M1.Name)).First).ToHaveTextAsync("2 800,00 PLN");
        await Expect(Screen.Cells(reports.TableRow("Today")).First).ToHaveTextAsync("2 800,00 PLN");
    }

    private async Task Row15Async()
    {
        var reports = new ReportsPage(Page);
        await reports.OpenTabAsync("Allocation");
        await Expect(reports.Heading("Allocation between buckets in PLN")).ToBeVisibleAsync();
        // The donut's legend names the grey slice.
        await Expect(reports.Main.GetByText("Unallocated", new() { Exact = true })).ToBeVisibleAsync();

        await reports.ShowAsTableAsync();
        await Expect(reports.TableRows).ToHaveCountAsync(4);
        var (holiday, unallocated) = Rates.AllocationConverted;
        var shares = Rates.AllocationShares;
        var day = ScenarioMonths.Text(Rates.CurrentRateDay);
        var sum = 0m;
        foreach (var (bucket, own, converted, rateDate, share) in new[]
        {
            ("Cushion", "10 780,00 PLN", "10 780,00 PLN", "", shares.Cushion),
            ("Car", "2 800,00 PLN", "2 800,00 PLN", "", shares.Car),
            ("Holiday", "500,00 EUR", holiday, day, shares.Holiday),
            ("Unallocated (EUR)", "5,00 EUR", unallocated, day, shares.Unallocated),
        })
        {
            var cells = Screen.Cells(reports.TableRow(bucket));
            await Expect(cells.Nth(0)).ToHaveTextAsync(own);
            await Expect(cells.Nth(1)).ToHaveTextAsync(converted);
            await Expect(cells.Nth(2)).ToHaveTextAsync(rateDate);
            await Expect(cells.Nth(3)).ToHaveTextAsync(new Regex($@"^\s*{share}\s?%\s*$"));
            var shown = (await cells.Nth(3).InnerTextAsync()).Replace("%", "", StringComparison.Ordinal).Trim().Replace(',', '.');
            sum += decimal.Parse(shown, CultureInfo.InvariantCulture);
        }

        sum.ShouldBe(100m, "the shares shown add up to 100 %");
    }

    private async Task Row16Async()
    {
        await new BucketsPage(Page).SetLimitAsync("Car", "5000,00", months.M.Plus(10));

        var overview = new OverviewPage(Page);
        await overview.OpenOverviewAsync();
        var car = overview.Card("Car");
        await Expect(overview.Amount("Car")).ToHaveTextAsync("2 800,00 PLN");
        await Expect(car).ToContainTextAsync($"200,00 PLN a month to reach 5 000,00 PLN by {months.M.Plus(10).Name}");
        await Expect(car).ToContainTextAsync($"On track for {months.M.Plus(4).Name}");
        await Expect(car).ToContainTextAsync("Due by plans: 200,00 PLN");
    }

    /// <summary>"Allocate a payment" from outside the app, up to the Api's proposal by priority.</summary>
    private async Task<LoansPage> ProposeAsync(string amount)
    {
        var overview = new OverviewPage(Page);
        await overview.OpenOverviewAsync();
        await overview.Link("Allocate a payment").ClickAsync();
        // The same page and the same confirmation as "Repay all loans".
        var allocate = new LoansPage(Page);
        await Expect(allocate.Heading("Allocate a payment")).ToBeVisibleAsync();
        await allocate.ChooseAsync("Paid from", "Outside the app");
        await Expect(allocate.Select("Currency")).ToHaveValueAsync("Polish złoty (PLN)");
        await allocate.TextBox("Payment amount in PLN").FillAsync(amount);
        await allocate.Button("Propose for me").ClickAsync();
        await Expect(allocate.Heading("Proposed split")).ToBeVisibleAsync();
        return allocate;
    }

    private async Task Row17Async()
    {
        var buckets = new BucketsPage(Page);
        await buckets.SetPriorityAsync("Car", "1");
        await buckets.SetPriorityAsync("Cushion", "2");
        var before = await JournalAsync();

        var allocate = await ProposeAsync("1000,00");
        var older = ScenarioMonths.Text(months.M1.Day(10));
        var newer = ScenarioMonths.Text(months.Today);
        // Goes to, asked, proposed, why.
        await Expect(Screen.Cells(allocate.Rows("Plan: Car")).Nth(2)).ToHaveTextAsync("200,00 PLN");
        await Expect(Screen.Cells(allocate.Rows($"1 500,00 PLN, {older}")).Nth(2)).ToHaveTextAsync("750,00 PLN");
        await Expect(Screen.Cells(allocate.Rows($"500,00 PLN, {newer}")).Nth(2)).ToHaveTextAsync("50,00 PLN");
        await Expect(allocate.Main.GetByText("The lines use the whole payment.")).ToBeVisibleAsync();
        await allocate.ConfirmSplitAsync();

        var added = (await JournalAsync()).Where(entry => before.All(old => old.Id != entry.Id)).ToList();
        added.Select(entry => entry.Type).Order().ToList().ShouldBe(["Deposit", "Repayment", "Repayment"], "the payment writes three entries");
        added[0].GroupId.ShouldNotBeNull("the three entries are one group");
        added.Select(entry => entry.GroupId).Distinct().Count().ShouldBe(1, "the three entries are one group");
    }

    private async Task Row18Async()
    {
        await new BucketsPage(Page).SetPriorityAsync("Cushion", "1");
        var before = await JournalAsync();

        var allocate = await ProposeAsync("100,00");
        var newer = ScenarioMonths.Text(months.Today);
        await Expect(Screen.Cells(allocate.Rows($"500,00 PLN, {newer}")).Nth(2)).ToHaveTextAsync("100,00 PLN");
        await Expect(allocate.Rows("Plan: Car")).ToHaveCountAsync(0);
        await Expect(allocate.Main.GetByText("The lines use the whole payment.")).ToBeVisibleAsync();

        // Cancelled: the summary is looked at, left with "Back", and never confirmed.
        await allocate.Button("Review the summary").ClickAsync();
        await Expect(allocate.Heading("Check before saving")).ToBeVisibleAsync();
        await allocate.Button("Back").ClickAsync();
        await Expect(allocate.Heading("Proposed split")).ToBeVisibleAsync();
        await new OverviewPage(Page).OpenOverviewAsync();

        (await JournalAsync()).Select(entry => entry.Id).ShouldBe(before.Select(entry => entry.Id), "a cancelled payment writes nothing");
    }
}
