using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Reports;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;
using static FinTrack.Web.Tests.Reports.ReportTestSupport;

namespace FinTrack.Web.Tests.Reports;

/// <summary>
/// Net worth over time as the chart, table and CSV show it (plan 2 step 24). Known on 29 November 2026; every figure is invented.
/// </summary>
public class NetWorthViewTests
{
    private static NetWorthPointDto Point(YearMonth month, ConvertedTotalDto total, decimal pln = 100m, decimal eur = 20m) =>
        new(
            month,
            month == November ? KnownOn : month.Next().FirstDay.AddDays(-1),
            [new NetWorthAmountDto(Pln(pln), null), new NetWorthAmountDto(Eur(eur), null)],
            total);

    private static NetWorthHistoryDto History(YearMonth? firstEntry, params NetWorthPointDto[] points) =>
        new(KnownOn, points[0].Month, points[^1].Month, Currency.Pln, [Currency.Pln, Currency.Eur], points, firstEntry);

    // September is before the first entry; October has no rate; November is the current month and negative.
    private static NetWorthView View() => new(History(
        October.Previous(),
        Point(October.Previous().Previous(), Converted(0m, null), 0m, 0m),
        Point(October.Previous(), Converted(185.40m, new DateOnly(2026, 9, 30))),
        Point(October, Gap()),
        Point(November, Converted(-1250.50m, null), -1250.50m, 0m)));

    [Fact]
    public void MonthsBeforeTheFirstEntry_AreLeftOutOfChartTableAndCsvAlike()
    {
        var view = View();

        view.Points.Select(point => point.Month).ShouldBe([October.Previous(), October, November]);
        view.ChartValues.Length.ShouldBe(3);
        view.Labels(L, English).Length.ShouldBe(3);
        view.Rows(L, English).Count.ShouldBe(3);
        NetWorthCsv.Rows(view, L, new CsvWriter(English)).Skip(1).Select(row => row[0]).ShouldNotContain("2026-08");
        NetWorthCsv.FileName(view).ShouldBe("fintrack-net-worth-2026-09-2026-11.csv");
    }

    [Fact]
    public void WithoutAnEntry_ThereIsNothingToShow()
    {
        var view = new NetWorthView(History(null, Point(November, Converted(0m, null), 0m, 0m)));

        view.IsEmpty.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => NetWorthCsv.FileName(view));
    }

    [Fact]
    public void AMonthWithoutARate_IsAGap_AndNeverZero()
    {
        var view = View();

        view.ChartValues.ShouldBe([185.40d, null, -1250.50d]);
        view.HasGap.ShouldBeTrue();
        view.HasCurrentGap.ShouldBeFalse();
        view.HasChartValues.ShouldBeTrue();
        view.Tooltips(L, English)[1].ShouldBeEmpty();

        var row = view.Rows(L, English)[1];
        row.Total.ShouldBeNull();
        row.Note.ShouldBe($"No exchange rate is known for {new DateOnly(2026, 10, 31).ToString("d", English)}.");
        row.Own.ShouldBe([Pln(100m), Eur(20m)]);
    }

    [Fact]
    public void WhenOnlyTheCurrentMonthHasNoRate_ThereIsNothingToDraw_AndItIsSaidToBeToday()
    {
        var view = new NetWorthView(History(November, Point(November, Gap())));

        view.HasCurrentGap.ShouldBeTrue();
        view.HasChartValues.ShouldBeFalse();
    }

    [Fact]
    public void TheCurrentMonth_IsCalledToday_InTheChartAndTheTable()
    {
        var view = View();

        view.Labels(L, English).ShouldBe(["Sep 26", "Oct 26", "Today"]);
        view.Rows(L, English).Select(row => row.Month).ShouldBe(["September 2026", "October 2026", "Today"]);
        view.Tooltips(L, English)[2].ShouldBe("Today | \u2212PLN\u00a01,250.50");
    }

    [Fact]
    public void TheNotes_GiveTheRateDate_OrThatNothingWasConverted()
    {
        var rows = View().Rows(L, English);

        rows[0].Note.ShouldBe($"Rates of {new DateOnly(2026, 9, 30).ToString("d", English)}.");
        rows[2].Note.ShouldBe("No conversion needed.");
    }

    [Fact]
    public void TheCsv_HasATotalAndEachCurrencyPerMonth_WithTheReasonForAGap()
    {
        var rows = NetWorthCsv.Rows(View(), L, new CsvWriter(English));

        rows[0].ShouldBe(["Month", "Currency", "Item", "Day", "Amount", "Amount currency", "Rate date", "Note"]);
        rows[1].ShouldBe(["2026-09", "", "Net worth, all currencies converted", "2026-09-30", "185.40", "PLN", "2026-09-30", ""]);
        rows[2].ShouldBe(["2026-09", "PLN", "Net worth", "2026-09-30", "100.00", "PLN", "", ""]);
        rows[3].ShouldBe(["2026-09", "EUR", "Net worth", "2026-09-30", "20.00", "EUR", "", ""]);
        rows[4].ShouldBe(
        [
            "2026-10", "", "Net worth, all currencies converted", "2026-10-31", "", "PLN", "",
            "No exchange rate is known for this day, so this total cannot be given. The figures per currency are complete.",
        ]);
        rows[7].ShouldBe(["2026-11", "", "Net worth, all currencies converted", "2026-11-29", "-1250.50", "PLN", "", "No conversion needed."]);
        rows[^1].ShouldBe(["", "", "As known on", "2026-11-29", "", "", "", ""]);
        rows.Count.ShouldBe(11);
    }

    [Fact]
    public void TheCsvFile_FollowsTheOwnersSeparators()
    {
        static string File(NetWorthView view, System.Globalization.CultureInfo culture)
        {
            var url = NetWorthCsv.DataUrl(view, L, culture);
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(url[(url.IndexOf(',', StringComparison.Ordinal) + 1)..]));
        }

        File(View(), Polish).ShouldContain("2026-11;PLN;Net worth;2026-11-29;-1250,50;PLN;;\r\n");
        File(View(), English).ShouldContain("2026-11,PLN,Net worth,2026-11-29,-1250.50,PLN,,\r\n");
    }

    [Fact]
    public void TheTextAlternativeAndTheExport_NameTheMonthsShown()
    {
        var view = View();

        view.Description(L, English).ShouldContain("from September 2026 to November 2026");
        view.ExportName(L, English).ShouldBe("Export CSV for September 2026 to November 2026");
    }
}
