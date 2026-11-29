using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Buckets;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Buckets;

/// <summary>The Buckets screen's limits (plan 1b step 15): each active bucket takes its limit and "goal reached" from the overview.</summary>
public class BucketRowLimitTests
{
    private static readonly BucketDto Archived = Bucket("Old", Currency.Pln) with { Status = BucketStatus.Archived };
    private static readonly BucketDto Unallocated = Bucket(null, Currency.Pln) with { SystemRole = BucketSystemRole.Unallocated };

    [Fact]
    public void EachBucket_TakesItsOwnLimitAndGoalFromTheOverview_InTheBucketsOrder()
    {
        var overview = Overview(Summary(Car, limit: 800m, reached: true), Summary(Holiday, limit: null, reached: false));

        var rows = BucketRow.From([Holiday, Car], overview);

        rows.Select(row => row.Bucket.Id).ShouldBe([Holiday.Id, Car.Id]);
        rows[0].Limit.ShouldBeNull();
        rows[0].LimitReached.ShouldBeFalse();
        rows[1].Limit.ShouldBe(Money.From(800m, Currency.Eur));
        rows[1].LimitReached.ShouldBeTrue();
    }

    [Fact]
    public void WithoutTheOverview_TheBucketsAreListedWithoutLimits_AndTheLimitCannotBeSet()
    {
        var rows = BucketRow.From([Holiday], null);

        rows.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            row => row.Limit.ShouldBeNull(),
            row => row.LimitReached.ShouldBeFalse(),
            row => row.CanSetLimit.ShouldBeFalse());
    }

    [Fact]
    public void ALimitCanBeSet_OnlyOnTheOwnersActiveBuckets_WhoseFiguresAreKnown()
    {
        var overview = Overview(Summary(Holiday, 500m, false), Summary(Unallocated, null, false));

        var rows = BucketRow.From([Holiday, Archived, Unallocated], overview);

        rows.Select(row => row.CanSetLimit).ShouldBe([true, false, false]);
    }

    private static BudgetOverviewDto Overview(params BucketSummaryDto[] buckets) =>
        new(Currency.Pln, Today, [], new ReportingTotalDto(null, null, null), buckets);

    private static BucketSummaryDto Summary(BucketDto bucket, decimal? limit, bool reached) =>
        new(bucket.Id, bucket.Name, bucket.Currency, bucket.Kind, null, bucket.SystemRole,
            Money.Zero(bucket.Currency), Money.Zero(bucket.Currency), Money.Zero(bucket.Currency), 0,
            limit is { } value ? Money.From(value, bucket.Currency) : null, reached)
        {
            DueByPlans = Money.Zero(bucket.Currency),
            Shortfall = Money.Zero(bucket.Currency),
        };
}
