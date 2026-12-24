using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Allocations;

/// <summary>
/// Builds the lines of an automatic allocation from the buckets' priorities (ARCHITECTURE 4.7, plan 2 C15): a pure, deterministic
/// function. The owner's fixed lines are filled first, by <see cref="AllocationEngine"/>; this splits what they left, and the engine
/// then runs over the fixed and the planned lines together, so invariant 9 keeps its proof.
/// </summary>
/// <remarks>
/// <para>
/// Priorities are served best (lowest value) first, each in the stages of <see cref="AllocationStage"/>: the plans' shortfalls, oldest
/// unsettled month first; the open loans; then what the plans have due beyond the shortfall. Demands that are equally old, loans and
/// dues keep the order they are given in. A plan's demand is capped by the room left under its bucket's limit, which every line to that
/// bucket uses up; a loan uses none. A demand capped to zero is no demand.
/// </para>
/// <para>
/// A tie: when the demands of one stage come from two or more buckets and sum to more than what is left (and something is left), the
/// planner asks (<see cref="AllocationAsk"/>) and stops: it proposes nothing at that stage and nothing after it, so a worse priority is
/// never served before a better one. Within one bucket there is no tie.
/// </para>
/// <para>
/// A plan has one line, at the place of its first part, for its shortfall and its due together. A planned line asks exactly what it gets.
/// The planner stops when it has made <c>maxLines</c> lines; what is left stays in the remainder.
/// </para>
/// </remarks>
public static class AllocationPlanner
{
    /// <summary>The lines for <paramref name="left"/>, and the tie that stopped the planner, if one did.</summary>
    /// <param name="left">What the fixed lines left of the payment, at least zero.</param>
    /// <param name="plans">
    /// The plans to plan for, in the order they were created: of active buckets with a priority, in the payment's currency, without the
    /// source's own plans and without the plans the owner fixed.
    /// </param>
    /// <param name="loans">The open loans to plan for, oldest first: with the same rules for their lender, and without the ones the owner fixed.</param>
    /// <param name="rooms">The room the fixed lines left under the limit of each limited bucket, at least zero; a bucket not listed has no limit.</param>
    /// <param name="maxLines">The most lines to plan; none when zero or below.</param>
    /// <exception cref="ArgumentException">A negative amount or room (a bug).</exception>
    /// <exception cref="CurrencyMismatchException">An amount in another currency than <paramref name="left"/> (a bug).</exception>
    public static PlannedAllocation Plan(
        Money left,
        IReadOnlyList<PlanDemand> plans,
        IReadOnlyList<LoanDemand> loans,
        IReadOnlyDictionary<BucketId, Money> rooms,
        int maxLines)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(loans);
        ArgumentNullException.ThrowIfNull(rooms);
        if (left.Amount < 0m || rooms.Values.Any(room => room.Amount < 0m))
        {
            throw new ArgumentException("What is left of a payment and a room under a limit are never below zero.", nameof(left));
        }

        var zero = Money.Zero(left.Currency);
        var roomLeft = rooms.ToDictionary(room => room.Key, room => room.Value);
        var lines = new List<PlannedLine>();
        foreach (var priority in plans.Select(plan => plan.Priority).Concat(loans.Select(loan => loan.Priority)).Distinct().Order())
        {
            foreach (var stage in Enum.GetValues<AllocationStage>())
            {
                if (left <= zero || lines.Count >= maxLines)
                {
                    return new PlannedAllocation(lines, Ask: null);
                }

                var demands = WithinRooms(Demands(stage, priority, plans, loans), roomLeft);
                var tied = demands.Select(demand => demand.BucketId).Distinct().Count() > 1
                    && demands.Aggregate(zero, (sum, demand) => sum + demand.Amount) > left;
                if (tied)
                {
                    return new PlannedAllocation(lines, new AllocationAsk(priority, stage, demands));
                }

                foreach (var demand in demands)
                {
                    if (left <= zero || lines.Count >= maxLines)
                    {
                        break;
                    }

                    var amount = demand.Amount <= left ? demand.Amount : left;
                    left -= amount;
                    if (demand.PlanId is not null && roomLeft.TryGetValue(demand.BucketId, out var room))
                    {
                        roomLeft[demand.BucketId] = room - amount;
                    }

                    Add(lines, demand with { Amount = amount });
                }
            }
        }

