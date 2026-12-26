using FinTrack.Shared.Infrastructure.Fx;

namespace FinTrack.Shared.Tests.Fx;

/// <summary>
/// When stored rates answer a date without inventing one (plan 2 C5, rule settled on 7 Dec 2026): a set of the
/// date itself; an earlier set within 7 days when recorded ranges prove nothing was published in between; on or
/// after today only the newest set, fetched today.
/// </summary>
public class FxRateCoverageTests
{
    private static readonly DateOnly Friday = new(2026, 1, 16);
    private static readonly DateOnly Tuesday = new(2026, 1, 20);

    [Fact]
    public void AFridaySetFromACurrentFetch_DoesNotStandInForTheNextTuesday()
    {
        // Monday and Tuesday may have been published; nothing records that they were not.
        var sets = new[] { new StoredRateDate(Friday, Friday) };

        FxRateCoverage.RateDateFor(Tuesday, Tuesday.AddDays(1), sets, []).ShouldBeNull();
    }

    [Fact]
    public void ACoveredDate_IsFetchedFromItsSetsDate_OnlyWhenTheSetDoesNotSettleTheCurrencies()
    {
        var sets = new[] { new StoredRateDate(Friday, Friday) };
        var ranges = new[] { new RecordedRange(Friday, Friday.AddDays(2)) };
        var sunday = Friday.AddDays(2);

        FxRateCoverage.FetchFrom(sunday, Tuesday, sets, ranges, _ => true).ShouldBeNull();
        FxRateCoverage.FetchFrom(sunday, Tuesday, sets, ranges, rateDate => rateDate != Friday).ShouldBe(Friday);
    }

    [Fact]
    public void AnUncoveredDate_IsFetchedFromItself_OrFromTodayWhenLater_AndNotAtAllWhenTooFarAhead()
    {
        FxRateCoverage.FetchFrom(Friday, Tuesday, [], [], _ => true).ShouldBe(Friday);
        FxRateCoverage.FetchFrom(Tuesday, Tuesday, [], [], _ => true).ShouldBe(Tuesday);
        FxRateCoverage.FetchFrom(Tuesday.AddDays(7), Tuesday, [], [], _ => true).ShouldBe(Tuesday);
        FxRateCoverage.FetchFrom(Tuesday.AddDays(8), Tuesday, [], [], _ => true).ShouldBeNull();
    }

    [Fact]
    public void ASetOfTheDateItself_IsFinal_WithoutAnyRange()
    {
        var sets = new[] { new StoredRateDate(Friday, Friday) };

        FxRateCoverage.RateDateFor(Friday, Tuesday, sets, []).ShouldBe(Friday);
    }

    [Theory]
    [InlineData("2024-03-29")] // Good Friday
    [InlineData("2024-03-30")]
    [InlineData("2024-03-31")] // a Sunday month end
    [InlineData("2024-04-01")] // Easter Monday
    public void Easter2024_IsAnsweredByMaundyThursday(string asked)
    {
        var (sets, ranges) = Easter2024();

        FxRateCoverage.RateDateFor(DateOnly.Parse(asked, System.Globalization.CultureInfo.InvariantCulture), new DateOnly(2024, 4, 4), sets, ranges)
            .ShouldBe(new DateOnly(2024, 3, 28));
    }

    [Fact]
    public void Easter2024_ThePublishedDaysAnswerThemselves()
    {
        var (sets, ranges) = Easter2024();

        FxRateCoverage.RateDateFor(new DateOnly(2024, 4, 2), new DateOnly(2024, 4, 4), sets, ranges).ShouldBe(new DateOnly(2024, 4, 2));
        FxRateCoverage.RateDateFor(new DateOnly(2024, 3, 24), new DateOnly(2024, 4, 4), sets, ranges).ShouldBe(new DateOnly(2024, 3, 22));
    }

