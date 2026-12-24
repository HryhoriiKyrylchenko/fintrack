using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Overview;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using Contract = FinTrack.Budget.Contracts.V1.Buckets;
using DomainBucket = FinTrack.Budget.Domain.Buckets.Bucket;
using DomainStatus = FinTrack.Budget.Domain.Buckets.BucketStatus;

namespace FinTrack.Budget.Application.Tests.Buckets;

/// <summary>
/// <c>SetBucketGoal</c> (plan 2 step 25, C16) against in-memory fakes, and the goal shown by the bucket list and the overview. Today is
/// 15 January 2026.
/// </summary>
public class SetBucketGoalHandlerTests
{
    private static readonly YearMonth Current = new(2026, 1);

    private readonly ReadScenario scenario = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Scenario row 16: Car holds 2 800.00, has 200.00 due (this month is skipped), saves 500.00 a month, limit 5 000.00 from today.
    [Fact]
    public async Task ScenarioRow16_RequiredIs200_AndTheForecastIsFourMonthsAhead()
    {
        var car = Car();
        scenario.Ledger.Version = 7;

        (await Handle(car.Id, Current.AddMonths(10))).IsSuccess.ShouldBeTrue();

        scenario.Log.Calls.ShouldBe(["version", "settings", "buckets", "journal", "version", "commit"]);
        var commit = scenario.Ledger.Commits.ShouldHaveSingleItem();
        commit.ExpectedVersion.ShouldBe(7);
        commit.Appends.ShouldBeEmpty();
        var saved = commit.Saves.ShouldHaveSingleItem().ShouldBeOfType<DomainBucket>();
        saved.Id.ShouldBe(car.Id);
        saved.Version.ShouldBe(car.Version);
        saved.TargetMonth.ShouldBe(Current.AddMonths(10));

        Apply(saved);
        var expected = new Contract.GoalDto(Current.AddMonths(10), Pln(200m), Current.AddMonths(4));
        (await Buckets()).ShouldHaveSingleItem().Goal.ShouldBe(expected);
        (await Summary(car)).Goal.ShouldBe(expected);
    }

    [Fact]
    public async Task ABucketWithoutAGoal_ShowsNone()
    {
        var car = Car();

        (await Buckets()).ShouldHaveSingleItem().Goal.ShouldBeNull();
        (await Summary(car)).Goal.ShouldBeNull();
    }

