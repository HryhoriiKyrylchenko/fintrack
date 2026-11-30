using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Domain.Allocations;

/// <summary>
/// The manual allocation engine (ARCHITECTURE 4.7, plan 1b B16): a pure, deterministic proposal for one payment split across lines.
/// The lines are filled in the given order; each gets the least of what it asks, its own cap (a plan's due, a loan's outstanding
/// principal), the room left under its bucket's limit (shared by the lines to one bucket, in order; a loan line uses none) and what is
/// left of the payment. The remainder is the payment minus the proposed lines, so the lines and the remainder always sum exactly to
/// the payment (invariant 9). The caps are proposals: the command writes what the owner confirms and enforces only the hard rules.
/// </summary>
public static class AllocationEngine
{
    /// <summary>The proposal for <paramref name="payment"/> and <paramref name="lines"/>.</summary>
    /// <param name="payment">The payment, at least zero.</param>
    /// <param name="lines">The requested lines, in the order they are filled; each in the payment's currency.</param>
    /// <param name="rooms">The room under the limit today of each limited bucket, at least zero; a bucket not listed has no limit.</param>
    /// <exception cref="ArgumentException">A negative payment, room or own cap, or a line not above zero (bugs: the rules refuse them first).</exception>
    /// <exception cref="CurrencyMismatchException">A line, cap or room in another currency than the payment (a bug).</exception>
    public static AllocationProposal Propose(Money payment, IReadOnlyList<AllocationLineInput> lines, IReadOnlyDictionary<BucketId, Money> rooms)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(rooms);
        if (payment.Amount < 0m)
        {
            throw new ArgumentException("A payment is never below zero.", nameof(payment));
        }

        if (rooms.Values.Any(room => room.Amount < 0m))
        {
            throw new ArgumentException("A room under a limit is never below zero.", nameof(rooms));
        }

        var left = payment;
        var roomLeft = rooms.ToDictionary(room => room.Key, room => room.Value);
        var proposed = new List<ProposedAllocationLine>(lines.Count);
        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            var amount = line.Requested;
            AllocationCap? cappedBy = null;

            // The caps in their tie order: only a cap strictly below the amount so far binds, so of equal caps the first is named.
            void Cap(Money cap, AllocationCap kind)
            {
                if (cap < amount)
                {
                    amount = cap;
                    cappedBy = kind;
                }
            }

            if (line.OwnCap is { } own)
            {
                Cap(own.Amount, own.Kind);
            }

            if (line.Bucket is { } bucket && roomLeft.TryGetValue(bucket, out var room))
            {
                Cap(room, AllocationCap.LimitRoom);
            }

            Cap(left, AllocationCap.PaymentUsedUp);

            left -= amount;
            if (line.Bucket is { } used && roomLeft.TryGetValue(used, out var before))
            {
                roomLeft[used] = before - amount;
            }

            proposed.Add(new ProposedAllocationLine(line.Requested, amount, cappedBy));
        }

        return new AllocationProposal(proposed, left);
    }
}

/// <summary>One requested line of an allocation, as the engine needs it: what it asks, its own cap and the bucket whose room it uses.</summary>
public sealed record AllocationLineInput
{
    private AllocationLineInput(Money requested, OwnAllocationCap? ownCap, BucketId? bucket)
    {
        ArgumentNullException.ThrowIfNull(requested);
        if (requested.Amount <= 0m)
        {
            throw new ArgumentException("A line asks for an amount above zero.", nameof(requested));
        }

        if (ownCap is not null && ownCap.Amount.Amount < 0m)
        {
            throw new ArgumentException("A plan's due and a loan's outstanding principal are never below zero.", nameof(ownCap));
        }

        Requested = requested;
        OwnCap = ownCap;
        Bucket = bucket;
    }

    /// <summary>What the line asks, above zero.</summary>
    public Money Requested { get; }

    /// <summary>Its own cap (a plan's due, a loan's outstanding principal), or <c>null</c> for a bucket line.</summary>
    public OwnAllocationCap? OwnCap { get; }

    /// <summary>The bucket that receives the money and whose room it uses, or <c>null</c> (a loan line, an <c>Unallocated</c> bucket not created yet).</summary>
    public BucketId? Bucket { get; }

    /// <summary>A line to a plan: capped at <paramref name="due"/> (its <c>DueNow</c> today) and by its bucket's room.</summary>
    public static AllocationLineInput ForPlan(Money requested, Money due, BucketId bucket)
    {
        ArgumentNullException.ThrowIfNull(due);
        return new(requested, new OwnAllocationCap(AllocationCap.PlanDue, due), bucket);
    }

    /// <summary>A line to a loan: capped at <paramref name="outstanding"/>; a repayment uses no room of the lender.</summary>
    public static AllocationLineInput ForLoan(Money requested, Money outstanding)
    {
        ArgumentNullException.ThrowIfNull(outstanding);
        return new(requested, new OwnAllocationCap(AllocationCap.LoanOutstanding, outstanding), bucket: null);
    }

    /// <summary>A one-time contribution to <paramref name="bucket"/> (or <c>Unallocated</c>): capped only by its room.</summary>
    public static AllocationLineInput ForBucket(Money requested, BucketId? bucket) => new(requested, ownCap: null, bucket);
}

/// <summary>A line's own cap.</summary>
/// <param name="Kind"><see cref="AllocationCap.PlanDue"/> or <see cref="AllocationCap.LoanOutstanding"/>.</param>
/// <param name="Amount">The cap, at least zero.</param>
public sealed record OwnAllocationCap(AllocationCap Kind, Money Amount);

/// <summary>The engine's proposal.</summary>
/// <param name="Lines">One per requested line, in order.</param>
/// <param name="Remainder">The payment minus the proposed lines, never below zero.</param>
public sealed record AllocationProposal(IReadOnlyList<ProposedAllocationLine> Lines, Money Remainder);

/// <summary>One line of a proposal.</summary>
/// <param name="Requested">What the line asked.</param>
/// <param name="Proposed">What the engine proposes, from zero up to <paramref name="Requested"/>.</param>
/// <param name="CappedBy">The binding cap when <paramref name="Proposed"/> is below <paramref name="Requested"/>, otherwise <c>null</c>.</param>
public sealed record ProposedAllocationLine(Money Requested, Money Proposed, AllocationCap? CappedBy);
