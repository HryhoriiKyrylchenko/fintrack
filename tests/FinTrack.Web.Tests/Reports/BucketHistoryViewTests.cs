using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Reports;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;
using static FinTrack.Web.Tests.Reports.ReportTestSupport;

namespace FinTrack.Web.Tests.Reports;

/// <summary>One bucket's history as the chart, table and CSV show it, and its bucket choice (plan 2 step 24). Every figure is invented.</summary>
public class BucketHistoryViewTests
{
    private static BucketHistoryPointDto Point(YearMonth month, decimal available = 0m, decimal deposits = 0m, decimal spends = 0m)
    {
        var zero = Pln(0m);
        return new BucketHistoryPointDto(
            month, month == November ? KnownOn : month.Next().FirstDay.AddDays(-1), Pln(available), Pln(available), zero, zero, Pln(deposits), Pln(spends),
            zero, zero, zero, zero, zero, zero, zero, zero);
    }

    private static BucketHistoryView View(params BucketHistoryPointDto[] points) =>
        new(new BucketHistoryDto(Guid.CreateVersion7(), Currency.Pln, KnownOn, points[0].Month, points[^1].Month, points), BucketKind.Savings);

    // August is empty; September had money in and out again (only movements); October is empty between.
    private static BucketHistoryView Gappy() => View(
        Point(new YearMonth(2026, 8)),
        Point(new YearMonth(2026, 9), deposits: 20m, spends: 20m),
        Point(October),
        Point(November, available: 1250.50m, deposits: 1250.50m));

    [Fact]
    public void LeadingEmptyMonths_AreLeftOutAlike_ButAnEmptyMonthBetweenStays()
    {
        var view = Gappy();

        view.Points.Select(point => point.Month).ShouldBe([new YearMonth(2026, 9), October, November]);
        view.ChartValues.ShouldBe([0d, 0d, 1250.50d]);
        view.Labels(L, English).ShouldBe(["Sep 26", "Oct 26", "Today"]);
        view.Points.Select(point => view.MonthName(point, L, English)).ShouldBe(["September 2026", "October 2026", "Today"]);
        BucketHistoryCsv.Rows(view, "Car", L, new CsvWriter(English)).Skip(1).Select(row => row[0]).Distinct()
            .ShouldBe(["2026-09", "2026-10", "2026-11", ""]);
        BucketHistoryCsv.FileName(view).ShouldBe("fintrack-bucket-history-2026-09-2026-11.csv");
    }

    [Fact]
    public void WithOnlyEmptyMonths_ThereIsNothing()
    {
        var view = View(Point(October), Point(November));

        view.IsEmpty.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => BucketHistoryCsv.FileName(view));
    }

    [Fact]
    public void TheGroups_HoldEveryFigureOfAPoint_Once()
    {
        var amounts = Enumerable.Range(1, 14).Select(number => Pln(number)).ToArray();
        var point = new BucketHistoryPointDto(
            November, KnownOn, amounts[0], amounts[1], amounts[2], amounts[3], amounts[4], amounts[5], amounts[6], amounts[7], amounts[8], amounts[9],
            amounts[10], amounts[11], amounts[12], amounts[13]);

        BucketHistoryView.Groups.SelectMany(group => group.Columns).Select(column => column.Of(point)).ShouldBe(amounts, ignoreOrder: true);
    }

    [Fact]
    public void AnInvestmentBucket_IsNamedInvested_AsOnItsOverviewCard()
    {
        var report = Gappy().Report;
        var savings = new BucketHistoryView(report, BucketKind.Savings);
        var investment = new BucketHistoryView(report, BucketKind.Investment);

        static string[] Names(BucketHistoryView view) => [.. view.ColumnGroups.SelectMany(group => group.Columns).Select(column => L[column.LabelKey].Value)];

        Names(savings)[0].ShouldBe("Available");
        Names(investment)[0].ShouldBe("Invested");
        Names(investment).Skip(1).ShouldBe(Names(savings).Skip(1));
        L[investment.TitleKey, "Coins", "PLN"].Value.ShouldBe("Invested in Coins over time in PLN");
        L[investment.RowsHintKey].Value.ShouldStartWith("Each row shows what was invested");
        investment.Description("Coins", L, English).ShouldStartWith("Line chart of what was invested in Coins");
        BucketHistoryCsv.Rows(investment, "Coins", L, new CsvWriter(English))[1][2].ShouldBe("Invested");
    }

    [Theory]
    [InlineData("pl-PL", "2026-11;PLN;Available;Car;2026-11-29;1250,50;PLN\r\n")]
    [InlineData("en-US", "2026-11,PLN,Available,Car,2026-11-29,1250.50,PLN\r\n")]
    public void TheCsv_FollowsTheOwnersSeparators(string culture, string line)
    {
        var writer = new CsvWriter(System.Globalization.CultureInfo.GetCultureInfo(culture));

        writer.Text(BucketHistoryCsv.Rows(Gappy(), "Car", L, writer)).ShouldContain(line);
    }

    private static BucketDto Bucket(string? name, BucketStatus status = BucketStatus.Active) =>
        new(Guid.CreateVersion7(), name, Currency.Pln, BucketKind.Savings, null, status, name is null ? BucketSystemRole.Unallocated : BucketSystemRole.None);

    [Fact]
    public void TheChoice_ListsActiveThenUnallocatedThenArchived_AndArchivedIsGrey()
    {
        var unallocated = Bucket(null);
        var old = Bucket("Old", BucketStatus.Archived);
        var car = Bucket("Car");

        var choices = BucketChoices.From([unallocated, old, car]);

        choices.All.Select(choice => choice.Name(L)).ShouldBe(["Car", "Unallocated (PLN)", "Old (archived)"]);
        choices.Colours.Of(old.Id).ShouldBe("#999999");
        choices.Resolve(old.Id)!.Id.ShouldBe(old.Id);
        choices.Resolve(null)!.Id.ShouldBe(car.Id);
        choices.Resolve(Guid.CreateVersion7())!.Id.ShouldBe(car.Id);
    }

    [Fact]
    public void WithoutAUserBucket_TheFirstChoiceIsShown_AndWithoutAnyBucket_None()
    {
        var unallocated = Bucket(null);

        BucketChoices.From([unallocated]).Resolve(null)!.Id.ShouldBe(unallocated.Id);
        BucketChoices.From([]).Resolve(null).ShouldBeNull();
    }
}
