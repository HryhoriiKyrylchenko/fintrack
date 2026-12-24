using FinTrack.Budget.Domain.Allocations;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Tests.Allocations;

/// <summary>
/// The automatic planner (ARCHITECTURE 4.7, plan 2 C15) by example: the best priority first, in it shortfalls, loans, then dues; one line
/// per plan; the rooms; a tie the payment cannot cover; and the limit on the number of lines.
/// </summary>
public class AllocationPlannerTests
{
    private static readonly BucketId Car = BucketId.From(Guid.CreateVersion7());
    private static readonly BucketId Cushion = BucketId.From(Guid.CreateVersion7());
    private static readonly PlanId CarPlan = PlanId.From(Guid.CreateVersion7());
    private static readonly PlanId OtherCarPlan = PlanId.From(Guid.CreateVersion7());
    private static readonly PlanId CushionPlan = PlanId.From(Guid.CreateVersion7());
    private static readonly LoanId OldLoan = LoanId.From(Guid.CreateVersion7());
    private static readonly LoanId NewLoan = LoanId.From(Guid.CreateVersion7());
    private static readonly YearMonth November = new(2025, 11);
    private static readonly YearMonth December = new(2025, 12);

    private static readonly Dictionary<BucketId, Money> NoRooms = [];

    [Fact]
    public void ShortfallsThenLoansThenDues_OfTheBestPriority_ComeBeforeAnythingOfAWorseOne()
    {
        var planned = Plan(
            1000m,
            [Demand(CushionPlan, Cushion, 2, 40m, 30m), Demand(CarPlan, Car, 1, 300m, 200m)],
            [new LoanDemand(OldLoan, Cushion, 2, Pln(60m)), new LoanDemand(NewLoan, Car, 1, Pln(50m))]);

        // The due of each plan joins the line of its shortfall.
        Shown(planned).ShouldBe([(CarPlan.Value, 300m), (NewLoan.Value, 50m), (CushionPlan.Value, 40m), (OldLoan.Value, 60m)]);
        planned.Ask.ShouldBeNull();
    }

    [Fact]
    public void Shortfalls_AreServedOldestFirst_AndLoansInTheOrderGiven()
    {
        var planned = Plan(
            115m,
            [Demand(CarPlan, Car, 1, 50m, 50m, December), Demand(OtherCarPlan, Car, 1, 60m, 60m, November)],
            [new LoanDemand(OldLoan, Car, 1, Pln(3m)), new LoanDemand(NewLoan, Car, 1, Pln(3m))]);

        Shown(planned).ShouldBe([(OtherCarPlan.Value, 60m), (CarPlan.Value, 50m), (OldLoan.Value, 3m), (NewLoan.Value, 2m)]);
    }

    [Fact]
    public void ATieThePaymentCannotCover_IsAsked_AndNothingIsProposedAtThatStageOrAfterIt()
    {
        var planned = Plan(
            100m,
            [Demand(CarPlan, Car, 1, 90m, 30m), Demand(CushionPlan, Cushion, 1, 80m, 0m)],
            [new LoanDemand(OldLoan, Cushion, 2, Pln(5m))]);

        Shown(planned).ShouldBe([(CarPlan.Value, 30m)]);
        var ask = planned.Ask.ShouldNotBeNull();
        (ask.Priority, ask.Stage).ShouldBe((1, AllocationStage.Due));
        ask.Targets.ShouldBe([PlannedLine.ForPlan(CarPlan, Car, Pln(60m)), PlannedLine.ForPlan(CushionPlan, Cushion, Pln(80m))]);
    }

    [Fact]
    public void ATieThatIsCoveredExactly_IsNotAsked_NorOneWithNothingLeft_NorOneWithinABucket()
    {
        PlanDemand[] tied = [Demand(CarPlan, Car, 1, 60m, 60m), Demand(CushionPlan, Cushion, 1, 40m, 40m)];

        Plan(100m, tied, []).Ask.ShouldBeNull();
        Shown(Plan(100m, tied, [])).ShouldBe([(CarPlan.Value, 60m), (CushionPlan.Value, 40m)]);
        Plan(99.99m, tied, []).Ask.ShouldNotBeNull();
        Plan(0m, tied, []).ShouldSatisfyAllConditions(planned => planned.Ask.ShouldBeNull(), planned => planned.Lines.ShouldBeEmpty());

        // The better priority uses up everything, so the tie behind it is not reached.
        Plan(10m, [.. tied, Demand(OtherCarPlan, Car, 0, 10m, 0m)], []).Ask.ShouldBeNull();
        Shown(Plan(70m, [Demand(CarPlan, Car, 1, 60m, 60m), Demand(OtherCarPlan, Car, 1, 40m, 40m)], [])).ShouldBe([(CarPlan.Value, 60m), (OtherCarPlan.Value, 10m)]);
    }

