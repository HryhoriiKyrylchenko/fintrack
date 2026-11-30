using FinTrack.Budget.Domain.Allocations;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Domain.Tests.Allocations;

/// <summary>
/// The manual allocation engine (ARCHITECTURE 4.7, plan 1b B16) by example: each line gets the least of what it asks, its own cap
/// (a plan's due, a loan's outstanding principal), its bucket's room under the limit (shared by the lines to one bucket, in order) and
/// what is left of the payment; the binding cap is named, with ties in a fixed order; the rest is the remainder.
/// </summary>
public class AllocationEngineTests
{
    private static readonly BucketId Car = BucketId.From(Guid.CreateVersion7());
    private static readonly BucketId Holiday = BucketId.From(Guid.CreateVersion7());

    [Fact]
    public void ThePreparedScenario_CapsThePlanAtItsDue_AndLeavesTheRestAsTheRemainder()
    {
        // Row 12 of the phase's verification: 2 000 of new money, the Car plan asked 800 with 700 due, the loan 1 000 of 1 100.
        var proposal = AllocationEngine.Propose(
            Pln(2000m),
            [AllocationLineInput.ForPlan(Pln(800m), due: Pln(700m), Car), AllocationLineInput.ForLoan(Pln(1000m), outstanding: Pln(1100m))],
            NoRooms());

        proposal.Lines.Select(line => (line.Requested, line.Proposed, line.CappedBy)).ShouldBe(
        [
            (Pln(800m), Pln(700m), AllocationCap.PlanDue),
            (Pln(1000m), Pln(1000m), (AllocationCap?)null),
        ]);
        proposal.Remainder.ShouldBe(Pln(300m));
    }

    [Fact]
    public void ALineWithinEveryCap_IsProposedAsAsked_AndOneAskingExactlyItsCap_IsNotCapped()
    {
        var proposal = AllocationEngine.Propose(
            Pln(100m),
            [AllocationLineInput.ForBucket(Pln(30m), Holiday), AllocationLineInput.ForPlan(Pln(40m), due: Pln(40m), Car)],
            NoRooms());

        proposal.Lines.ShouldAllBe(line => line.Proposed == line.Requested && line.CappedBy == null);
        proposal.Remainder.ShouldBe(Pln(30m));
    }

    [Fact]
    public void ALoanLine_IsCappedAtTheOutstandingPrincipal()
    {
        var proposal = AllocationEngine.Propose(Pln(500m), [AllocationLineInput.ForLoan(Pln(500m), outstanding: Pln(120.50m))], NoRooms());

        proposal.Lines.ShouldHaveSingleItem().ShouldBe(new ProposedAllocationLine(Pln(500m), Pln(120.50m), AllocationCap.LoanOutstanding));
        proposal.Remainder.ShouldBe(Pln(379.50m));
    }

    [Fact]
    public void LinesToOneBucket_ShareItsRoom_InTheGivenOrder()
    {
        var proposal = AllocationEngine.Propose(
            Pln(1000m),
            [
                AllocationLineInput.ForPlan(Pln(300m), due: Pln(500m), Car),
                AllocationLineInput.ForBucket(Pln(300m), Car),
                AllocationLineInput.ForBucket(Pln(300m), Holiday),
                AllocationLineInput.ForBucket(Pln(50m), Car),
            ],
            Rooms((Car, 450m)));

        proposal.Lines.Select(line => (line.Proposed, line.CappedBy)).ShouldBe(
        [
            (Pln(300m), (AllocationCap?)null),
            (Pln(150m), AllocationCap.LimitRoom),
            (Pln(300m), null),
            (Pln(0m), AllocationCap.LimitRoom),
        ]);
        proposal.Remainder.ShouldBe(Pln(250m));
    }

    [Fact]
    public void ALoanLine_UsesNoRoom()
    {
        var proposal = AllocationEngine.Propose(
            Pln(200m),
            [AllocationLineInput.ForLoan(Pln(100m), outstanding: Pln(100m)), AllocationLineInput.ForBucket(Pln(100m), Car)],
            Rooms((Car, 100m)));

        proposal.Lines.Select(line => line.Proposed).ShouldBe([Pln(100m), Pln(100m)]);
        proposal.Remainder.ShouldBe(Pln(0m));
    }