        return new PlannedAllocation(lines, Ask: null);
    }

    // What the buckets of one priority still want at one stage, in the order it is served, before the rooms.
    private static IEnumerable<PlannedLine> Demands(AllocationStage stage, int priority, IReadOnlyList<PlanDemand> plans, IReadOnlyList<LoanDemand> loans) => stage switch
    {
        AllocationStage.Shortfall => plans
            .Where(plan => plan.Priority == priority && plan.Shortfall.Amount > 0m)
            .OrderBy(plan => plan.ShortfallSince)
            .Select(plan => PlannedLine.ForPlan(plan.PlanId, plan.BucketId, plan.Shortfall)),
        AllocationStage.Loan => loans
            .Where(loan => loan.Priority == priority)
            .Select(loan => PlannedLine.ForLoan(loan.LoanId, loan.LenderBucketId, loan.Outstanding)),
        AllocationStage.Due => plans
            .Where(plan => plan.Priority == priority)
            .Select(plan => PlannedLine.ForPlan(plan.PlanId, plan.BucketId, plan.DueNow - plan.Shortfall)),
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown allocation stage."),
    };

    // The demands above zero once each plan's is capped by the room its bucket has left after the demands before it. The rooms are only read.
    private static List<PlannedLine> WithinRooms(IEnumerable<PlannedLine> demands, Dictionary<BucketId, Money> rooms)
    {
        var free = new Dictionary<BucketId, Money>(rooms);
        var capped = new List<PlannedLine>();
        foreach (var demand in demands)
        {
            var amount = demand.Amount;
            if (demand.PlanId is not null && free.TryGetValue(demand.BucketId, out var room))
            {
                amount = amount <= room ? amount : room;
                free[demand.BucketId] = room - amount;
            }

            if (amount.Amount > 0m)
            {
                capped.Add(demand with { Amount = amount });
            }
        }

        return capped;
    }

    // A new line, or, for the due of a plan whose shortfall has one, the amount added to that line.
    private static void Add(List<PlannedLine> lines, PlannedLine line)
    {
        var existing = line.PlanId is null ? -1 : lines.FindIndex(earlier => earlier.PlanId == line.PlanId);
        if (existing < 0)
        {
            lines.Add(line);
        }
        else
        {
            lines[existing] = lines[existing] with { Amount = lines[existing].Amount + line.Amount };
        }
    }
}

/// <summary>The stages in which the buckets of one priority are served, in this order (plan 2 C15): debts before dues.</summary>
public enum AllocationStage
{
    /// <summary>What their plans still lack for the months before the current one.</summary>
    Shortfall,

    /// <summary>The open loans they lent.</summary>
    Loan,

    /// <summary>What their plans have due for the current month.</summary>
    Due,
}

/// <summary>A plan the planner may pay into, with what it has due today (<see cref="PlanStanding"/>).</summary>
/// <param name="PlanId">The plan.</param>
/// <param name="BucketId">Its bucket.</param>
/// <param name="Priority">Its bucket's priority: compared by value only, a lower one first.</param>
/// <param name="DueNow">What it has due, the shortfall included.</param>
/// <param name="Shortfall">The part of <paramref name="DueNow"/> from the months before the current one.</param>
/// <param name="ShortfallSince">The oldest month the shortfall comes from, or <c>null</c> without one.</param>
public sealed record PlanDemand(PlanId PlanId, BucketId BucketId, int Priority, Money DueNow, Money Shortfall, YearMonth? ShortfallSince);

/// <summary>An open loan the planner may repay.</summary>
/// <param name="LoanId">The loan.</param>
/// <param name="LenderBucketId">The bucket that lent it.</param>
/// <param name="Priority">The lender's priority: compared by value only, a lower one first.</param>
/// <param name="Outstanding">Its outstanding principal, above zero.</param>
public sealed record LoanDemand(LoanId LoanId, BucketId LenderBucketId, int Priority, Money Outstanding);

/// <summary>A target and an amount for it: a planned line, or one target of an ask.</summary>
public sealed record PlannedLine
{
    private PlannedLine(PlanId? planId, LoanId? loanId, BucketId bucketId, Money amount)
    {
        PlanId = planId;
        LoanId = loanId;
        BucketId = bucketId;
        Amount = amount;
    }

    /// <summary>The plan, or <c>null</c> for a loan.</summary>
    public PlanId? PlanId { get; }

    /// <summary>The loan, or <c>null</c> for a plan.</summary>
    public LoanId? LoanId { get; }

    /// <summary>The plan's bucket or the loan's lender.</summary>
    public BucketId BucketId { get; }

    /// <summary>The amount, above zero.</summary>
    public Money Amount { get; init; }

    /// <summary>An amount for a plan of <paramref name="bucketId"/>.</summary>
    public static PlannedLine ForPlan(PlanId planId, BucketId bucketId, Money amount) => new(planId, loanId: null, bucketId, amount);

    /// <summary>An amount for a loan lent by <paramref name="lenderBucketId"/>.</summary>
    public static PlannedLine ForLoan(LoanId loanId, BucketId lenderBucketId, Money amount) => new(planId: null, loanId, lenderBucketId, amount);
}

/// <summary>The planner's answer.</summary>
/// <param name="Lines">The planned lines, in the order they are filled.</param>
/// <param name="Ask">The tie that stopped the planner, or <c>null</c>.</param>
public sealed record PlannedAllocation(IReadOnlyList<PlannedLine> Lines, AllocationAsk? Ask);

/// <summary>A tie only the owner can decide: buckets of one priority that want more at one stage than what is left.</summary>
/// <param name="Priority">Their priority.</param>
/// <param name="Stage">The stage.</param>
/// <param name="Targets">What each target still wants at that stage (within its bucket's room), in the order of the stage; two buckets or more.</param>
public sealed record AllocationAsk(int Priority, AllocationStage Stage, IReadOnlyList<PlannedLine> Targets);
