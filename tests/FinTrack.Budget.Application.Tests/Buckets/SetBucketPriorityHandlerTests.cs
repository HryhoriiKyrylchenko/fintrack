using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Overview;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using Contract = FinTrack.Budget.Contracts.V1.Buckets;
using DomainBucket = FinTrack.Budget.Domain.Buckets.Bucket;
using DomainStatus = FinTrack.Budget.Domain.Buckets.BucketStatus;

namespace FinTrack.Budget.Application.Tests.Buckets;

/// <summary><c>SetBucketPriority</c> (plan 2 step 27, C14) against in-memory fakes, and the priority shown by the bucket list and the overview.</summary>
public class SetBucketPriorityHandlerTests
{
    private readonly ReadScenario scenario = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APriority_IsSavedUnderTheVersionRead_AndShownByTheReads()
    {
        var car = scenario.Savings("Car");
        var other = scenario.Savings("Other");
        scenario.Ledger.Version = 7;

        (await Handle(car.Id, 2)).IsSuccess.ShouldBeTrue();

        scenario.Log.Calls.ShouldBe(["version", "settings", "buckets", "journal", "version", "commit"]);
        var commit = scenario.Ledger.Commits.ShouldHaveSingleItem();
        commit.ExpectedVersion.ShouldBe(7);
        commit.Appends.ShouldBeEmpty();
        var saved = commit.Saves.ShouldHaveSingleItem().ShouldBeOfType<DomainBucket>();
        saved.Id.ShouldBe(car.Id);
        saved.Version.ShouldBe(car.Version);
        saved.Priority.ShouldBe(2);

        Apply(saved);
        var listed = await Buckets();
        listed.Select(bucket => bucket.Id).ShouldBe([car.Id, other.Id], ignoreOrder: true);
        listed.Single(bucket => bucket.Id == car.Id).Priority.ShouldBe(2);
        listed.Single(bucket => bucket.Id == other.Id).Priority.ShouldBeNull();
        (await Summaries()).Single(summary => summary.Id == car.Id).Priority.ShouldBe(2);
        (await Summaries()).Single(summary => summary.Id == other.Id).Priority.ShouldBeNull();
    }

    [Fact]
    public async Task WithoutSettings_ItIsSaved()
    {
        var car = scenario.Savings("Car");
        scenario.Store.Settings = null;

        (await Handle(car.Id, 1)).IsSuccess.ShouldBeTrue();

        scenario.Ledger.Commits.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(null)]
    public async Task AnUnknownBucket_IsNotFound(int? priority)
    {
        (await Handle(Guid.CreateVersion7(), priority)).ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);

        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(null)]
    public async Task AnArchivedBucket_IsRefused_AlsoForTheSameValueAndWhenClearing(int? priority)
    {
        var bucket = scenario.Savings("Car", status: DomainStatus.Archived);
        Apply(bucket.WithPriority(4));

        (await Handle(bucket.Id, priority)).ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);

        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheSamePriority_AndClearingAnAbsentOne_WriteNothing()
    {
        var car = scenario.Savings("Car");

        (await Handle(car.Id, null)).IsSuccess.ShouldBeTrue();
        Apply(car.WithPriority(5));
        (await Handle(car.Id, 5)).IsSuccess.ShouldBeTrue();

        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task Clearing_SavesTheBucketWithoutOne()
    {
        var car = scenario.Savings("Car");
        Apply(car.WithPriority(5));

        (await Handle(car.Id, null)).IsSuccess.ShouldBeTrue();

        scenario.Ledger.Commits.ShouldHaveSingleItem().Saves.ShouldHaveSingleItem().ShouldBeOfType<DomainBucket>().Priority.ShouldBeNull();
    }

    [Fact]
    public async Task UnallocatedAndAnInvestmentBucket_MayHaveOne_AndTwoMayShareIt()
    {
        var investment = scenario.Investment("Crypto");
        var unallocated = scenario.Unallocated(Currency.Pln);
        Apply(investment.WithPriority(1));

        (await Handle(unallocated.Id, 1)).IsSuccess.ShouldBeTrue();
        (await Handle(investment.Id, 2)).IsSuccess.ShouldBeTrue();

        scenario.Ledger.Commits.Count.ShouldBe(2);
    }

    [Fact]
    public async Task APriority_ChangesNoFigureOfTheOverview()
    {
        var car = scenario.Savings("Car");
        scenario.Opening(car, 2000m, daysAgo: 75);
        scenario.Plan(car, 500m, new YearMonth(2025, 11));
        scenario.Limit(car, 5000m, daysAgo: 0);
        var before = (await Summaries()).ShouldHaveSingleItem();

        Apply(car.WithPriority(1));

        (await Summaries()).ShouldHaveSingleItem().ShouldBe(before with { Priority = 1 });
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(99, true)]
    [InlineData(null, true)]
    [InlineData(0, false)]
    [InlineData(100, false)]
    [InlineData(-1, false)]
    public void Validator_AllowsOneToNinetyNine_AndNone(int? priority, bool valid)
    {
        var result = new SetBucketPriorityValidator().Validate(new SetBucketPriority(Guid.CreateVersion7(), priority));

        result.IsValid.ShouldBe(valid);
        result.Errors.ShouldAllBe(error => error.PropertyName == "Priority");
    }

    // The fake ledger records commits and does not apply them.
    private void Apply(DomainBucket bucket) =>
        scenario.Store.Buckets[scenario.Store.Buckets.FindIndex(stored => stored.Id == bucket.Id)] = bucket;

    private Task<FluentResults.Result> Handle(Guid bucket, int? priority) =>
        new SetBucketPriorityHandler(scenario.Loader, scenario.Ledger).Handle(new SetBucketPriority(bucket, priority), Cancellation).AsTask();

    private async Task<IReadOnlyList<Contract.BucketDto>> Buckets() =>
        (await new GetBucketsHandler(scenario.Loader, scenario.Clock).Handle(new Contract.GetBuckets(), Cancellation)).Value;

    private async Task<IReadOnlyList<BucketSummaryDto>> Summaries() =>
        (await new GetBudgetOverviewHandler(scenario.Loader, new FakeFxRateProvider(), scenario.Clock).Handle(new GetBudgetOverview(), Cancellation))
            .Value.Buckets;
}
