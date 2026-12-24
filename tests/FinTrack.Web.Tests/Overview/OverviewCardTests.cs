using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Overview;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Overview;

/// <summary>
/// The extras on a bucket's card (plan 1b step 16): progress to the limit, what plans ask for now, the shortfall and what is lent
/// out. The card decides what to show from the Api's figures and computes none of them; only the bar's percentage is display.
/// </summary>
public sealed class OverviewCardTests
{
    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static OverviewCard Card(
        decimal net = 0m,
        decimal? limit = null,
        bool reached = false,
        decimal due = 0m,
        decimal shortfall = 0m,
        int loans = 0,
        decimal lent = 0m,
        BucketSystemRole role = BucketSystemRole.None,
        GoalDto? goal = null) =>
        new(new BucketSummaryDto(Guid.CreateVersion7(), role == BucketSystemRole.None ? "Holiday" : null, Currency.Pln, BucketKind.Savings, null, role,
            Pln(net - lent), Pln(net), Pln(lent), loans, limit is null ? null : Pln(limit.Value), reached)
        { DueByPlans = Pln(due), Shortfall = Pln(shortfall), Goal = goal }, "#999999");

    [Fact]
    public void ACardWithoutAnyExtra_ShowsNone()
    {
        var card = Card(net: 100m);

        card.ShowLimit.ShouldBeFalse();
        card.ShowDueByPlans.ShouldBeFalse();
        card.ShowShortfall.ShouldBeFalse();
        card.ShowLentOut.ShouldBeFalse();
        card.HasExtras.ShouldBeFalse();
    }

