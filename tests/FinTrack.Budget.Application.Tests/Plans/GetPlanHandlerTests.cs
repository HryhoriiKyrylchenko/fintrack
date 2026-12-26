using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using Model = FinTrack.Budget.Domain.Plans;

namespace FinTrack.Budget.Application.Tests.Plans;

/// <summary>
/// <c>GetPlan</c> (plan 1b B19) against in-memory fakes: one plan with its versions, pauses and period table, every state of a month
/// appearing in a table, the credit attributed oldest first with contributions before waivers.
/// </summary>
public class GetPlanHandlerTests
{
    private static readonly YearMonth January = new(2026, 1);
    private static readonly YearMonth February = new(2026, 2);
    private static readonly YearMonth March = new(2026, 3);
    private static readonly YearMonth December = new(2025, 12);
    private static readonly YearMonth November = new(2025, 11);
    private static readonly YearMonth October = new(2025, 10);

    private readonly ReadScenario scenario = new();
    private readonly Bucket car;

    public GetPlanHandlerTests() => car = scenario.Savings("Car");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BeforeTheFirstRun_IsSettingsNotFound()
    {
        scenario.Store.Settings = null;

        (await Plan(Guid.CreateVersion7())).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task AnUnknownPlan_AReversedOne_AndAnIdOfAnotherEntry_ArePlanNotFound()
    {
        var plan = scenario.Plan(car, 100m, October);
        var deposit = scenario.Deposit(car, 10m);
        var reversed = scenario.Plan(car, 100m, October);
        scenario.Reverse(reversed);

        (await Plan(Guid.CreateVersion7())).ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        (await Plan(reversed.Id)).ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        (await Plan(deposit.Id)).ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        (await Plan(plan.Id)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task TheDetail_StartsWithTheSummaryFields_AndListsVersionsAndPauses()
    {
        var plan = scenario.Plan(car, 100m, October, to: new YearMonth(2026, 6));
        var change = scenario.ChangeAmount(plan, 120m, January);
        var laterPause = scenario.Pause(plan, February, February, Model.PauseMode.Skip, daysAgo: 70);
        var earlierPause = scenario.Pause(plan, November, November, Model.PauseMode.Skip, daysAgo: 75);
        scenario.ChangePause(laterPause, February, March, Model.PauseMode.Shift);

        var detail = (await Plan(plan.Id)).Value;
        var summary = (await new GetPlansHandler(scenario.Loader, scenario.Clock).Handle(new GetPlans(), Cancellation)).Value.ShouldHaveSingleItem();

        detail.Id.ShouldBe(summary.Id);
        detail.BucketId.ShouldBe(summary.BucketId);
        detail.Amount.ShouldBe(summary.Amount);
        detail.ValidFrom.ShouldBe(summary.ValidFrom);
        detail.ValidTo.ShouldBe(summary.ValidTo);
        detail.EffectiveEnd.ShouldBe(summary.EffectiveEnd);
        detail.Status.ShouldBe(summary.Status);
        detail.DueNow.ShouldBe(summary.DueNow);
        detail.Shortfall.ShouldBe(summary.Shortfall);
        detail.Prepaid.ShouldBe(summary.Prepaid);
        detail.CurrentPause.ShouldBe(summary.CurrentPause);

        detail.Versions.ShouldBe([new PlanVersionDto(plan.Id, October, Pln(100m)), new PlanVersionDto(change.Id, January, Pln(120m))]);
        detail.Pauses.ShouldBe(
        [
            new PlanPauseDto(earlierPause.Id, November, November, PauseMode.Skip),
            new PlanPauseDto(laterPause.Id, February, March, PauseMode.Shift),
        ]);
    }

    [Fact]
    public async Task AVersion_IsSuperseded_WhenALaterOneStartsInTheSameMonth()
    {
        var plan = scenario.Plan(car, 100m, October);
        var first = scenario.ChangeAmount(plan, 120m, January);
        var second = scenario.ChangeAmount(plan, 130m, January);
        var last = scenario.ChangeAmount(plan, 140m, January);
        var other = scenario.ChangeAmount(plan, 150m, February);

        var detail = (await Plan(plan.Id)).Value;

        detail.Versions.ShouldBe(
        [
            new PlanVersionDto(plan.Id, October, Pln(100m), SupersededInSameMonth: false),
            new PlanVersionDto(first.Id, January, Pln(120m), SupersededInSameMonth: true),
            new PlanVersionDto(second.Id, January, Pln(130m), SupersededInSameMonth: true),
            new PlanVersionDto(last.Id, January, Pln(140m), SupersededInSameMonth: false),
            new PlanVersionDto(other.Id, February, Pln(150m), SupersededInSameMonth: false),
        ]);
        detail.Periods.Single(row => row.Month == January).Accrued.ShouldBe(Pln(140m));
    }

    [Fact]
    public async Task ALaterChangeForAnEarlierMonth_SupersedesNothing()
    {
        var plan = scenario.Plan(car, 100m, October);
        scenario.ChangeAmount(plan, 120m, February);
        scenario.ChangeAmount(plan, 110m, January);

        var detail = (await Plan(plan.Id)).Value;

        detail.Versions.Select(version => version.From).ShouldBe([October, February, January]);
        detail.Versions.ShouldAllBe(version => !version.SupersededInSameMonth);
    }

    [Fact]
    public async Task TheFirstVersion_IsSupersededByAChangeFromThePlansFirstMonth_UntilThatChangeIsReversed()
    {
        var plan = scenario.Plan(car, 100m, October);
        var change = scenario.ChangeAmount(plan, 120m, October);

        (await Plan(plan.Id)).Value.Versions.Select(version => version.SupersededInSameMonth).ShouldBe([true, false]);

        scenario.Reverse(change);

        (await Plan(plan.Id)).Value.Versions.ShouldHaveSingleItem().SupersededInSameMonth.ShouldBeFalse();
    }

    [Fact]
    public async Task TheTable_ShowsPaidPartlyPaidUnpaidAndFutureMonths()
    {
        // 100 a month from October to March, 250 contributed oldest first: October and November paid, December half, January nothing.
        var plan = scenario.Plan(car, 100m, October, to: March);
        scenario.Deposit(car, 250m, plan: plan.PlanId);

        var periods = (await Plan(plan.Id)).Value.Periods;

        periods.ShouldBe(
        [
            Row(October, 100m, 100m, PlanPeriodState.Paid),
            Row(November, 100m, 100m, PlanPeriodState.Paid),
            Row(December, 100m, 50m, PlanPeriodState.PartlyPaid),
            Row(January, 100m, 0m, PlanPeriodState.Unpaid),
            Row(February, 100m, 0m, PlanPeriodState.Future),
            Row(March, 100m, 0m, PlanPeriodState.Future),
        ]);
    }

    [Fact]
    public async Task APrepayment_SettlesFutureMonths()
    {
        var plan = scenario.Plan(car, 100m, December, to: February);
        scenario.Deposit(car, 250m, plan: plan.PlanId);

        var detail = (await Plan(plan.Id)).Value;

        detail.Periods.Select(row => (row.Month, row.Settled, row.State)).ShouldBe(
        [
            (December, Pln(100m), PlanPeriodState.Paid),
            (January, Pln(100m), PlanPeriodState.Paid),
            (February, Pln(50m), PlanPeriodState.Future),
        ]);
        detail.Prepaid.ShouldBe(Pln(50m));
    }

    [Fact]
    public async Task AWaiver_SettlesAfterTheContributions_AndTheMonthItSettledIsWaived()
    {
        // November and December accrue 200; 100 contributed settles November, the waiver of 100 settles December (not January).
        var plan = scenario.Plan(car, 100m, November);
        scenario.Deposit(car, 100m, daysAgo: 20, plan: plan.PlanId);
        scenario.Waive(plan, 100m);

        var periods = (await Plan(plan.Id)).Value.Periods;

        periods.ShouldBe(
        [
            Row(November, 100m, 100m, PlanPeriodState.Paid),
            Row(December, 100m, 100m, PlanPeriodState.Waived, waived: 100m),
            Row(January, 100m, 0m, PlanPeriodState.Unpaid),
        ]);
    }

    [Fact]
    public async Task AShiftPause_AndASkipPause_AccrueNothing_AndAreMarkedByTheirMode()
    {
        var plan = scenario.Plan(car, 100m, October);
        scenario.Pause(plan, November, November, Model.PauseMode.Shift);
        scenario.Pause(plan, December, December, Model.PauseMode.Skip);

        var periods = (await Plan(plan.Id)).Value.Periods;

        periods.ShouldBe(
        [
            Row(October, 100m, 0m, PlanPeriodState.Unpaid),
            Row(November, 0m, 0m, PlanPeriodState.Paused),
            Row(December, 0m, 0m, PlanPeriodState.Skipped),
            Row(January, 100m, 0m, PlanPeriodState.Unpaid),
        ]);
    }

    [Fact]
    public async Task AMonthTheLimitLeftNoRoomFor_IsCappedByLimit()
    {
        scenario.Limit(car, 300m);
        scenario.Deposit(car, 300m, daysAgo: 60);
        var plan = scenario.Plan(car, 100m, December);

        var periods = (await Plan(plan.Id)).Value.Periods;

        periods.ShouldBe([Row(December, 0m, 0m, PlanPeriodState.CappedByLimit), Row(January, 0m, 0m, PlanPeriodState.CappedByLimit)]);
    }

    [Fact]
    public async Task AMonthTheLimitCapsOnlyInPart_GetsItsPaymentStateWithTheSmallerAccrual()
    {
        scenario.Limit(car, 350m);
        scenario.Deposit(car, 300m, daysAgo: 60);
        var plan = scenario.Plan(car, 100m, December);

        var periods = (await Plan(plan.Id)).Value.Periods;

        periods.ShouldBe([Row(December, 50m, 0m, PlanPeriodState.Unpaid), Row(January, 50m, 0m, PlanPeriodState.Unpaid)]);
    }

    [Fact]
    public async Task WithAnEnd_TheTableRunsThroughIt_AndWithoutOne_ThroughTheCurrentMonth()
    {
        var ended = scenario.Plan(car, 100m, November, to: December);
        var open = scenario.Plan(car, 100m, November);

        (await Plan(ended.Id)).Value.Periods.Select(row => row.Month).ShouldBe([November, December]);
        (await Plan(open.Id)).Value.Periods.Select(row => row.Month).ShouldBe([November, December, January]);
    }

    [Fact]
    public async Task AnOpenShiftPause_LeavesTheEndUnknown_SoTheTableRunsThroughTheCurrentMonth()
    {
        var plan = scenario.Plan(car, 100m, November, to: new YearMonth(2026, 6));
        scenario.Pause(plan, January, null, Model.PauseMode.Shift);

        var detail = (await Plan(plan.Id)).Value;

        detail.EffectiveEnd.ShouldBeNull();
        detail.Periods.Select(row => row.Month).ShouldBe([November, December, January]);
        detail.Periods[^1].State.ShouldBe(PlanPeriodState.Paused);
    }

    [Fact]
    public async Task APlanThatStartsLaterWithoutAnEnd_HasNoPeriodsYet()
    {
        var plan = scenario.Plan(car, 100m, new YearMonth(2026, 3));

        (await Plan(plan.Id)).Value.Periods.ShouldBeEmpty();
    }

    [Fact]
    public async Task APlanThatStartsLaterWithAnEnd_ProjectsItsMonths()
    {
        var plan = scenario.Plan(car, 100m, February, to: March);

        (await Plan(plan.Id)).Value.Periods.ShouldBe([Row(February, 100m, 0m, PlanPeriodState.Future), Row(March, 100m, 0m, PlanPeriodState.Future)]);
    }

    [Fact]
    public async Task ReadsTheStateThroughTheLoader_AndWritesNothing()
    {
        var plan = scenario.Plan(car, 100m, October);

        (await Plan(plan.Id)).IsSuccess.ShouldBeTrue();

        scenario.Log.Calls.ShouldBe(["version", "settings", "buckets", "journal", "version"]);
        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    private static PlanPeriodDto Row(YearMonth month, decimal accrued, decimal settled, PlanPeriodState state, decimal waived = 0m) =>
        new(month, Pln(accrued), Pln(settled), state, Pln(waived));

    private Task<FluentResults.Result<PlanDetailDto>> Plan(Guid id) =>
        new GetPlanHandler(scenario.Loader, scenario.Clock).Handle(new GetPlan(id), Cancellation).AsTask();

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
