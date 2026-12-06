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
/// <c>GetPlans</c> (plan 1b B19) against in-memory fakes: the plans replayed for today in the order they were created, those that
/// still count by default and the ended ones on request, every field of the V1 contract; nothing is written.
/// </summary>
public class GetPlansHandlerTests
{
    private static readonly YearMonth January = new(2026, 1);
    private static readonly YearMonth December = new(2025, 12);
    private static readonly YearMonth November = new(2025, 11);
    private static readonly YearMonth October = new(2025, 10);

    private readonly ReadScenario scenario = new();
    private readonly Bucket car;

    public GetPlansHandlerTests() => car = scenario.Savings("Car");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BeforeTheFirstRun_IsSettingsNotFound()
    {
        scenario.Store.Settings = null;

        (await Plans(new GetPlans())).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task WithoutPlans_ThereAreNone() =>
        (await Plans(new GetPlans(IncludeEnded: true))).Value.ShouldBeEmpty();

    [Fact]
    public async Task APlan_CarriesEveryField()
    {
        // 100 a month from November, 150 contributed: 300 accrued through January, so 150 is due, 50 of it from earlier months.
        var plan = scenario.Plan(car, 100m, November);
        scenario.Deposit(car, 150m, plan: plan.PlanId);

        var listed = (await Plans(new GetPlans())).Value.ShouldHaveSingleItem();

        listed.ShouldBe(new PlanDto(plan.Id, car.Id, Pln(100m), November, null, null, PlanStatus.Active, Pln(150m), Pln(50m), Pln(0m), null));
    }

    [Fact]
    public async Task APlanPaidAhead_ShowsThePrepayment_AndNothingDue()
    {
        var plan = scenario.Plan(car, 100m, December, to: new YearMonth(2026, 6));
        scenario.Deposit(car, 400m, plan: plan.PlanId);

        var listed = (await Plans(new GetPlans())).Value.ShouldHaveSingleItem();

        listed.DueNow.ShouldBe(Pln(0m));
        listed.Shortfall.ShouldBe(Pln(0m));
        listed.Prepaid.ShouldBe(Pln(200m));
        listed.ValidTo.ShouldBe(new YearMonth(2026, 6));
        listed.EffectiveEnd.ShouldBe(new YearMonth(2026, 6));
    }

    [Fact]
    public async Task TheAmount_IsTheVersionInForceThisMonth()
    {
        var plan = scenario.Plan(car, 100m, October);
        scenario.ChangeAmount(plan, 120m, January);
        scenario.ChangeAmount(plan, 150m, new YearMonth(2026, 2));

        (await Plans(new GetPlans())).Value.ShouldHaveSingleItem().Amount.ShouldBe(Pln(120m));
    }

    [Fact]
    public async Task APlanThatStartsLater_ShowsItsFirstAmount()
    {
        var plan = scenario.Plan(car, 100m, new YearMonth(2026, 3));
        scenario.ChangeAmount(plan, 130m, new YearMonth(2026, 4));

        var listed = (await Plans(new GetPlans())).Value.ShouldHaveSingleItem();

        listed.Amount.ShouldBe(Pln(100m));
        listed.DueNow.ShouldBe(Pln(0m));
        listed.Status.ShouldBe(PlanStatus.Active);
    }

    [Fact]
    public async Task APauseCoveringThisMonth_IsTheCurrentPause_AndTheStatusIsPaused()
    {
        var plan = scenario.Plan(car, 100m, October, to: new YearMonth(2026, 6));
        var pause = scenario.Pause(plan, January, new YearMonth(2026, 2), Model.PauseMode.Shift);

        var listed = (await Plans(new GetPlans())).Value.ShouldHaveSingleItem();

        listed.Status.ShouldBe(PlanStatus.Paused);
        listed.CurrentPause.ShouldBe(new PlanPauseDto(pause.Id, January, new YearMonth(2026, 2), Contracts.V1.Plans.PauseMode.Shift));
        listed.ValidTo.ShouldBe(new YearMonth(2026, 6));
        listed.EffectiveEnd.ShouldBe(new YearMonth(2026, 8));
    }

    [Fact]
    public async Task APauseOfAnotherMonth_IsNoCurrentPause()
    {
        var plan = scenario.Plan(car, 100m, October);
        scenario.Pause(plan, November, November, Model.PauseMode.Skip);

        (await Plans(new GetPlans())).Value.ShouldHaveSingleItem().CurrentPause.ShouldBeNull();
    }

    [Fact]
    public async Task ABucketAtItsLimit_GivesThePlanTheLimitReachedStatus()
    {
        scenario.Limit(car, 300m);
        scenario.Deposit(car, 300m, daysAgo: 60);
        scenario.Plan(car, 100m, December);

        (await Plans(new GetPlans())).Value.ShouldHaveSingleItem().Status.ShouldBe(PlanStatus.LimitReached);
    }

    [Fact]
    public async Task ByDefault_AnEndedPlanThatOwesNothingIsLeftOut_AndOneWithAShortfallIsListed()
    {
        var running = scenario.Plan(car, 100m, October);
        var paid = scenario.Plan(car, 100m, October, to: November);
        scenario.Deposit(car, 200m, plan: paid.PlanId);
        var owing = scenario.Plan(car, 100m, October, to: November);
        scenario.Deposit(car, 50m, plan: owing.PlanId);

        var plans = (await Plans(new GetPlans())).Value;

        plans.Select(plan => plan.Id).ShouldBe([running.Id, owing.Id]);
        var ended = plans.Single(plan => plan.Id == owing.Id);
        ended.Status.ShouldBe(PlanStatus.Ended);
        ended.DueNow.ShouldBe(Pln(150m));
        ended.Shortfall.ShouldBe(Pln(150m));
    }

    [Fact]
    public async Task WithIncludeEnded_EveryPlanIsListed_InTheOrderTheyWereCreated()
    {
        var first = scenario.Plan(car, 100m, October, to: November);
        scenario.Deposit(car, 200m, plan: first.PlanId);
        var second = scenario.Plan(car, 50m, October, daysAgo: 80);
        var third = scenario.Plan(car, 70m, December, to: December, daysAgo: 85);

        (await Plans(new GetPlans(IncludeEnded: true))).Value.Select(plan => plan.Id).ShouldBe([first.Id, third.Id, second.Id]);
    }

    [Fact]
    public async Task TheBucketFilter_KeepsOnlyThePlansOfThatBucket()
    {
        var holiday = scenario.Savings("Holiday");
        var carPlan = scenario.Plan(car, 100m, October);
        var holidayPlan = scenario.Plan(holiday, 20m, October);

        (await Plans(new GetPlans(car.Id))).Value.Select(plan => plan.Id).ShouldBe([carPlan.Id]);
        (await Plans(new GetPlans(holiday.Id))).Value.Select(plan => plan.Id).ShouldBe([holidayPlan.Id]);
        (await Plans(new GetPlans())).Value.Select(plan => plan.Id).ShouldBe([carPlan.Id, holidayPlan.Id]);
    }

    [Fact]
    public async Task ABucketTheOwnerDoesNotHave_IsBucketNotFound()
    {
        scenario.Plan(car, 100m, October);

        (await Plans(new GetPlans(Guid.CreateVersion7()))).ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task AnArchivedBucket_MayBeNamed()
    {
        var old = scenario.Savings("Old", status: BucketStatus.Archived);

        (await Plans(new GetPlans(old.Id))).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task AReversedPlan_IsNoPlan()
    {
        var plan = scenario.Plan(car, 100m, October);
        scenario.Reverse(plan);

        (await Plans(new GetPlans(IncludeEnded: true))).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReadsTheStateThroughTheLoader_AndWritesNothing()
    {
        scenario.Plan(car, 100m, October);

        (await Plans(new GetPlans())).IsSuccess.ShouldBeTrue();

        scenario.Log.Calls.ShouldBe(["version", "settings", "buckets", "accounts", "journal", "version"]);
        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    // The contract's copies of the enums (Contracts may not reference Domain): their names are the JSON names, so the order and
    // the names must be the domain's. The mapping of each member to its namesake is in the tests above and in the period tests.
    [Fact]
    public void TheEnumCopies_MatchTheDomainsByName()
    {
        Enum.GetNames<PlanStatus>().ShouldBe(Enum.GetNames<Model.PlanStatus>());
        Enum.GetNames<PlanPeriodState>().ShouldBe(Enum.GetNames<Model.PlanPeriodState>());
    }

    private Task<FluentResults.Result<IReadOnlyList<PlanDto>>> Plans(GetPlans query) =>
        new GetPlansHandler(scenario.Loader, scenario.Clock).Handle(query, Cancellation).AsTask();

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
