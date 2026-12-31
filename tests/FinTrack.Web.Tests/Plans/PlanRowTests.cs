using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Plans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The Plans list's plain parts (plan 1b step 14): grouping by bucket, a plan in words, and the actions offered.</summary>
public class PlanRowTests
{
    [Fact]
    public void Plans_AreGroupedByBucket_InTheBucketsOrder_AndTheApisOrderInsideAGroup()
    {
        var cushion = Bucket("Cushion", Currency.Pln);
        var first = Plan(Holiday);
        var second = Plan(Car);
        var third = Plan(Holiday);
        var fourth = Plan(Holiday);

        // The buckets list has Car before Holiday; the Api lists the holiday plan first.
        var groups = PlanRow.Group([first, second, third, fourth], [cushion, Car, Holiday]);

        groups.Select(group => group.Name(L)).ShouldBe(["Car", "Holiday"]);
        groups[0].Rows.Select(row => row.Plan.Id).ShouldBe([second.Id]);
        groups[1].Rows.Select(row => row.Plan.Id).ShouldBe([first.Id, third.Id, fourth.Id]);
        groups[1].Rows.ShouldAllBe(row => row.Bucket == Holiday);
    }

    [Fact]
    public void PlansOfABucketTheListDoesNotHave_ComeLast_UnderAnUnknownBucket()
    {
        var stray = Plan(Bucket("Gone", Currency.Pln));
        var known = Plan(Holiday);

        var groups = PlanRow.Group([stray, known], [Holiday]);

        groups.Select(group => group.Name(L)).ShouldBe(["Holiday", "Unknown bucket"]);
        groups[1].Rows.ShouldHaveSingleItem().BucketName(L).ShouldBe("Unknown bucket");
    }

    [Fact]
    public void NoPlans_AreNoGroups() => PlanRow.Group([], [Holiday]).ShouldBeEmpty();

    [Fact]
    public void APlan_IsDescribed_ByItsBucketItsAmountAndItsFirstMonth()
    {
        var row = Row(Plan(Holiday, amount: 500m, validFrom: M(2026, 11)));

        row.Describe(L, English).ShouldBe("Holiday: PLN\u00A0500.00 a month from November 2026");
        row.Describe(L, Polish).ShouldBe("Holiday: 500,00\u00A0PLN a month from " + new DateOnly(2026, 11, 1).ToString("Y", Polish));
    }

    [Fact]
    public void ThePlanOfASystemBucket_IsNamedByItsResourceText()
    {
        var unallocated = Bucket(null, Currency.Eur);

        Row(Plan(unallocated), unallocated).BucketName(L).ShouldBe("Unallocated (EUR)");
    }

    // The months stand under the status, so without their label "Paused" would read as a pause from the plan's first month.
    [Theory]
    [InlineData(PlanStatus.Active)]
    [InlineData(PlanStatus.Paused)]
    [InlineData(PlanStatus.LimitReached)]
    [InlineData(PlanStatus.Ended)]
    public void ThePlansOwnMonths_AreNamedAsSuch_FromTo_OrFromWithNoEnd(PlanStatus status)
    {
        Row(Plan(validFrom: M(2026, 11), validTo: M(2027, 3), status: status)).MonthsText(L, English).ShouldBe("Plan months: November 2026 to March 2027");
        Row(Plan(validFrom: M(2026, 11), status: status)).MonthsText(L, English).ShouldBe("Plan months: from November 2026, no end");
    }

    [Fact]
    public void TheLastMonth_IsTheEffectiveEnd_OrNoEnd_OrNotKnownWhileAShiftPauseHasNoEnd()
    {
        Row(Plan(validTo: M(2027, 3), effectiveEnd: M(2027, 5))).LastMonthText(L, English).ShouldBe("May 2027");
        Row(Plan()).LastMonthText(L, English).ShouldBe("No end");
        Row(Plan(validTo: M(2027, 3)) with { EffectiveEnd = null }).LastMonthText(L, English).ShouldBe("Not known yet: a pause has no last month");
    }

    [Theory]
    [InlineData(PlanStatus.Active, true, true)]
    [InlineData(PlanStatus.LimitReached, true, true)]
    [InlineData(PlanStatus.Ended, false, false)]
    public void ChangeAmountAndPause_AreNotOffered_ForAnEndedPlan(PlanStatus status, bool canChangeAmount, bool canPause)
    {
        var row = Row(Plan(status: status));

        row.CanChangeAmount.ShouldBe(canChangeAmount);
        row.CanPause.ShouldBe(canPause);
        row.IsEnded.ShouldBe(status == PlanStatus.Ended);
    }