    [Fact]
    public void ALimit_ShowsProgress_AsWhatIsSavedOfTheLimit()
    {
        var card = Card(net: 250m, limit: 1000m);

        card.ShowLimit.ShouldBeTrue();
        card.HasExtras.ShouldBeTrue();
        card.LimitPercent.ShouldBe(25);
        card.LimitProgressText(L, English).ShouldBe("PLN\u00A0250.00 of PLN\u00A01,000.00");
        card.GoalReached.ShouldBeFalse();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-30, 0)]
    [InlineData(0.01, 0)]
    [InlineData(99.6, 99)]
    [InlineData(99.99, 99)]
    [InlineData(100, 100)]
    [InlineData(100.5, 100)]
    [InlineData(250, 100)]
    public void TheBar_IsRoundedDown_AndHeldBetweenZeroAndAHundred(double net, int percent) =>
        Card(net: (decimal)net, limit: 100m).LimitPercent.ShouldBe(percent);

    [Fact]
    public void AGoalIsReached_OnlyWhenTheApiSays_NotWhenTheBarLooksFull()
    {
        Card(net: 99.99m, limit: 100m).GoalReached.ShouldBeFalse();
        Card(net: 99.99m, limit: 100m, reached: true).GoalReached.ShouldBeTrue();
        Card(net: 500m, limit: null, reached: true).GoalReached.ShouldBeFalse();
    }

    [Fact]
    public void WhatPlansAskForNow_ShowsOnlyAboveZero()
    {
        Card(due: 0m, shortfall: 0m).ShowDueByPlans.ShouldBeFalse();
        Card(due: 0.01m).ShowDueByPlans.ShouldBeTrue();
        Card(due: 700m).DueByPlans.ShouldBe(Pln(700m));
    }

    [Fact]
    public void TheShortfall_ShowsOnlyAboveZero()
    {
        Card(due: 700m, shortfall: 0m).ShowShortfall.ShouldBeFalse();
        Card(due: 700m, shortfall: 200m).ShowShortfall.ShouldBeTrue();
        Card(due: 700m, shortfall: 200m).Shortfall.ShouldBe(Pln(200m));
    }

    [Fact]
    public void TheLoansLink_NamesTheBucketItBelongsTo() =>
        Card(loans: 1, lent: 10m, net: 50m).LentOutLinkLabel(L).ShouldBe("View the loans from Holiday");

    [Fact]
    public void WhatPlansAskForNow_ReadsAsOneLine() =>
        Card(due: 700m).DueByPlansText(L, English).ShouldBe("Due by plans: PLN\u00A0700.00");

    [Fact]
    public void LentOut_ShowsOnlyWithOpenLoans_WithTheirCount()
    {
        Card(loans: 0).ShowLentOut.ShouldBeFalse();
        Card(loans: 1, lent: 120m, net: 500m).LentOutText(L, English).ShouldBe("Lent out: PLN\u00A0120.00 in 1 loan");
        Card(loans: 3, lent: 300m, net: 500m).LentOutText(L, English).ShouldBe("Lent out: PLN\u00A0300.00 in 3 loans");
        Card(loans: 2, lent: 300m, net: 500m).ShowLentOut.ShouldBeTrue();
    }

    [Fact]
    public void AnUnallocatedCard_IsUnchanged_WhateverTheFigures()
    {
        var card = Card(net: 50m, limit: 100m, due: 10m, shortfall: 5m, loans: 2, lent: 10m, role: BucketSystemRole.Unallocated);

        card.ShowLimit.ShouldBeFalse();
        card.ShowDueByPlans.ShouldBeFalse();
        card.ShowShortfall.ShouldBeFalse();
        card.ShowLentOut.ShouldBeFalse();
        card.HasExtras.ShouldBeFalse();
    }

    private static readonly YearMonth Target = new(2027, 6);

    private static GoalDto Goal(decimal? monthly = 125m, YearMonth? forecast = null) =>
        new(Target, monthly is { } amount ? Pln(amount) : null, forecast);

    [Fact]
    public void AGoal_ShowsOnlyWithALimitThatIsNotReached()
    {
        Card(net: 250m, limit: 1000m, goal: Goal()).ShowGoal.ShouldBeTrue();
        Card(net: 250m, limit: 1000m).ShowGoal.ShouldBeFalse();
        Card(net: 250m, goal: Goal(monthly: null)).ShowGoal.ShouldBeFalse();
        Card(net: 1000m, limit: 1000m, reached: true, goal: Goal(monthly: 0m)).ShowGoal.ShouldBeFalse();
        Card(net: 250m, limit: 1000m, role: BucketSystemRole.Unallocated, goal: Goal()).ShowGoal.ShouldBeFalse();
    }

    [Fact]
    public void TheGoalLine_SaysWhatAMonthReachesTheLimitByTheMonth() =>
        Card(limit: 1000m, goal: Goal(monthly: 125m)).GoalText(L, English)
            .ShouldBe("PLN\u00A0125.00 a month to reach PLN\u00A01,000.00 by June 2027");

    [Fact]
    public void WithoutAMonthlyFigure_TheGoalDateHasPassed() =>
        Card(limit: 1000m, goal: Goal(monthly: null)).GoalText(L, English).ShouldBe("The goal date, June 2027, has passed");

    [Theory]
    [InlineData(2027, 5, "On track for May 2027", false)]
    [InlineData(2027, 6, "On track for June 2027", false)]
    [InlineData(2027, 7, "Expected in July 2027, after the goal date", true)]
    public void TheForecast_WarnsOnlyWhenItIsAfterTheGoalDate(int year, int month, string text, bool warns)
    {
        var card = Card(limit: 1000m, goal: Goal(forecast: new YearMonth(year, month)));

        card.GoalForecastText(L, English).ShouldBe(text);
        card.GoalForecastWarns.ShouldBe(warns);
    }

    [Fact]
    public void WithoutAForecast_TheLimitIsNotReached_AndItWarns()
    {
        var card = Card(limit: 1000m, goal: Goal(forecast: null));

        card.GoalForecastText(L, English).ShouldBe("Not reached with the current plans");
        card.GoalForecastWarns.ShouldBeTrue();
    }

    [Fact]
    public void APassedGoalDateWithALaterForecast_SaysBoth_AndWarns()
    {
        var card = Card(limit: 1000m, goal: Goal(monthly: null, forecast: new YearMonth(2027, 8)));

        card.GoalText(L, English).ShouldBe("The goal date, June 2027, has passed");
        card.GoalForecastText(L, English).ShouldBe("Expected in August 2027, after the goal date");
        card.GoalForecastWarns.ShouldBeTrue();
    }

    [Fact]
    public void WithoutAGoalToShow_TheGoalLinesAreEmpty()
    {
        var card = Card(net: 1000m, limit: 1000m, reached: true, goal: Goal(forecast: Target));

        card.GoalText(L, English).ShouldBeEmpty();
        card.GoalForecastText(L, English).ShouldBeEmpty();
    }

    [Fact]
    public void TheGoalLines_UseTheOwnersLocale()
    {
        var card = Card(limit: 1000m, goal: Goal(monthly: 1250.5m, forecast: Target));
        var month = new DateOnly(2027, 6, 1).ToString("Y", Polish);

        card.GoalText(L, Polish).ShouldBe("1\u00A0250,50\u00A0PLN a month to reach 1\u00A0000,00\u00A0PLN by " + month);
        card.GoalForecastText(L, Polish).ShouldBe("On track for " + month);
        month.ShouldContain("czerwiec");
    }

    [Fact]
    public void TheProgressText_UsesTheOwnersLocale() =>
        Card(net: 30m, limit: 60m).LimitProgressText(L, Polish).ShouldBe("30,00\u00A0PLN of 60,00\u00A0PLN");
}
