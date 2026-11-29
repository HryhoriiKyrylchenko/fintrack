using FinTrack.Budget.Application.Overview;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Application.Tests.Overview;

/// <summary>
/// The overview's "needs attention" list (plan 1b B19, step 13): each kind with its amount, month and ids, the cases that give none,
/// and the order (kind, then oldest month, then the replay order of the plans and loans).
/// </summary>
public class AttentionListTests
{
    private static readonly YearMonth January = new(2026, 1);
    private static readonly YearMonth December = new(2025, 12);
    private static readonly YearMonth November = new(2025, 11);
    private static readonly YearMonth October = new(2025, 10);

    private readonly ReadScenario scenario = new();
    private readonly Bucket car;

    public AttentionListTests() => car = scenario.Savings("Car");

    [Fact]
    public void WithoutPlansOrLoans_ThereIsNothing() =>
        Attention().ShouldBeEmpty();

    [Fact]
    public void APlanWithAShortfall_IsAnItemWithTheShortfallSinceTheOldestUnsettledMonth()
    {
        // 100 a month from October: 150 contributed settles October and half of November; 300 accrued before January.
        var plan = scenario.Plan(car, 100m, October);
        scenario.Deposit(car, 150m, plan: plan.PlanId);

        Attention().ShouldBe([new AttentionItemDto(AttentionKind.PlanShortfall, car.Id, plan.Id, null, Pln(150m), November)]);
    }

    [Fact]
    public void APlanThatEndsInTheFarFuture_StillGivesItsShortfallItem_Quickly()
    {
        var plan = scenario.Plan(car, 100m, October, to: new YearMonth(9999, 12));

        Attention().ShouldBe([new AttentionItemDto(AttentionKind.PlanShortfall, car.Id, plan.Id, null, Pln(300m), October)]);
    }

    [Fact]
    public void AMonthThatIsOnlyDueThisMonth_IsNoShortfall()
    {
        scenario.Plan(car, 100m, January);

        Attention().ShouldBeEmpty();
    }

    [Fact]
    public void AnEndedPlanWithAShortfall_IsStillAnItem()
    {
        var plan = scenario.Plan(car, 100m, October, to: November);

        Attention().ShouldBe([new AttentionItemDto(AttentionKind.PlanShortfall, car.Id, plan.Id, null, Pln(200m), October)]);
    }

    [Fact]
    public void APlanPaidUp_IsNoItem()
    {
        var plan = scenario.Plan(car, 100m, November);
        scenario.Deposit(car, 300m, plan: plan.PlanId);

        Attention().ShouldBeEmpty();
    }

    [Fact]
    public void AWaivedShortfall_IsNoItem()
    {
        var plan = scenario.Plan(car, 100m, November);
        scenario.Waive(plan, 200m);

        Attention().ShouldBeEmpty();
    }

    [Fact]
    public void ALoanBehindItsRepaymentPlan_IsAnItemAtItsLender_WithoutThePlanId()
    {
        // 100 a month from November: 200 expected by the end of December, 50 repaid.
        var borrow = scenario.Borrow(car, 600m);
        scenario.Schedule(borrow, 100m, November);
        scenario.Repay(borrow, 50m);

        Attention().ShouldBe([new AttentionItemDto(AttentionKind.RepaymentBehind, car.Id, null, borrow.Id, Pln(150m), November)]);
    }

    [Fact]
    public void ALoanBehindOnlyInTheCurrentMonth_IsNoItem()
    {
        var borrow = scenario.Borrow(car, 600m);
        scenario.Schedule(borrow, 100m, January);

        Attention().ShouldBeEmpty();
    }

    [Fact]
    public void ALoanThatCaughtUp_OrWasClosed_OrHasNoSchedule_IsNoItem()
    {
        var caughtUp = scenario.Borrow(car, 600m);
        scenario.Schedule(caughtUp, 100m, November);
        scenario.Repay(caughtUp, 200m);
        var closed = scenario.Borrow(car, 100m);
        scenario.Schedule(closed, 50m, October);
        scenario.Repay(closed, 100m);
        scenario.Borrow(car, 300m);

        Attention().ShouldBeEmpty();
    }

    [Fact]
    public void APlanOnABucketAtItsLimit_IsAnItemWithTheLimitSinceTheMonthItWasReached()
    {
        scenario.Limit(car, 300m);
        scenario.Deposit(car, 300m, daysAgo: 60);
        var plan = scenario.Plan(car, 100m, December);

        Attention().ShouldBe([new AttentionItemDto(AttentionKind.LimitReached, car.Id, plan.Id, null, Pln(300m), November)]);
    }