    [Fact]
    public void ASundayMonthEnd_IsAnsweredByFriday()
    {
        var sets = new[] { Stored(2025, 11, 27), Stored(2025, 11, 28), Stored(2025, 12, 1) };
        var ranges = new[] { Range(2025, 11, 27, 2025, 12, 1) };

        FxRateCoverage.RateDateFor(new DateOnly(2025, 11, 30), new DateOnly(2025, 12, 2), sets, ranges).ShouldBe(new DateOnly(2025, 11, 28));
    }

    [Fact]
    public void TodayBeforePublication_IsAnsweredByTheNewestSet_FetchedToday()
    {
        var today = new DateOnly(2026, 1, 15);
        var sets = new[] { new StoredRateDate(new DateOnly(2026, 1, 13), today), new StoredRateDate(new DateOnly(2026, 1, 14), today) };

        FxRateCoverage.RateDateFor(today, today, sets, []).ShouldBe(new DateOnly(2026, 1, 14));
    }

    [Fact]
    public void TheSameDayAskedTheNextDay_IsNotCovered_ByARangeEndingTheDayBefore()
    {
        // Fetched on the 15th before publication: the 14th is stored, the range ends on the 14th. On the 16th the
        // 15th may have been published since.
        var fifteenth = new DateOnly(2026, 1, 15);
        var sets = new[] { new StoredRateDate(new DateOnly(2026, 1, 14), fifteenth) };
        var ranges = new[] { Range(2026, 1, 5, 2026, 1, 14) };

        FxRateCoverage.RateDateFor(fifteenth, fifteenth.AddDays(1), sets, ranges).ShouldBeNull();
    }

    [Fact]
    public void TheNewestSet_FetchedYesterday_DoesNotAnswerToday()
    {
        var today = new DateOnly(2026, 1, 15);
        var sets = new[] { new StoredRateDate(new DateOnly(2026, 1, 14), today.AddDays(-1)) };

        FxRateCoverage.RateDateFor(today, today, sets, [Range(2026, 1, 1, 2026, 1, 14)]).ShouldBeNull();
    }

