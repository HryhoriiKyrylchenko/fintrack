using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Reports;
using static FinTrack.Web.Tests.Reports.ReportTestSupport;

namespace FinTrack.Web.Tests.Reports;

/// <summary>The month of the Reports page comes from its address, is never after the current month, and moves a month at a time (plan 2 step 9).</summary>
public class ReportMonthTests
{
    [Fact]
    public void AReadablePastMonth_IsShown()
    {
        var month = ReportMonth.FromAddress("2026-03", KnownOn);

        month.Month.ShouldBe(new YearMonth(2026, 3));
        month.Current.ShouldBe(November);
        month.IsCurrent.ShouldBeFalse();
    }

    [Fact]
    public void TheCurrentMonth_IsShownAndIsCurrent()
    {
        var month = ReportMonth.FromAddress("2026-11", KnownOn);

        month.Month.ShouldBe(November);
        month.IsCurrent.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-12")]
    [InlineData("2027-01")]
    [InlineData("2026-1")]
    [InlineData("11.2026")]
    [InlineData("2026-13")]
    [InlineData("0001-01")]
    [InlineData("2026-10-01")]
    public void AnAbsentUnreadableOrFutureMonth_BecomesTheCurrentMonth(string? text)
    {
        var month = ReportMonth.FromAddress(text, KnownOn);

        month.Month.ShouldBe(November);
        month.IsCurrent.ShouldBeTrue();
    }

    [Fact]
    public void TheCurrentMonth_IsTheMonthOfToday_EvenOnItsLastDay()
    {
        ReportMonth.FromAddress("2026-11", new DateOnly(2026, 11, 30)).IsCurrent.ShouldBeTrue();
        ReportMonth.FromAddress("2026-12", new DateOnly(2026, 11, 30)).Month.ShouldBe(November);
        ReportMonth.FromAddress("2026-12", new DateOnly(2026, 12, 1)).IsCurrent.ShouldBeTrue();
    }

    [Fact]
    public void APastMonth_HasAPreviousAndANextMonth()
    {
        var month = ReportMonth.FromAddress("2026-10", KnownOn);

        month.HasPrevious.ShouldBeTrue();
        month.PreviousAddress.ShouldBe("reports?month=2026-09");
        month.HasNext.ShouldBeTrue();
        month.NextAddress.ShouldBe("reports?month=2026-11");
    }

    [Fact]
    public void TheCurrentMonth_HasNoNextMonth()
    {
        var month = ReportMonth.FromAddress("2026-11", KnownOn);

        month.HasNext.ShouldBeFalse();
        Should.Throw<InvalidOperationException>(() => month.NextAddress);
        month.PreviousAddress.ShouldBe("reports?month=2026-10");
    }

    [Fact]
    public void TheMonthsCross_TheYear()
    {
        ReportMonth.FromAddress("2026-01", KnownOn).PreviousAddress.ShouldBe("reports?month=2025-12");
        ReportMonth.FromAddress("2025-12", KnownOn).NextAddress.ShouldBe("reports?month=2026-01");
    }

    [Fact]
    public void TheSecondMonthOfTheCalendar_HasNoPreviousMonth_AsTheApiRefusesTheFirst()
    {
        var month = ReportMonth.FromAddress("0001-02", KnownOn);

        month.Month.ShouldBe(new YearMonth(1, 2));
        month.HasPrevious.ShouldBeFalse();
        Should.Throw<InvalidOperationException>(() => month.PreviousAddress);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("2026-13", true)]
    [InlineData("2026-12", true)]
    [InlineData("2026-11", false)]
    public void TheAddress_IsCorrectedOnlyWhenItDoesNotNameTheMonthShown(string? text, bool corrected) =>
        ReportMonth.FromAddress(text, KnownOn).AddressNeedsCorrection(text).ShouldBe(corrected);

    [Fact]
    public void APickedMonth_IsKept_UnlessItIsAfterTheCurrentMonth()
    {
        var month = ReportMonth.FromAddress("2026-10", KnownOn);

        month.Pick(new YearMonth(2025, 2)).ShouldBe(new YearMonth(2025, 2));
        month.Pick(November).ShouldBe(November);
        month.Pick(new YearMonth(2027, 1)).ShouldBe(November);
        month.Pick(YearMonth.MinValue).ShouldBe(new YearMonth(1, 2));
    }

    [Fact]
    public void TheLinks_AreBuiltInOnePlace()
    {
        ReportsLinks.Reports.ShouldBe("reports");
        ReportsLinks.Monthly(new YearMonth(2026, 4)).ShouldBe("reports?month=2026-04");
        ReportsLinks.Plan(Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b")).ShouldBe("plans/0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b");
    }
}