    [Fact]
    public void APlansDemand_IsCappedByItsBucketsRoom_SharedByItsPlans_AndALoanUsesNone()
    {
        var rooms = new Dictionary<BucketId, Money> { [Car] = Pln(70m), [Cushion] = Pln(0m) };

        // The cushion's room is full, so its plan wants nothing and there is no tie; its loan is still repaid.
        var planned = Plan(
            1000m,
            [Demand(CarPlan, Car, 1, 60m, 50m), Demand(OtherCarPlan, Car, 1, 40m, 0m), Demand(CushionPlan, Cushion, 1, 500m, 500m)],
            [new LoanDemand(OldLoan, Cushion, 1, Pln(20m))],
            rooms);

        Shown(planned).ShouldBe([(CarPlan.Value, 60m), (OldLoan.Value, 20m), (OtherCarPlan.Value, 10m)]);
        rooms[Car].ShouldBe(Pln(70m), "the planner changed its input");
    }

    [Fact]
    public void ThePlannerStops_AtTheMostLines_AlsoBeforeADueThatWouldJoinALine()
    {
        PlanDemand[] plans = [Demand(CarPlan, Car, 1, 30m, 10m), Demand(CushionPlan, Cushion, 2, 40m, 40m)];

        Shown(Plan(1000m, plans, [new LoanDemand(OldLoan, Car, 1, Pln(20m))], maxLines: 2)).ShouldBe([(CarPlan.Value, 10m), (OldLoan.Value, 20m)]);
        Plan(1000m, plans, [], maxLines: 0).Lines.ShouldBeEmpty();
        Plan(1000m, plans, [], maxLines: -1).Lines.ShouldBeEmpty();
    }

    [Fact]
    public void APriorityOutsideTheCommandsBounds_IsOrderedByItsValue()
    {
        var planned = Plan(
            50m,
            [Demand(CarPlan, Car, int.MaxValue, 40m, 0m), Demand(CushionPlan, Cushion, int.MinValue, 30m, 0m)],
            [new LoanDemand(OldLoan, Car, 0, Pln(5m))]);

        Shown(planned).ShouldBe([(CushionPlan.Value, 30m), (OldLoan.Value, 5m), (CarPlan.Value, 15m)]);
    }

    [Fact]
    public void NegativeAmounts_AndOtherCurrencies_AreBugs()
    {
        Should.Throw<ArgumentException>(() => Plan(-1m, [], []));
        Should.Throw<ArgumentException>(() => Plan(1m, [], [], new Dictionary<BucketId, Money> { [Car] = Pln(-1m) }));
        Should.Throw<CurrencyMismatchException>(() => Plan(1m, [], [new LoanDemand(OldLoan, Car, 1, Money.From(1m, Currency.Eur))]));
    }

    private static PlannedAllocation Plan(
        decimal left, IReadOnlyList<PlanDemand> plans, IReadOnlyList<LoanDemand> loans, Dictionary<BucketId, Money>? rooms = null, int maxLines = 50) =>
        AllocationPlanner.Plan(Pln(left), plans, loans, rooms ?? NoRooms, maxLines);

    private static PlanDemand Demand(PlanId plan, BucketId bucket, int priority, decimal due, decimal shortfall, YearMonth? since = null) =>
        new(plan, bucket, priority, Pln(due), Pln(shortfall), shortfall > 0m ? since ?? December : null);

    private static List<(Guid Target, decimal Amount)> Shown(PlannedAllocation planned) =>
        [.. planned.Lines.Select(line => (line.PlanId?.Value ?? line.LoanId!.Value.Value, line.Amount.Amount))];

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
