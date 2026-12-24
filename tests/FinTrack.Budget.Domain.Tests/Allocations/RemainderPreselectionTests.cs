using FinTrack.Budget.Domain.Allocations;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Domain.Tests.Allocations;

/// <summary>
/// Where each remainder policy would put the rest of a payment (plan 2 C14): the target, the amount and its cap, and nothing at all when
/// nothing is left, no target can take it or two buckets share the best priority.
/// </summary>
public class RemainderPreselectionTests
{
    private static readonly BucketId Car = BucketId.From(Guid.CreateVersion7());
    private static readonly BucketId Cushion = BucketId.From(Guid.CreateVersion7());
    private static readonly PlanId CarPlan = PlanId.From(Guid.CreateVersion7());
    private static readonly PlanId CushionPlan = PlanId.From(Guid.CreateVersion7());
    private static readonly PrepayablePlan EndlessCar = new(CarPlan, Left: null);
    private static readonly PrepayablePlan EndlessCushion = new(CushionPlan, Left: null);
    private static readonly LoanId First = LoanId.From(Guid.CreateVersion7());
    private static readonly LoanId Second = LoanId.From(Guid.CreateVersion7());

    [Fact]
    public void AnExtraDeposit_GoesToTheBestPriorityWithRoom_CappedByThatRoom()
    {
        Choose(RemainderPolicy.ExtraDeposit, 50m, [new(Cushion, 2, null, null), new(Car, 1, null, null)]).ShouldBe(new(null, null, Car, Pln(50m)));
        Choose(RemainderPolicy.ExtraDeposit, 50m, [new(Cushion, 2, null, null), new(Car, 1, Pln(20m), null)]).ShouldBe(new(null, null, Car, Pln(20m)));
        Choose(RemainderPolicy.ExtraDeposit, 50m, [new(Cushion, 2, null, null), new(Car, 1, Pln(0m), null)]).ShouldBe(new(null, null, Cushion, Pln(50m)));
        Choose(RemainderPolicy.ExtraDeposit, 50m, [new(Car, 1, Pln(0m), null)]).ShouldBeNull();
    }

    [Fact]
    public void APrepayment_GoesToThePlanOfTheBestPriorityThatHasOneAndRoom()
    {
        Choose(RemainderPolicy.Prepay, 50m, [new(Car, 1, null, null), new(Cushion, 2, Pln(30m), EndlessCushion)]).ShouldBe(new(CushionPlan, null, null, Pln(30m)));
        Choose(RemainderPolicy.Prepay, 50m, [new(Car, 1, Pln(0m), EndlessCar), new(Cushion, 2, null, EndlessCushion)]).ShouldBe(new(CushionPlan, null, null, Pln(50m)));
        Choose(RemainderPolicy.Prepay, 50m, [new(Car, 1, null, null)]).ShouldBeNull();
    }

    [Fact]
    public void APrepayment_IsAtMostWhatThePlanCanStillSettle_AndTheRoom()
    {
        Choose(RemainderPolicy.Prepay, 50m, [new(Car, 1, null, new(CarPlan, Pln(20m)))]).ShouldBe(new(CarPlan, null, null, Pln(20m)));
        Choose(RemainderPolicy.Prepay, 50m, [new(Car, 1, Pln(10m), new(CarPlan, Pln(20m)))]).ShouldBe(new(CarPlan, null, null, Pln(10m)));
        Choose(RemainderPolicy.Prepay, 50m, [new(Car, 1, Pln(30m), new(CarPlan, Pln(20m)))]).ShouldBe(new(CarPlan, null, null, Pln(20m)));
        Choose(RemainderPolicy.Prepay, 50m, [new(Car, 1, null, new(CarPlan, Pln(80m)))]).ShouldBe(new(CarPlan, null, null, Pln(50m)));
    }

    [Fact]
    public void TwoBucketsSharingTheBestPriority_PreselectNothing_NotEvenAWorseOne()
    {
        RemainderBucket[] shared = [new(Car, 1, null, EndlessCar), new(Cushion, 1, null, EndlessCushion), new(BucketId.From(Guid.CreateVersion7()), 2, null, null)];

        Choose(RemainderPolicy.ExtraDeposit, 50m, shared).ShouldBeNull();
        Choose(RemainderPolicy.Prepay, 50m, shared).ShouldBeNull();

        // A full bucket, or one without a plan to prepay, does not share it.
        Choose(RemainderPolicy.ExtraDeposit, 50m, [new(Car, 1, Pln(0m), EndlessCar), new(Cushion, 1, null, null)]).ShouldBe(new(null, null, Cushion, Pln(50m)));
        Choose(RemainderPolicy.Prepay, 50m, [new(Car, 1, null, EndlessCar), new(Cushion, 1, null, null)]).ShouldBe(new(CarPlan, null, null, Pln(50m)));
    }

    [Fact]
    public void ARepayment_GoesToTheOldestLoanStillOpen_CappedByWhatIsLeftOfIt()
    {
        Choose(RemainderPolicy.RepayLoan, 50m, [], [new(First, Pln(0m)), new(Second, Pln(30m))]).ShouldBe(new(null, Second, null, Pln(30m)));
        Choose(RemainderPolicy.RepayLoan, 50m, [], [new(First, Pln(80m)), new(Second, Pln(30m))]).ShouldBe(new(null, First, null, Pln(50m)));
        Choose(RemainderPolicy.RepayLoan, 50m, [new(Car, 1, null, EndlessCar)], [new(First, Pln(0m))]).ShouldBeNull();
    }

    [Fact]
    public void Ask_OrNothingLeft_PreselectsNothing_AndAnUnknownPolicyIsABug()
    {
        RemainderBucket[] buckets = [new(Car, 1, null, EndlessCar)];
        LoanBalance[] loans = [new(First, Pln(80m))];

        Choose(RemainderPolicy.Ask, 50m, buckets, loans).ShouldBeNull();
        foreach (var policy in Enum.GetValues<RemainderPolicy>())
        {
            Choose(policy, 0m, buckets, loans).ShouldBeNull();
        }

        Should.Throw<ArgumentOutOfRangeException>(() => Choose((RemainderPolicy)9, 50m, buckets, loans));
    }

    private static PreselectedRemainder? Choose(RemainderPolicy policy, decimal remainder, IReadOnlyList<RemainderBucket> buckets, IReadOnlyList<LoanBalance>? loans = null) =>
        RemainderPreselection.Choose(policy, Pln(remainder), buckets, loans ?? []);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
