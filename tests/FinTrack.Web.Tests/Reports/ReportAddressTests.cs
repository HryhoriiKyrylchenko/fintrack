using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Reports;

namespace FinTrack.Web.Tests.Reports;

/// <summary>The tab and period of the Reports address (plan 2 step 24).</summary>
public class ReportAddressTests
{
    [Theory]
    [InlineData(null, ReportTab.Monthly)]
    [InlineData("", ReportTab.Monthly)]
    [InlineData("nonsense", ReportTab.Monthly)]
    [InlineData("monthly", ReportTab.Monthly)]
    [InlineData("net-worth", ReportTab.NetWorth)]
    [InlineData("Net-Worth", ReportTab.NetWorth)]
    [InlineData("plans", ReportTab.Plans)]
    [InlineData("allocation", ReportTab.Allocation)]
    [InlineData("bucket", ReportTab.Bucket)]
    public void ATabValue_IsRead(string? text, ReportTab tab) => ReportAddress.ParseTab(text).ShouldBe(tab);

    [Fact]
    public void TheScreen_HasEveryTab_InItsOrder() => ReportAddress.ShownTabs.ShouldBe(Enum.GetValues<ReportTab>());

    [Fact]
    public void TheMonthlyReport_HasNoTabInItsAddress_SoOldLinksStayAsTheyAre()
    {
        var address = ReportAddress.Read(null, null);

        address.Tab.ShouldBe(ReportTab.Monthly);
        address.NeedsCorrection(null, null).ShouldBeFalse();
        address.NeedsCorrection("junk", null).ShouldBeTrue();
    }

    [Theory]
    [InlineData("net-worth", "1y", false)]
    [InlineData("net-worth", "5y", false)]
    [InlineData("net-worth", null, true)]
    [InlineData("net-worth", "3y", true)]
    [InlineData("net-worth", "1Y", true)]
    [InlineData("NET-WORTH", "1y", true)]
    public void TheNetWorthAddress_NamesItsTabAndPeriod(string tab, string? period, bool corrected) =>
        ReportAddress.Read(tab, period).NeedsCorrection(tab, period).ShouldBe(corrected);

    [Fact]
    public void AnUnreadablePeriod_BecomesOneYear_AndTheLinkNamesIt()
    {
        var address = ReportAddress.Read("net-worth", "junk");

        address.Period.ShouldBe(ReportPeriod.OneYear);
        ReportsLinks.NetWorth(address.Period).ShouldBe("reports?tab=net-worth&period=1y");
    }

    [Fact]
    public void ThePeriodsOffered_AreSixMonthsToFiveYears() =>
        ReportPeriod.All.Select(period => (period.AddressValue, period.Months)).ShouldBe([("6m", 6), ("1y", 12), ("2y", 24), ("5y", 60)]);

    [Theory]
    [InlineData("6m", 2026, 7, 2026, 12)]
    [InlineData("1y", 2026, 1, 2026, 12)]
    [InlineData("2y", 2025, 1, 2026, 12)]
    [InlineData("5y", 2022, 1, 2026, 12)]
    public void APeriod_EndsAtTheCurrentMonth_WhichItIncludes(string value, int fromYear, int fromMonth, int toYear, int toMonth) =>
        ReportPeriod.FromAddress(value).Range(new DateOnly(2026, 12, 1))
            .ShouldBe((new YearMonth(fromYear, fromMonth), new YearMonth(toYear, toMonth)));

    [Fact]
    public void APeriod_GoesBackOverTheYearBoundary() =>
        ReportPeriod.SixMonths.Range(new DateOnly(2027, 2, 28)).ShouldBe((new YearMonth(2026, 9), new YearMonth(2027, 2)));
}