    [Fact]
    public void ANewPause_IsOfferedOnTheDetailPage_EvenWhileOneCoversTheCurrentMonth_ButTheListOffersResumeInstead()
    {
        var row = Row(Plan(status: PlanStatus.Paused, currentPause: Pause(M(2026, 11), M(2026, 12))));

        row.CanPause.ShouldBeTrue();
        row.CanPauseFromList.ShouldBeFalse();
        row.CanChangeAmount.ShouldBeTrue();
        Row(Plan()).CanPauseFromList.ShouldBeTrue();
        Row(Plan(status: PlanStatus.Ended)).CanPauseFromList.ShouldBeFalse();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(125, true)]
    public void Waive_IsOffered_OnlyWithAShortfall(int shortfallInCents, bool expected)
    {
        var row = Row(Plan(shortfall: shortfallInCents / 100m));

        row.CanWaive.ShouldBe(expected);
        row.HasShortfall.ShouldBe(expected);
    }

    [Fact]
    public void Prepaid_IsShown_OnlyAboveZero()
    {
        Row(Plan()).HasPrepaid.ShouldBeFalse();
        Row(Plan(prepaid: 50m)).HasPrepaid.ShouldBeTrue();
    }

    [Fact]
    public void Resume_IsOffered_ForThePauseCoveringTheCurrentMonth_AndNotWithoutOne()
    {
        var covering = Pause(M(2026, 10), M(2027, 1));
        var open = Pause(M(2026, 11), null);

        Row(Plan(currentPause: covering)).ResumablePause(M(2026, 11)).ShouldBe(covering);
        Row(Plan(currentPause: open)).ResumablePause(M(2026, 11)).ShouldBe(open);
        Row(Plan()).ResumablePause(M(2026, 11)).ShouldBeNull();
    }

    [Theory]
    [InlineData(2026, 9, 2026, 10, false)]
    [InlineData(2026, 9, 2026, 11, true)]
    [InlineData(2026, 11, 2026, 11, false)]
    [InlineData(2026, 10, 2026, 11, true)]
    [InlineData(2026, 11, 2026, 12, true)]
    [InlineData(2026, 11, 2027, 2, true)]
    [InlineData(2026, 12, 2027, 2, false)]
    public void APauseWithAnEnd_CanBeResumed_OnlyWhileItCoversTheCurrentMonth(int fromYear, int fromMonth, int toYear, int toMonth, bool expected) =>
        PlanPauses.CanResume(Pause(M(fromYear, fromMonth), M(toYear, toMonth)), M(2026, 11)).ShouldBe(expected);

    [Theory]
    [InlineData(2026, 9)]
    [InlineData(2026, 12)]
    public void APauseWithoutAnEnd_CanAlwaysBeResumed(int fromYear, int fromMonth) =>
        PlanPauses.CanResume(Pause(M(fromYear, fromMonth), null), M(2026, 11)).ShouldBeTrue();

    [Fact]
    public void ThePause_IsDescribed_ByItsMonthsAndWhatItDoesToTheEnd()
    {
        PlanPauses.Describe(Pause(M(2026, 11), M(2027, 1)), L, English).ShouldBe("Paused November 2026 to January 2027, the end moves later");
        PlanPauses.Describe(Pause(M(2026, 11), null, PauseMode.Skip), L, English).ShouldBe("Paused from November 2026, until changed, the end stays");
        Row(Plan()).CurrentPauseText(L, English).ShouldBeNull();
        Row(Plan(currentPause: Pause(M(2026, 11), M(2026, 12)))).CurrentPauseText(L, English).ShouldBe("Paused November 2026 to December 2026, the end moves later");
    }

    [Fact]
    public void APauseOfOneMonth_ReadsInThatMonth_NotFromAMonthToTheSameMonth()
    {
        PlanPauses.Describe(Pause(M(2026, 11), M(2026, 11), PauseMode.Skip), L, English).ShouldBe("Paused in November 2026, the end stays");
        Row(Plan(currentPause: Pause(M(2026, 11), M(2026, 11)))).CurrentPauseText(L, English).ShouldBe("Paused in November 2026, the end moves later");
    }

    [Fact]
    public void ARowFromTheDetail_CarriesTheSameFigures()
    {
        var pause = Pause(M(2026, 11), null);
        var detail = new PlanDetailDto(
            Guid.CreateVersion7(), Holiday.Id, Money.From(500m, Currency.Pln), M(2026, 10), M(2027, 3), M(2027, 4), PlanStatus.Paused,
            Money.From(500m, Currency.Pln), Money.From(125m, Currency.Pln), Money.From(10m, Currency.Pln), pause, [], [pause], []);

        var row = PlanRow.FromDetail(detail, Holiday);

        row.Plan.Id.ShouldBe(detail.Id);
        row.Plan.EffectiveEnd.ShouldBe(M(2027, 4));
        row.Plan.Shortfall.ShouldBe(Money.From(125m, Currency.Pln));
        row.Plan.Prepaid.ShouldBe(Money.From(10m, Currency.Pln));
        row.Plan.CurrentPause.ShouldBe(pause);
        row.Bucket.ShouldBe(Holiday);
    }
}
