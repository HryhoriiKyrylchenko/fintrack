using System.Globalization;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Formatting;

namespace FinTrack.Web.Tests.Formatting;

/// <summary>Months as the owner sees them (DESIGN 6), and the conversion to and from the month picker's dates (plan 1b step 14).</summary>
public class MonthTextTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    [Fact]
    public void AMonth_ReadsInTheCulturesYearMonthPattern()
    {
        MonthText.Format(new YearMonth(2026, 11), English).ShouldBe("November 2026");
        MonthText.Format(new YearMonth(2026, 11), Polish).ShouldBe(new DateOnly(2026, 11, 1).ToString("Y", Polish));
        MonthText.Format(new YearMonth(2026, 11), Polish).ShouldNotBe(MonthText.Format(new YearMonth(2026, 11), English));
    }

    [Fact]
    public void TheSameMonth_ReadsAlike_WhateverTheDayOfTheMonthIs() =>
        MonthText.Format(new YearMonth(2027, 1), English).ShouldBe("January 2027");

    [Fact]
    public void TheMonthsErrorText_AndTheScreens_ShareOneFormat()
    {
        var month = new YearMonth(2026, 12);

        MonthText.Format(month, English).ShouldBe(month.FirstDay.ToString("Y", English));
    }

    [Theory]
    [InlineData(2026, 11)]
    [InlineData(2027, 1)]
    [InlineData(2026, 12)]
    public void TheMonth_BecomesTheFirstDayOfItInThePicker_AndBack(int year, int month)
    {
        var picked = MonthText.ToPickerDate(new YearMonth(year, month));

        picked.ShouldBe(new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified));
        MonthText.FromPickerDate(picked).ShouldBe(new YearMonth(year, month));
    }

    [Fact]
    public void AnyDayThePickerReturns_IsItsMonth()
    {
        MonthText.FromPickerDate(new DateTime(2026, 11, 17)).ShouldBe(new YearMonth(2026, 11));
        MonthText.FromPickerDate(new DateTime(2026, 12, 31, 23, 59, 0)).ShouldBe(new YearMonth(2026, 12));
    }

    [Fact]
    public void NoMonth_IsNoPickerDate_AndBack()
    {
        MonthText.ToPickerDate(null).ShouldBeNull();
        MonthText.FromPickerDate(null).ShouldBeNull();
    }
}
