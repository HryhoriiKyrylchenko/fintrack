using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using Model = FinTrack.Budget.Domain.Plans;

namespace FinTrack.Budget.Application.Tests.Journal;

/// <summary>
/// <c>GetJournal</c>'s <c>planId</c> filter (plan 1b B19): a plan's creation, changes, pauses and their changes, waivers, linked
/// deposits and transfers, and reversals of any of them, and nothing else.
/// </summary>
public class GetJournalPlanFilterTests
{
    private static readonly YearMonth October = new(2025, 10);
    private static readonly YearMonth November = new(2025, 11);

    private readonly ReadScenario scenario = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThePlanFilter_KeepsEveryEntryOfThePlan_AndNoOthers()
    {
        var car = scenario.Savings("Car");
        var holiday = scenario.Savings("Holiday");
        var plan = scenario.Plan(car, 100m, October);
        var other = scenario.Plan(holiday, 10m, October);
        var change = scenario.ChangeAmount(plan, 120m, November);
        var end = scenario.End(plan, new YearMonth(2026, 6));
        var pause = scenario.Pause(plan, November, November, Model.PauseMode.Skip);
        var pauseChange = scenario.ChangePause(pause, November, null, Model.PauseMode.Shift);
        var linkedDeposit = scenario.Deposit(car, 40m, daysAgo: 30, plan: plan.PlanId);
        var linkedTransfer = scenario.Transfer(holiday, car, 5m, daysAgo: 20, plan: plan.PlanId);
        scenario.Deposit(car, 7m, daysAgo: 25);
        scenario.Deposit(holiday, 8m, daysAgo: 24, plan: other.PlanId);
        scenario.ChangeAmount(other, 11m, November);
        var waiver = scenario.Waive(plan, 50m, daysAgo: 2);
        var undo = scenario.Reverse(linkedDeposit);

        (await Ids(new GetJournal(PlanId: plan.Id))).ShouldBe([undo.Id, waiver.Id, linkedTransfer.Id, linkedDeposit.Id, pauseChange.Id, pause.Id, end.Id, change.Id, plan.Id]);
    }

    [Fact]
    public async Task APlanFilter_OfAReversedPlan_StillShowsItsHistory()
    {
        var car = scenario.Savings("Car");
        var plan = scenario.Plan(car, 100m, October);
        var undo = scenario.Reverse(plan);

        (await Ids(new GetJournal(PlanId: plan.Id))).ShouldBe([undo.Id, plan.Id]);
    }

    [Fact]
    public async Task APlanFilter_CombinesWithTheOtherFilters()
    {
        var car = scenario.Savings("Car");
        var holiday = scenario.Savings("Holiday");
        var plan = scenario.Plan(car, 100m, October);
        var early = scenario.Deposit(car, 40m, daysAgo: 30, plan: plan.PlanId);
        var late = scenario.Deposit(car, 40m, daysAgo: 3, plan: plan.PlanId);
        var transfer = scenario.Transfer(holiday, car, 5m, daysAgo: 20, plan: plan.PlanId);

        (await Ids(new GetJournal(PlanId: plan.Id, From: ReadScenario.Today.AddDays(-10)))).ShouldBe([late.Id]);
        (await Ids(new GetJournal(PlanId: plan.Id, BucketId: holiday.Id))).ShouldBe([transfer.Id]);
        (await Ids(new GetJournal(PlanId: plan.Id, Limit: 1))).ShouldBe([late.Id]);
        (await Ids(new GetJournal(PlanId: plan.Id, BucketId: car.Id, To: ReadScenario.Today.AddDays(-25)))).ShouldBe([early.Id, plan.Id]);
    }

    [Fact]
    public async Task APlanFilter_OfAnUnknownPlan_OrAnotherEntry_IsPlanNotFound()
    {
        var car = scenario.Savings("Car");
        var deposit = scenario.Deposit(car, 5m);

        (await Journal(new GetJournal(PlanId: Guid.CreateVersion7()))).ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        (await Journal(new GetJournal(PlanId: deposit.Id))).ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
    }

    private async Task<List<Guid>> Ids(GetJournal query) =>
        [.. (await Journal(query)).Value.Entries.Select(entry => entry.Id)];

    private Task<FluentResults.Result<JournalPageDto>> Journal(GetJournal query) =>
        new GetJournalHandler(scenario.Loader).Handle(query, Cancellation).AsTask();
}
