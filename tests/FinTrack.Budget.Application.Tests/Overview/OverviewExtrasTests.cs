using FinTrack.Budget.Application.Overview;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Application.Tests.Overview;

/// <summary>
/// The overview's step 13 figures (plan 1b B19): each active bucket's limit, whether it is reached, what its plans have due and in
/// shortfall (ended plans included), and the attention list the handler puts beside the buckets.
/// </summary>
public class OverviewExtrasTests
{
    private static readonly YearMonth November = new(2025, 11);
    private static readonly YearMonth October = new(2025, 10);

    private readonly ReadScenario scenario = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithoutALimitOrPlans_TheBucketHasNoLimit_AndZeroDueAndShortfallInItsOwnCurrency()
    {
        var euros = scenario.Savings("Euros", Currency.Eur);
        scenario.Deposit(euros, 10m);

        var summary = (await Summary(euros)).ShouldNotBeNull();

        summary.Limit.ShouldBeNull();
        summary.LimitReached.ShouldBeFalse();
        summary.DueByPlans.ShouldBe(Money.Zero(Currency.Eur));
        summary.Shortfall.ShouldBe(Money.Zero(Currency.Eur));
    }

    [Fact]
    public async Task TheLimitInForce_IsShown_AndReachedWhenNetContributedIsAtOrAboveIt()
    {
        var below = scenario.Savings("Below");
        scenario.Limit(below, 500m);
        scenario.Deposit(below, 499.99m);
        var at = scenario.Savings("At");
        scenario.Limit(at, 500m);
        scenario.Deposit(at, 500m);

        var belowSummary = (await Summary(below)).ShouldNotBeNull();
        belowSummary.Limit.ShouldBe(Money.From(500m, Currency.Pln));
        belowSummary.LimitReached.ShouldBeFalse();

        var atSummary = (await Summary(at)).ShouldNotBeNull();
        atSummary.Limit.ShouldBe(Money.From(500m, Currency.Pln));
        atSummary.LimitReached.ShouldBeTrue();
    }

    [Fact]
    public async Task ARemovedLimit_IsNoLimit()
    {
        var bucket = scenario.Savings("Car");
        scenario.Limit(bucket, 100m);
        scenario.Deposit(bucket, 100m, daysAgo: 50);
        scenario.Limit(bucket, null, daysAgo: 40);

        var summary = (await Summary(bucket)).ShouldNotBeNull();

        summary.Limit.ShouldBeNull();
        summary.LimitReached.ShouldBeFalse();
    }

    [Fact]
    public async Task DueAndShortfall_SumAllThePlansOfTheBucket_EndedOnesIncluded_AndNoOtherBucketsPlans()
    {
        var car = scenario.Savings("Car");
        var holiday = scenario.Savings("Holiday");
        var running = scenario.Plan(car, 100m, November);
        scenario.Deposit(car, 50m, plan: running.PlanId);
        scenario.Plan(car, 10m, October, to: October);
        scenario.Plan(holiday, 1000m, October);

        // Running: 300 accrued, 50 paid (250 due, 150 of it a shortfall); the ended one owes 10; the other bucket's plan is not counted.
        var summary = (await Summary(car)).ShouldNotBeNull();

        summary.DueByPlans.ShouldBe(Money.From(260m, Currency.Pln));
        summary.Shortfall.ShouldBe(Money.From(160m, Currency.Pln));

        var plans = (await new Application.Plans.GetPlansHandler(scenario.Loader, scenario.Clock)
            .Handle(new Contracts.V1.Plans.GetPlans(car.Id, IncludeEnded: true), Cancellation)).Value;
        plans.Aggregate(Money.Zero(Currency.Pln), (sum, plan) => sum + plan.DueNow).ShouldBe(summary.DueByPlans);
        plans.Aggregate(Money.Zero(Currency.Pln), (sum, plan) => sum + plan.Shortfall).ShouldBe(summary.Shortfall);
    }

    [Fact]
    public async Task TheHandler_PutsTheAttentionListBesideTheBuckets_OfTheActiveBucketsOnly()
    {
        var car = scenario.Savings("Car");
        var plan = scenario.Plan(car, 100m, November);
        var old = scenario.Savings("Old", status: BucketStatus.Archived);
        scenario.Plan(old, 100m, November);

        var overview = (await Overview()).Value;

        overview.Attention.ShouldBe([new AttentionItemDto(AttentionKind.PlanShortfall, car.Id, plan.Id, null, Money.From(200m, Currency.Pln), November)]);
    }

    [Fact]
    public async Task WithNothingToAttendTo_TheListIsEmpty() =>
        (await Overview()).Value.Attention.ShouldBeEmpty();

    private async Task<BucketSummaryDto?> Summary(Bucket bucket) =>
        (await Overview()).Value.Buckets.SingleOrDefault(summary => summary.Id == bucket.Id);

    private Task<FluentResults.Result<BudgetOverviewDto>> Overview() =>
        new GetBudgetOverviewHandler(scenario.Loader, new FakeFxRateProvider(), scenario.Clock).Handle(new GetBudgetOverview(), Cancellation).AsTask();
}