    [Fact]
    public async Task AnUnknownBucket_IsNotFound_BeforeTheSettings()
    {
        scenario.Store.Settings = null;

        (await Handle(Guid.CreateVersion7(), Current)).ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithoutSettings_ItIsRefused_BeforeTheBucketsStatus(bool setting)
    {
        var bucket = scenario.Savings("Car", status: DomainStatus.Archived);
        scenario.Store.Settings = null;

        (await Handle(bucket.Id, setting ? Current : null)).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(null)]
    public async Task AnArchivedBucket_IsRefused_BeforeTheMonth_AndWhenClearing(int? monthsAhead)
    {
        var bucket = scenario.Savings("Car", status: DomainStatus.Archived);

        var result = await Handle(bucket.Id, monthsAhead is { } ahead ? Current.AddMonths(ahead) : null);

        result.ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task APastMonth_IsRefused_BeforeTheMissingLimit()
    {
        var bucket = scenario.Savings("Car");

        (await Handle(bucket.Id, Current.Previous())).ShouldFailWith(BudgetErrorCodes.GoalMonthPast, ErrorKind.BusinessRule);
        (await Handle(bucket.Id, Current)).ShouldFailWith(BudgetErrorCodes.GoalLimitRequired, ErrorKind.BusinessRule);
        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARemovedLimit_IsNoLimit_AndUnallocatedHasNone()
    {
        var bucket = scenario.Savings("Car");
        scenario.Limit(bucket, 100m);
        scenario.Limit(bucket, null, daysAgo: 1);
        var unallocated = scenario.Unallocated(Currency.Pln);

        (await Handle(bucket.Id, Current)).ShouldFailWith(BudgetErrorCodes.GoalLimitRequired, ErrorKind.BusinessRule);
        (await Handle(unallocated.Id, Current)).ShouldFailWith(BudgetErrorCodes.GoalLimitRequired, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task AnInvestmentBucket_MayHaveAGoal()
    {
        var bucket = scenario.Investment("Crypto");
        scenario.Limit(bucket, 100m);

        (await Handle(bucket.Id, Current)).IsSuccess.ShouldBeTrue();

        scenario.Ledger.Commits.ShouldHaveSingleItem();
    }

    // 31 January 23:30 UTC is already February in Warsaw.
    [Fact]
    public async Task TheCurrentMonth_IsTheOwners()
    {
        var car = Car();
        scenario.Clock.Set(new DateTimeOffset(2026, 1, 31, 23, 30, 0, TimeSpan.Zero));

        (await Handle(car.Id, Current)).ShouldFailWith(BudgetErrorCodes.GoalMonthPast, ErrorKind.BusinessRule);
        (await Handle(car.Id, Current.Next())).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task TheSameMonthAgain_WritesNothing()
    {
        var car = Car();
        Apply(car.WithTargetMonth(Current.AddMonths(10)));

        (await Handle(car.Id, Current.AddMonths(10))).IsSuccess.ShouldBeTrue();

        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheSameMonthAgain_IsStillChecked()
    {
        var bucket = scenario.Savings("Car");
        Apply(bucket.WithTargetMonth(Current));

        (await Handle(bucket.Id, Current)).ShouldFailWith(BudgetErrorCodes.GoalLimitRequired, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task Clearing_NeedsNoLimit_AndClearingAnAbsentGoalWritesNothing()
    {
        var bucket = scenario.Savings("Car");

        (await Handle(bucket.Id, null)).IsSuccess.ShouldBeTrue();
        scenario.Ledger.Commits.ShouldBeEmpty();

        Apply(bucket.WithTargetMonth(Current.Previous()));
        (await Handle(bucket.Id, null)).IsSuccess.ShouldBeTrue();
        scenario.Ledger.Commits.ShouldHaveSingleItem().Saves.ShouldHaveSingleItem().ShouldBeOfType<DomainBucket>().TargetMonth.ShouldBeNull();
    }

    [Fact]
    public async Task ALimitRemovedLater_KeepsTheGoal_WithoutFigures()
    {
        var car = Car();
        Apply(car.WithTargetMonth(Current.AddMonths(10)));
        scenario.Limit(car, null, daysAgo: 0);

        (await Summary(car)).Goal.ShouldBe(new Contract.GoalDto(Current.AddMonths(10)));
    }

    [Fact]
    public async Task APassedTargetMonth_HasNoRequiredAmount_ButStillAForecast()
    {
        var car = Car();
        Apply(car.WithTargetMonth(Current.Previous()));

        (await Summary(car)).Goal.ShouldBe(new Contract.GoalDto(Current.Previous(), null, Current.AddMonths(4)));
    }

    [Fact]
    public async Task AReachedLimit_RequiresNothing_AlsoAfterTheTargetMonth()
    {
        var bucket = scenario.Savings("Car");
        scenario.Limit(bucket, 100m);
        scenario.Deposit(bucket, 100m);
        Apply(bucket.WithTargetMonth(Current.Previous()));

        (await Summary(bucket)).Goal.ShouldBe(new Contract.GoalDto(Current.Previous(), Pln(0m), Current));
    }

    [Fact]
    public async Task AnOpenShiftPause_LeavesNoForecast()
    {
        var bucket = scenario.Savings("Car");
        scenario.Limit(bucket, 1000m);
        var plan = scenario.Plan(bucket, 100m, Current, Current.AddMonths(20), daysAgo: 0);
        scenario.Pause(plan, Current.Next(), null, PauseMode.Shift, daysAgo: 0);
        Apply(bucket.WithTargetMonth(Current.AddMonths(9)));

        (await Summary(bucket)).Goal.ShouldBe(new Contract.GoalDto(Current.AddMonths(9), Pln(100m), null));
    }

    [Fact]
    public async Task AnArchivedBucket_ListedOnRequest_ShowsItsGoalWithFigures()
    {
        var bucket = scenario.Savings("Car", status: DomainStatus.Archived);
        scenario.Limit(bucket, 100m);
        Apply(bucket.WithTargetMonth(Current.AddMonths(2)));

        (await Buckets(includeArchived: true)).ShouldHaveSingleItem().Goal.ShouldBe(new Contract.GoalDto(Current.AddMonths(2), Pln(33.34m)));
        (await Buckets()).ShouldBeEmpty();
    }

    // A replay of an entry whose bucket is missing throws, so an answer shows that nothing was replayed.
    [Fact]
    public async Task TheBucketList_ReplaysOnlyForAGoal()
    {
        var car = scenario.Savings("Car");
        var missing = scenario.Savings("Missing");
        scenario.Deposit(missing, 100m);
        scenario.Store.Buckets.RemoveAll(bucket => bucket.Id == missing.Id);

        (await Buckets()).ShouldHaveSingleItem().Goal.ShouldBeNull();

        Apply(car.WithTargetMonth(Current));
        await Should.ThrowAsync<Exception>(() => Buckets());
    }

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private DomainBucket Car()
    {
        var car = scenario.Savings("Car");
        scenario.Opening(car, 2000m, daysAgo: 75);
        var plan = scenario.Plan(car, 500m, Current.AddMonths(-2));
        scenario.Deposit(car, 500m, daysAgo: 60, plan: plan.PlanId);
        scenario.Deposit(car, 300m, daysAgo: 30, plan: plan.PlanId);
        scenario.Pause(plan, Current, Current, PauseMode.Skip, daysAgo: 1);
        scenario.Limit(car, 5000m, daysAgo: 0);
        return car;
    }

    // The fake ledger records commits and does not apply them.
    private void Apply(DomainBucket bucket) =>
        scenario.Store.Buckets[scenario.Store.Buckets.FindIndex(stored => stored.Id == bucket.Id)] = bucket;

    private Task<FluentResults.Result> Handle(Guid bucket, YearMonth? target) =>
        new SetBucketGoalHandler(scenario.Loader, scenario.Ledger, scenario.Clock).Handle(new SetBucketGoal(bucket, target), Cancellation).AsTask();

    private async Task<IReadOnlyList<Contract.BucketDto>> Buckets(bool includeArchived = false) =>
        (await new GetBucketsHandler(scenario.Loader, scenario.Clock).Handle(new Contract.GetBuckets(includeArchived), Cancellation)).Value;

    private async Task<BucketSummaryDto> Summary(DomainBucket bucket) =>
        (await new GetBudgetOverviewHandler(scenario.Loader, new FakeFxRateProvider(), scenario.Clock).Handle(new GetBudgetOverview(), Cancellation))
            .Value.Buckets.Single(summary => summary.Id == bucket.Id);
}