    [Fact]
    public void TheLimitSince_RestartsWhenTheLimitWasRaisedAndReachedAgain()
    {
        scenario.Limit(car, 300m);
        scenario.Deposit(car, 300m, daysAgo: 60);
        scenario.Limit(car, 400m, daysAgo: 40);
        scenario.Deposit(car, 100m, daysAgo: 20);
        var plan = scenario.Plan(car, 100m, December);

        Attention().ShouldBe([new AttentionItemDto(AttentionKind.LimitReached, car.Id, plan.Id, null, Pln(400m), December)]);
    }

    [Fact]
    public void ALimitNotReached_AnEndedPlan_AndABucketWithoutAPlan_GiveNoLimitItem()
    {
        var below = scenario.Savings("Below");
        scenario.Limit(below, 500m);
        scenario.Deposit(below, 100m);
        scenario.Plan(below, 10m, new YearMonth(2026, 1));

        var ended = scenario.Savings("Ended");
        scenario.Limit(ended, 100m);
        scenario.Deposit(ended, 100m);
        scenario.Plan(ended, 10m, October, to: October);

        var planless = scenario.Savings("Planless");
        scenario.Limit(planless, 100m);
        scenario.Deposit(planless, 100m);

        // The ended plan has a shortfall (October never paid), which is its own item; there is no limit item.
        Attention().Select(item => item.Kind).ShouldBe([AttentionKind.PlanShortfall]);
    }

    [Fact]
    public void ItemsAreOrderedByKind_ThenOldestFirst_AndTiesKeepTheReplayOrder()
    {
        scenario.Limit(car, 300m);
        scenario.Deposit(car, 300m, daysAgo: 60);
        var limitPlan = scenario.Plan(car, 100m, December, daysAgo: 90);

        var lender = scenario.Savings("Lender");
        var borrow = scenario.Borrow(lender, 600m);
        scenario.Schedule(borrow, 100m, November);

        var newer = scenario.Savings("Newer");
        var newerPlan = scenario.Plan(newer, 10m, December, daysAgo: 89);
        var older = scenario.Savings("Older");
        var olderPlan = scenario.Plan(older, 10m, October, daysAgo: 88);
        var tieFirst = scenario.Savings("TieFirst");
        var tieFirstPlan = scenario.Plan(tieFirst, 10m, November, daysAgo: 87);
        var tieSecond = scenario.Savings("TieSecond");
        var tieSecondPlan = scenario.Plan(tieSecond, 10m, November, daysAgo: 86);

        var items = Attention();

        items.Select(item => (item.Kind, item.PlanId, item.LoanId)).ShouldBe(
        [
            (AttentionKind.PlanShortfall, (Guid?)olderPlan.Id, (Guid?)null),
            (AttentionKind.PlanShortfall, tieFirstPlan.Id, null),
            (AttentionKind.PlanShortfall, tieSecondPlan.Id, null),
            (AttentionKind.PlanShortfall, newerPlan.Id, null),
            (AttentionKind.RepaymentBehind, null, borrow.Id),
            (AttentionKind.LimitReached, limitPlan.Id, null),
        ]);
    }

    [Fact]
    public void AnArchivedBucket_GivesNoItems()
    {
        var old = scenario.Savings("Old", status: BucketStatus.Archived);
        scenario.Plan(old, 100m, October);
        scenario.Limit(old, 100m);
        scenario.Deposit(old, 100m);
        var borrow = scenario.Borrow(old, 100m);
        scenario.Schedule(borrow, 50m, October);

        Attention().ShouldBeEmpty();
    }

    [Fact]
    public void ALimitItemAndALoanItem_AreBothListed_ByKind()
    {
        scenario.Limit(car, 300m);
        scenario.Deposit(car, 300m, daysAgo: 60);
        scenario.Plan(car, 100m, December);
        var borrow = scenario.Borrow(car, 100m);
        scenario.Schedule(borrow, 20m, November);

        Attention().Select(item => item.Kind).ShouldBe([AttentionKind.RepaymentBehind, AttentionKind.LimitReached]);
    }

    private IReadOnlyList<AttentionItemDto> Attention()
    {
        var state = scenario.State;
        var active = scenario.Store.Buckets.Where(bucket => bucket.Status == BucketStatus.Active).Select(bucket => bucket.BucketId).ToHashSet();
        return AttentionList.Build(state, active);
    }

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
