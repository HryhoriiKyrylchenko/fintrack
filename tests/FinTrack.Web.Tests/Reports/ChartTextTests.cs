using FinTrack.Web.Reports;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;
using static FinTrack.Web.Tests.Reports.ReportTestSupport;

namespace FinTrack.Web.Tests.Reports;

/// <summary>The words and axis numbers of the report charts (plan 2 step 24, C8).</summary>
public class ChartTextTests
{
    [Fact]
    public void MonthLabels_AreShortMonthsOfTheLocale_AndTodayForTheCurrentOne()
    {
        var months = new[] { M(2025, 12), M(2026, 1), M(2026, 11) };

        ChartText.MonthLabels(months, November, L, English).ShouldBe(["Dec 25", "Jan 26", "Today"]);
        ChartText.MonthLabels(months, November, L, Polish)[0].ShouldBe("gru 25");
    }

    [Fact]
    public void ATooltip_HasTheLabelAndTheAmountWithItsCode() =>
        ChartText.Tooltip("maj 26", Pln(-15000m), L, Polish).ShouldBe("maj 26 | \u221215\u00a0000,00\u00a0PLN");

    [Fact]
    public void ALineOrBarTooltip_IsFoundBySeriesAndLabel()
    {
        IReadOnlyList<IReadOnlyList<string>> titles = [["a1", "a2"], ["b1", "b2"]];

        ChartText.TooltipOf(titles, ["Jan", "Feb"], 1, "Feb").ShouldBe("b2");
        ChartText.TooltipOf(titles, ["Jan", "Feb"], 0, "Jan").ShouldBe("a1");
        ChartText.TooltipOf(titles, ["Jan", "Feb"], 0, "Mar").ShouldBeEmpty();
        ChartText.TooltipOf(titles, ["Jan", "Feb"], 2, "Jan").ShouldBeEmpty();
    }

    [Fact]
    public void ADonutTooltip_IsFoundByTheSlice()
    {
        IReadOnlyList<IReadOnlyList<string>> titles = [["first", "second"]];

        ChartText.TooltipOf(titles, null, 1, null).ShouldBe("second");
        ChartText.TooltipOf(titles, null, 2, null).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(-0.001, "0")]
    [InlineData(1250000, "1,250,000")]
    [InlineData(0.5, "0.5")]
    [InlineData(-5000, "\u22125,000")]
    public void TheAxis_GroupsAsTheLocaleDoes_WithTheRealMinus(double value, string text) => ChartText.Axis(value, English).ShouldBe(text);

    [Fact]
    public void TheAxis_UsesThePolishSeparators() => ChartText.Axis(-1234567.25, Polish).ShouldBe("\u22121\u00a0234\u00a0567,25");

    [Theory]
    [InlineData(1, true, 1)]
    [InlineData(4, true, 1)]
    [InlineData(5, true, 2)]
    [InlineData(6, true, 2)]
    [InlineData(24, true, 6)]
    [InlineData(60, true, 15)]
    [InlineData(12, false, 1)]
    [InlineData(13, false, 2)]
    [InlineData(60, false, 5)]
    [InlineData(0, false, 1)]
    public void TheLabelInterval_KeepsFourLabelsOnPhones_AndTwelveOnWideScreens(int points, bool narrow, int interval) =>
        ChartText.LabelInterval(points, narrow).ShouldBe(interval);

    // Amounts in the millions widen the Y axis, so a phone has room for four month labels and no more.
    [Theory]
    [InlineData(12, 3)]
    [InlineData(120, 30)]
    public void OnAPhone_AYearOrTenOfMonths_NamesFourOfThem(int points, int interval)
    {
        ChartText.LabelInterval(points, narrow: true).ShouldBe(interval);
        Enumerable.Range(0, points).Count(index => index % interval == 0).ShouldBe(4);
    }
}