    [Fact]
    public void ABucketAtItsLimit_GetsNothing_AndABucketWithoutALimit_IsNotCapped()
    {
        var proposal = AllocationEngine.Propose(
            Pln(100m),
            [AllocationLineInput.ForBucket(Pln(40m), Car), AllocationLineInput.ForBucket(Pln(40m), Holiday), AllocationLineInput.ForBucket(Pln(10m), bucket: null)],
            Rooms((Car, 0m)));

        proposal.Lines.Select(line => (line.Proposed, line.CappedBy)).ShouldBe(
            [(Pln(0m), AllocationCap.LimitRoom), (Pln(40m), (AllocationCap?)null), (Pln(10m), null)]);
        proposal.Remainder.ShouldBe(Pln(50m));
    }

    [Fact]
    public void LinesAfterThePaymentIsUsedUp_GetWhatIsLeft_AndThenNothing()
    {
        var proposal = AllocationEngine.Propose(
            Pln(100m),
            [AllocationLineInput.ForBucket(Pln(70m), Car), AllocationLineInput.ForBucket(Pln(70m), Holiday), AllocationLineInput.ForLoan(Pln(5m), outstanding: Pln(5m))],
            NoRooms());

        proposal.Lines.Select(line => (line.Proposed, line.CappedBy)).ShouldBe(
            [(Pln(70m), (AllocationCap?)null), (Pln(30m), AllocationCap.PaymentUsedUp), (Pln(0m), AllocationCap.PaymentUsedUp)]);
        proposal.Remainder.ShouldBe(Pln(0m));
    }

    [Fact]
    public void OnATie_TheOwnCapIsNamed_ThenTheRoom_ThenThePayment()
    {
        AllocationEngine.Propose(Pln(50m), [AllocationLineInput.ForPlan(Pln(80m), due: Pln(50m), Car)], Rooms((Car, 50m)))
            .Lines[0].CappedBy.ShouldBe(AllocationCap.PlanDue);
        AllocationEngine.Propose(Pln(50m), [AllocationLineInput.ForLoan(Pln(80m), outstanding: Pln(50m))], NoRooms())
            .Lines[0].CappedBy.ShouldBe(AllocationCap.LoanOutstanding);
        AllocationEngine.Propose(Pln(50m), [AllocationLineInput.ForBucket(Pln(80m), Car)], Rooms((Car, 50m)))
            .Lines[0].CappedBy.ShouldBe(AllocationCap.LimitRoom);
        AllocationEngine.Propose(Pln(50m), [AllocationLineInput.ForPlan(Pln(80m), due: Pln(60m), Car)], Rooms((Car, 60m)))
            .Lines[0].CappedBy.ShouldBe(AllocationCap.PaymentUsedUp);
    }

    [Fact]
    public void APlanWithNothingDue_IsCappedAtZero()
    {
        var proposal = AllocationEngine.Propose(Pln(10m), [AllocationLineInput.ForPlan(Pln(10m), due: Pln(0m), Car)], NoRooms());

        proposal.Lines[0].ShouldBe(new ProposedAllocationLine(Pln(10m), Pln(0m), AllocationCap.PlanDue));
        proposal.Remainder.ShouldBe(Pln(10m));
    }

    [Fact]
    public void ALineInAnotherCurrency_IsABug_AndThrows() =>
        Should.Throw<CurrencyMismatchException>(() =>
            AllocationEngine.Propose(Pln(10m), [AllocationLineInput.ForBucket(Money.From(5m, Currency.Eur), Car)], NoRooms()));

    [Fact]
    public void ANegativePaymentOrALineNotAboveZero_IsABug_AndThrows()
    {
        Should.Throw<ArgumentException>(() => AllocationEngine.Propose(Pln(-1m), [AllocationLineInput.ForBucket(Pln(5m), Car)], NoRooms()));
        Should.Throw<ArgumentException>(() => AllocationEngine.Propose(Pln(10m), [AllocationLineInput.ForBucket(Pln(0m), Car)], NoRooms()));
        Should.Throw<ArgumentException>(() => AllocationEngine.Propose(Pln(10m), [AllocationLineInput.ForPlan(Pln(1m), due: Pln(-1m), Car)], NoRooms()));
    }

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static Dictionary<BucketId, Money> NoRooms() => [];

    private static Dictionary<BucketId, Money> Rooms(params (BucketId Bucket, decimal Room)[] rooms) =>
        rooms.ToDictionary(room => room.Bucket, room => Pln(room.Room));
}