    [Fact]
    public void OnOrAfterToday_OnlyTheNewestSetCounts_NotOneBeforeIt()
    {
        // The newest set is after the asked date: an older one is never taken instead.
        var today = new DateOnly(2026, 1, 15);
        var sets = new[] { new StoredRateDate(new DateOnly(2026, 1, 14), today), new StoredRateDate(new DateOnly(2026, 1, 16), today) };

        FxRateCoverage.RateDateFor(today, today, sets, []).ShouldBeNull();
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void OnOrAfterToday_TheNewestSet_IsAtMostSevenDaysOld(int days, bool covered)
    {
        var today = new DateOnly(2026, 1, 15);
        var sets = new[] { new StoredRateDate(today.AddDays(-days), today) };

        FxRateCoverage.RateDateFor(today, today, sets, []).HasValue.ShouldBe(covered);
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void APreviousSet_StandsInForAtMostSevenDays(int days, bool covered)
    {
        var asked = new DateOnly(2026, 1, 20);
        var sets = new[] { Stored(asked.AddDays(-days)) };
        var ranges = new[] { new RecordedRange(asked.AddDays(-30), asked.AddDays(5)) };

        FxRateCoverage.RateDateFor(asked, asked.AddDays(10), sets, ranges).HasValue.ShouldBe(covered);
    }

    [Fact]
    public void TheRangeMustContainThePreviousSetsDay_Too()
    {
        var sets = new[] { Stored(2025, 11, 28) };

        FxRateCoverage.RateDateFor(new DateOnly(2025, 11, 30), new DateOnly(2025, 12, 5), sets, [Range(2025, 11, 29, 2025, 12, 1)]).ShouldBeNull();
    }

    [Fact]
    public void AdjacentRanges_TogetherCoverTheSpan()
    {
        var sets = new[] { Stored(2025, 11, 28) };
        var ranges = new[] { Range(2025, 11, 29, 2025, 12, 1), Range(2025, 11, 20, 2025, 11, 28) };

        FxRateCoverage.RateDateFor(new DateOnly(2025, 11, 30), new DateOnly(2025, 12, 5), sets, ranges).ShouldBe(new DateOnly(2025, 11, 28));
    }

    [Fact]
    public void OverlappingRanges_TogetherCoverTheSpan()
    {
        var sets = new[] { Stored(2025, 11, 28) };
        var ranges = new[] { Range(2025, 11, 25, 2025, 11, 29), Range(2025, 11, 1, 2025, 11, 26), Range(2025, 11, 27, 2025, 12, 3) };

        FxRateCoverage.RateDateFor(new DateOnly(2025, 11, 30), new DateOnly(2025, 12, 5), sets, ranges).ShouldBe(new DateOnly(2025, 11, 28));
    }

    [Fact]
    public void AGapBetweenRanges_LeavesTheDateUncovered()
    {
        // The 29th is in no range: a rate published that day might be missing.
        var sets = new[] { Stored(2025, 11, 28) };
        var ranges = new[] { Range(2025, 11, 20, 2025, 11, 28), Range(2025, 11, 30, 2025, 12, 3) };

        FxRateCoverage.RateDateFor(new DateOnly(2025, 11, 30), new DateOnly(2025, 12, 5), sets, ranges).ShouldBeNull();
    }

    [Fact]
    public void ARangeEndingBeforeTheDate_LeavesItUncovered()
    {
        var sets = new[] { Stored(2025, 11, 28) };

        FxRateCoverage.RateDateFor(new DateOnly(2025, 11, 30), new DateOnly(2025, 12, 5), sets, [Range(2025, 11, 20, 2025, 11, 29)]).ShouldBeNull();
    }

    [Fact]
    public void NothingStored_CoversNothing()
    {
        var today = new DateOnly(2026, 1, 15);

        FxRateCoverage.RateDateFor(today.AddDays(-3), today, [], [Range(2026, 1, 1, 2026, 1, 14)]).ShouldBeNull();
        FxRateCoverage.RateDateFor(today, today, [], []).ShouldBeNull();
    }

    [Fact]
    public void ARange_WhoseLastDayIsYesterday_EndsYesterday()
    {
        var today = new DateOnly(2026, 1, 15);

        FxRateCoverage.RangeOf(new DateOnly(2026, 1, 2), new DateOnly(2026, 1, 14), today, today).ShouldBe(Range(2026, 1, 2, 2026, 1, 14));
        FxRateCoverage.RangeOf(new DateOnly(2026, 1, 14), new DateOnly(2026, 1, 14), today, today).ShouldBe(Range(2026, 1, 14, 2026, 1, 14));
    }

    [Fact]
    public void ARange_WhoseLastDayIsToday_StillEndsYesterday()
    {
        // Today's rate is stored, but a later correction of today is not ruled out.
        var today = new DateOnly(2026, 1, 15);

        FxRateCoverage.RangeOf(new DateOnly(2026, 1, 5), today, today, today).ShouldBe(Range(2026, 1, 5, 2026, 1, 14));
    }

    [Fact]
    public void OnMondayMorning_BeforePublication_TheRangeCoversTheWeekend()
    {
        var monday = new DateOnly(2026, 1, 19);

        FxRateCoverage.RangeOf(new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 16), monday, monday).ShouldBe(Range(2026, 1, 12, 2026, 1, 18));
    }

    [Fact]
    public void OnTuesday_AfterAnUnpublishedMonday_TheRangeEndsOnSunday()
    {
        // Monday may be a holiday or the source may be late: the weekend after Friday has no rate, Monday is unknown.
        var tuesday = new DateOnly(2026, 1, 20);

        FxRateCoverage.RangeOf(new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 16), tuesday, tuesday).ShouldBe(Range(2026, 1, 12, 2026, 1, 18));
    }

