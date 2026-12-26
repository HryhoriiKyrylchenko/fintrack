using CsCheck;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;

namespace FinTrack.Budget.Domain.Tests.Buckets;

/// <summary>A bucket's goal (plan 2 step 25, C16): the target month as a document field, the checks, and the required monthly amount.</summary>
public class GoalTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));
    private static readonly YearMonth Current = new(2026, 3);

    [Fact]
    public void ANewBucket_HasNoGoal()
    {
        Bucket.Create(NewId(), Owner, "Car", Currency.Pln, BucketKind.Savings, null, []).Value.TargetMonth.ShouldBeNull();
        Bucket.Unallocated(NewId(), Owner, Currency.Pln).TargetMonth.ShouldBeNull();
    }

    [Fact]
    public void TheTargetMonth_IsSetAndCleared_KeepingIdentityAndVersion()
    {
        var bucket = Stored();

        var set = bucket.WithTargetMonth(Current);

        set.TargetMonth.ShouldBe(Current);
        set.Id.ShouldBe(bucket.Id);
        set.Version.ShouldBe(bucket.Version);
        set.Name.ShouldBe("Car");
        set.WithTargetMonth(null).TargetMonth.ShouldBeNull();
        bucket.TargetMonth.ShouldBeNull();
    }

    [Fact]
    public void TheSameTargetMonth_ReturnsTheSameObject()
    {
        var without = Stored();
        var with = Stored(targetMonth: Current);

        without.WithTargetMonth(null).ShouldBeSameAs(without);
        with.WithTargetMonth(new YearMonth(2026, 3)).ShouldBeSameAs(with);
    }

    [Fact]
    public void Rename_KeepsTheGoal()
    {
        var bucket = Stored(targetMonth: Current);

        bucket.Rename("New car", [bucket]).Value.TargetMonth.ShouldBe(Current);
    }

    [Fact]
    public void Archive_KeepsTheGoal()
    {
        var bucket = Stored(targetMonth: Current);

        bucket.Archive(BucketBalance.Empty(bucket), lendsToAnOpenLoan: false, hasActivePlan: false).Value.TargetMonth.ShouldBe(Current);
    }

    [Fact]
    public void Unarchive_KeepsTheGoal()
    {
        var bucket = Stored(BucketStatus.Archived, Current);

        bucket.Unarchive([bucket]).Value.TargetMonth.ShouldBe(Current);
    }

    [Fact]
    public void ChangingTheHomeAccounts_KeepsTheGoal_AndSettingTheGoalKeepsThem()
    {
        var account = Guid.Parse("0190a1b2-0000-7000-8000-000000000001");
        var bucket = Stored(targetMonth: Current);

        var changed = bucket.WithHomeAccounts([account]);

        changed.TargetMonth.ShouldBe(Current);
        changed.WithTargetMonth(Current.Next()).HomeAccountIds.ShouldBe([account]);
    }

    [Fact]
    public void SettingAGoal_NeedsAMonthNotBeforeTheCurrentOne_AndThenALimit()
    {
        var bucket = Stored();

        bucket.EnsureCanSetGoal(Current, Current, hasLimit: true).IsSuccess.ShouldBeTrue();
        bucket.EnsureCanSetGoal(Current.Previous(), Current, hasLimit: false).ShouldFailWith(BudgetErrorCodes.GoalMonthPast, ErrorKind.BusinessRule);
        bucket.EnsureCanSetGoal(Current, Current, hasLimit: false).ShouldFailWith(BudgetErrorCodes.GoalLimitRequired, ErrorKind.BusinessRule);
    }

    [Fact]
    public void ClearingAGoal_NeedsNeither_AndAnArchivedBucketIsRefusedFirst()
    {
        Stored().EnsureCanSetGoal(null, Current, hasLimit: false).IsSuccess.ShouldBeTrue();
        var archived = Stored(BucketStatus.Archived);

        archived.EnsureCanSetGoal(Current.Previous(), Current, hasLimit: false).ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
        archived.EnsureCanSetGoal(null, Current, hasLimit: false).ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
    }

    [Theory]
    [InlineData("5000.00", "2800.00", 10, "200.00")]
    [InlineData("100.00", "0.00", 2, "33.34")]
    [InlineData("100.00", "0.00", 0, "100.00")]
    [InlineData("0.01", "0.00", 11, "0.01")]
    [InlineData("100.00", "-20.00", 1, "60.00")]
    [InlineData("100.00", "100.00", 3, "0.00")]
    [InlineData("100.00", "100.00", -1, "0.00")]
    [InlineData("100.00", "150.00", -1, "0.00")]
    public void TheRequiredAmount_IsWhatIsMissingOverTheMonthsLeft_RoundedUp(string limit, string held, int monthsAhead, string expected) =>
        Goal.RequiredMonthly(Pln(limit), Pln(held), Current.AddMonths(monthsAhead), Current).ShouldBe(Pln(expected));

    [Theory]
    [InlineData(10_000, 0, 2, 3_334)]
    [InlineData(1, 0, 11, 1)]
    [InlineData(9_000, 0, 2, 3_000)]
    public void TheRequiredAmountInYen_IsRoundedUpToAWholeYen(int limit, int held, int monthsAhead, int expected) =>
        Goal.RequiredMonthly(Money.From(limit, Currency.Jpy), Money.From(held, Currency.Jpy), Current.AddMonths(monthsAhead), Current)
            .ShouldBe(Money.From(expected, Currency.Jpy));

    [Fact]
    public void TheRequiredAmount_IsUnknown_WithoutALimit_OrAfterAnUnreachedTargetMonth()
    {
        Goal.RequiredMonthly(null, Pln("0.00"), Current, Current).ShouldBeNull();
        Goal.RequiredMonthly(Pln("10.00"), Pln("9.99"), Current.Previous(), Current).ShouldBeNull();
    }

    [Fact]
    public void RoundingUp_NeverLeavesTheGoalShort_AndOneMinorUnitLessWould() =>
        Gen.Select(Gen.Long[1, 1_000_000_000_000], Gen.Long[-1_000_000, 1_000_000_000], Gen.Int[0, 1200], Gen.OneOf(Gen.Const(Currency.Pln), Gen.Const(Currency.Jpy)))
            .Sample((missing, held, ahead, currency) =>
            {
                var unit = currency == Currency.Jpy ? 1m : 0.01m;
                var netContributed = Money.From(held * unit, currency);
                var limit = netContributed + Money.From(missing * unit, currency);
                var months = ahead + 1;

                var required = Goal.RequiredMonthly(limit, netContributed, Current.AddMonths(ahead), Current)!.Amount;

                return required * months >= missing * unit && (required - unit) * months < missing * unit;
            });

    private static Bucket Stored(BucketStatus status = BucketStatus.Active, YearMonth? targetMonth = null) =>
        StoredBuckets.Restore(NewId(), Owner, "Car", Currency.Pln, BucketKind.Savings, null, status, BucketSystemRole.None, version: 4, targetMonth: targetMonth);

    private static Money Pln(string amount) => Money.From(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), Currency.Pln);

    private static BucketId NewId() => BucketId.From(Guid.CreateVersion7());
}
