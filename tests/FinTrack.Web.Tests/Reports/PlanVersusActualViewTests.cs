using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Reports;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;
using static FinTrack.Web.Tests.Reports.ReportTestSupport;

namespace FinTrack.Web.Tests.Reports;

/// <summary>Plan versus actual as the chart, table and CSV show it (plan 2 step 24). Every figure is invented.</summary>
public class PlanVersusActualViewTests
{
    private static readonly Guid Holiday = Guid.CreateVersion7();

    private static PlanVersusActualPointDto[] Points(int months, decimal accrued, decimal contributed, Currency currency) =>
    [
        .. Enumerable.Range(0, months).Select(index => new PlanVersusActualPointDto(
            November.AddMonths(index + 1 - months), Money.From(accrued, currency), Money.From(contributed, currency))),
    ];

    private static PlanVersusActualView View(int months = 2, bool withHoliday = true) => new(new PlanVersusActualDto(
        KnownOn,
        November.AddMonths(1 - months),
        November,
        withHoliday ? [new PlanVersusActualBucketDto(Holiday, "Holiday", Currency.Eur, Points(months, 50m, 40m, Currency.Eur))] : [],
        [
            new PlanVersusActualCurrencyDto(Currency.Pln, Points(months, 500m, 1300.50m, Currency.Pln)),
            new PlanVersusActualCurrencyDto(Currency.Eur, Points(months, 90m, 80m, Currency.Eur)),
        ]));

    [Fact]
    public void TheSeries_AreEachCurrencysTotalThenEachBucket()
    {
        var view = View();

        view.Choices.Select(choice => view.ChoiceName(choice, L)).ShouldBe(["All plans in PLN", "All plans in EUR", "Holiday (EUR)"]);
        view.Resolve(null).ShouldBe(new PlanSeriesChoice(null, Currency.Pln));
    }

    [Fact]
    public void AChosenSeries_IsKeptWhileTheReportHasIt_AndResetOtherwise()
    {
        var holiday = new PlanSeriesChoice(Holiday, Currency.Eur);

        View(months: 24).Resolve(holiday).ShouldBe(holiday);
        View(withHoliday: false).Resolve(holiday).ShouldBe(new PlanSeriesChoice(null, Currency.Pln));
    }

    [Fact]
    public void WithoutAnyPlan_ThereIsNothing()
    {
        var view = new PlanVersusActualView(new PlanVersusActualDto(KnownOn, October, November, [], []));

        view.IsEmpty.ShouldBeTrue();
        view.IsTooLongForPhone.ShouldBeFalse();
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(12, false)]
    [InlineData(13, true)]
    [InlineData(24, true)]
    public void APhone_ShowsTheTable_ForMoreThanTwelveMonths(int months, bool tooLong) =>
        View(months).IsTooLongForPhone.ShouldBe(tooLong);

    [Fact]
    public void TheChartAndTable_ShowTheChosenSeries()
    {
        var view = View();
        var holiday = new PlanSeriesChoice(Holiday, Currency.Eur);

        view.PlannedValues(holiday).ShouldBe([50d, 50d]);
        view.ContributedValues(holiday).ShouldBe([40d, 40d]);
        view.Labels(holiday, L, English).ShouldBe(["Oct 26", "Today"]);
        view.Rows(holiday, L, English)[1].ShouldBe(new PlanMonthRow("Today", Eur(50m), Eur(40m)));
        view.Tooltips(holiday, L, English)[1][1].ShouldBe("Today | Contributed: EUR\u00a040.00");
    }

    [Theory]
    [InlineData("pl-PL", "2026-11;PLN;Contributed, all plans;;;1300,50;PLN\r\n")]
    [InlineData("en-US", "2026-11,PLN,\"Contributed, all plans\",,,1300.50,PLN\r\n")]
    public void TheCsv_HasEverySeries_InTheOwnersSeparators(string culture, string line)
    {
        var view = View();
        var writer = new CsvWriter(System.Globalization.CultureInfo.GetCultureInfo(culture));

        var rows = PlanVersusActualCsv.Rows(view, L, writer);

        writer.Text(rows).ShouldContain(line);
        rows.Count.ShouldBe(1 + (3 * 2 * 2) + 1);
        rows[^2].ShouldBe(["2026-11", "EUR", "Contributed", "Holiday", "", writer.Amount(Eur(40m)), "EUR"]);
        rows[^1].ShouldBe(["", "", "As known on", "", "2026-11-29", "", ""]);
        PlanVersusActualCsv.FileName(view).ShouldBe("fintrack-plan-versus-actual-2026-10-2026-11.csv");
    }
}