    [Fact]
    public void TheWeekendRun_StopsAtTheDayBeforeToday()
    {
        // Sunday morning: Friday returned, the run stops at Saturday.
        var sunday = new DateOnly(2026, 1, 18);

        FxRateCoverage.RangeOf(new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 16), sunday, sunday).ShouldBe(Range(2026, 1, 12, 2026, 1, 17));
    }

    [Fact]
    public void AWeekdayInTheMiddle_IsNeverClaimed()
    {
        // Last returned Thursday, Friday missing: Friday ends the run at once, the weekend after it is not reached.
        var monday = new DateOnly(2026, 1, 19);

        FxRateCoverage.RangeOf(new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 15), monday, monday).ShouldBe(Range(2026, 1, 12, 2026, 1, 15));
    }

    [Theory]
    [InlineData(-30, true)]
    [InlineData(0, true)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void ADateMoreThanSevenDaysAfterToday_CanNeverBeCovered(int days, bool canBe)
    {
        var today = new DateOnly(2026, 1, 15);

        FxRateCoverage.CanBeCovered(today.AddDays(days), today).ShouldBe(canBe);
    }

    [Theory]
    [InlineData("2024-03-30")] // the Saturday after Good Friday
    [InlineData("2024-04-02")] // the Tuesday after Easter Monday, before publication
    public void AfterGoodFriday_TheRangeEndsOnMaundyThursday(string today)
    {
        var day = DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture);

        FxRateCoverage.RangeOf(new DateOnly(2024, 3, 22), new DateOnly(2024, 3, 28), day, day).ShouldBe(Range(2024, 3, 22, 2024, 3, 28));
    }

    [Fact]
    public void ARange_NeverEndsAfterTheRequestedEnd()
    {
        // Requested up to Saturday 10 January; the last returned day is Friday 9.
        var today = new DateOnly(2026, 1, 15);

        FxRateCoverage.RangeOf(new DateOnly(2026, 1, 2), new DateOnly(2026, 1, 9), new DateOnly(2026, 1, 10), today).ShouldBe(Range(2026, 1, 2, 2026, 1, 10));
    }

    [Fact]
    public void ARange_ThatWouldEndBeforeItStarts_IsNotRecorded()
    {
        var today = new DateOnly(2026, 1, 15);

        FxRateCoverage.RangeOf(today, today, today, today).ShouldBeNull();
        FxRateCoverage.RangeOf(new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 11), today).ShouldBeNull();
    }

    [Fact]
    public void Contains_IsTheUnionOfTheRanges()
    {
        var ranges = new[] { Range(2026, 1, 1, 2026, 1, 9), Range(2026, 1, 10, 2026, 1, 14) };

        FxRateCoverage.Contains(ranges, new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 12)).ShouldBeTrue();
        FxRateCoverage.Contains(ranges, new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 15)).ShouldBeFalse();
        FxRateCoverage.Contains([], new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 5)).ShouldBeFalse();
    }

    // Easter 2024 as the recorded Frankfurter answer has it, stored by a fetch on 4 April.
    private static (StoredRateDate[] Sets, RecordedRange[] Ranges) Easter2024()
    {
        var sets = new[] { Stored(2024, 3, 22), Stored(2024, 3, 25), Stored(2024, 3, 26), Stored(2024, 3, 27), Stored(2024, 3, 28), Stored(2024, 4, 2), Stored(2024, 4, 3) };
        return (sets, [Range(2024, 3, 22, 2024, 4, 3)]);
    }

    private static StoredRateDate Stored(int year, int month, int day) => Stored(new DateOnly(year, month, day));

    // Fetched on its own day, as a current fetch would; days before today ignore the fetch day.
    private static StoredRateDate Stored(DateOnly date) => new(date, date);

    private static RecordedRange Range(int fromYear, int fromMonth, int fromDay, int toYear, int toMonth, int toDay) =>
        new(new DateOnly(fromYear, fromMonth, fromDay), new DateOnly(toYear, toMonth, toDay));
}
