using System.Globalization;
using FinTrack.Web.Reports;

namespace FinTrack.Web.Tests.Reports;

public class DonutTooltipPlacementTests
{
    // MudBlazor gives a slice's point from the centre of its 300 units. The box spans them all, and the free space beside the text
    // is shared as the point sits, so the text stays inside the chart and over its point, however wide it is. For a point outside
    // the chart the shares stop at its edge, so the box stays inside the chart too.
    [Theory]
    [InlineData(0, "-150", "0.5", "0.5")]
    [InlineData(-75, "-75", "0.25", "0.75")]
    [InlineData(90, "-240", "0.8", "0.2")]
    // Points outside the chart.
    [InlineData(-156, "6", "0", "1")]
    [InlineData(162, "-312", "1", "0")]
    public void TheBoxStartsAtTheChartsLeftEdge_AndStaysInsideTheChart_WithTheFreeSpaceSharedAsThePointSits(
        double fromCentre, string x, string before, string after)
    {
        var placement = DonutTooltipPlacement.At(fromCentre);

        placement.X.ShouldBe(x);
        placement.SpaceBefore.ShouldBe(before);
        placement.SpaceAfter.ShouldBe(after);
    }

    [Fact]
    public void TheNumbersAreWrittenForSvgAndCss_NotForTheOwnersLocale()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
        try
        {
            var placement = DonutTooltipPlacement.At(-89.2133);

            placement.X.ShouldBe("-60.787");
            placement.SpaceBefore.ShouldBe("0.203");
            placement.SpaceAfter.ShouldBe("0.797");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
