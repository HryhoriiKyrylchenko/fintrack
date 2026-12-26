using CsCheck;
using FinTrack.Budget.Domain.Allocations;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Domain.Tests.Allocations;

/// <summary>
/// Property-based tests of the allocation engine (invariant 9, plan 1b B16): for any payment and lines, the proposed lines and the
/// remainder sum exactly to the payment; the same input gives the same proposal; no line is above what it asked, its own cap, its
/// bucket's room (shared in order) or what was left of the payment; the remainder is zero exactly when the lines take the whole
/// payment; and every figure and cap equals an independent walk written here with plain decimals.
/// </summary>
public class AllocationEnginePropertyTests
{
    private static readonly BucketId[] Buckets = [.. Enumerable.Range(0, 3).Select(_ => BucketId.From(Guid.CreateVersion7()))];

    // A line: its kind (0 plan, 1 loan, 2 bucket, 3 Unallocated without a bucket), what it asks, its own cap and its bucket.
    private sealed record Line(int Kind, decimal Requested, decimal Cap, int Bucket);

    private sealed record Case(decimal Payment, Line[] Lines, decimal?[] Rooms, Currency Currency);

    // Cents from 0.01 to 300.00 (and caps and rooms from zero), so equal caps, used-up payments and full buckets are frequent.
    private static readonly Gen<decimal> Amount = Gen.OneOf(Gen.Int[1, 30_000].Select(cents => cents / 100m), Gen.Int[1, 6].Select(units => units * 50m));
    private static readonly Gen<decimal> Cap = Gen.OneOf(Gen.Const(0m), Amount);

    private static readonly Gen<Case> ZlotyCases =
        Gen.Select(
            Gen.OneOf(Gen.Const(0m), Amount, Amount.Select(amount => amount * 4m)),
            Gen.Select(Gen.Int[0, 3], Amount, Cap, Gen.Int[0, 2], (kind, requested, cap, bucket) => new Line(kind, requested, cap, bucket)).Array[1, 8],
            Gen.OneOf(Gen.Const((decimal?)null), Cap.Select(room => (decimal?)room)).Array[3],
            (payment, lines, rooms) => new Case(payment, lines, rooms, Currency.Pln));

    // Half of the cases in yen, which have no decimals: the same number of minor units.
    private static readonly Gen<Case> Cases =
        Gen.Select(ZlotyCases, Gen.Bool, (@case, yen) => yen
            ? new Case(
                @case.Payment * 100m,
                [.. @case.Lines.Select(line => line with { Requested = line.Requested * 100m, Cap = line.Cap * 100m })],
                [.. @case.Rooms.Select(room => room * 100m)],
                Currency.Jpy)
            : @case);

    [Fact]
    public void TheLinesAndTheRemainder_SumExactlyToThePayment() =>
        Cases.Sample(@case =>
        {
            var proposal = Propose(@case);
            return proposal.Lines.Sum(line => line.Proposed.Amount) + proposal.Remainder.Amount == @case.Payment
                && proposal.Remainder.Amount >= 0m
                && proposal.Remainder.Currency == @case.Currency;
        });

    [Fact]
    public void TheSameInput_GivesTheSameProposal() =>
        Cases.Sample(@case =>
        {
            var first = Propose(@case);
            var second = Propose(@case);
            return first.Remainder == second.Remainder && first.Lines.SequenceEqual(second.Lines);
        });

    [Fact]
    public void NoLine_IsAboveWhatItAsked_ItsOwnCap_ItsSharedRoom_OrWhatWasLeft() =>
        Cases.Sample(@case =>
        {
            var proposal = Propose(@case);
            var left = @case.Payment;
            var rooms = @case.Rooms.ToArray();
            for (var index = 0; index < @case.Lines.Length; index++)
            {
                var line = @case.Lines[index];
                var proposed = proposal.Lines[index].Proposed.Amount;
                if (proposed < 0m || proposed > line.Requested || proposed > left || (line.Kind is 0 or 1 && proposed > line.Cap))
                {
                    return false;
                }

                if (line.Kind is 0 or 2 && rooms[line.Bucket] is { } room)
                {
                    if (proposed > room)
                    {
                        return false;
                    }

                    rooms[line.Bucket] = room - proposed;
                }

                left -= proposed;
            }

            return true;
        });

    [Fact]
    public void TheRemainder_IsZeroExactlyWhenTheLinesTakeTheWholePayment_AndOnlyThenALineIsCappedByIt() =>
        Cases.Sample(@case =>
        {
            var proposal = Propose(@case);
            var taken = proposal.Lines.Sum(line => line.Proposed.Amount);
            var usedUp = proposal.Lines.Any(line => line.CappedBy == AllocationCap.PaymentUsedUp);
            return (proposal.Remainder.Amount == 0m) == (taken == @case.Payment)
                && (!usedUp || proposal.Remainder.Amount == 0m);
        });

    [Fact]
    public void EveryLine_MatchesAnIndependentWalk() =>
        Cases.Sample(@case =>
        {
            var proposal = Propose(@case);
            var (lines, remainder) = Walk(@case);
            return proposal.Remainder.Amount == remainder
                && proposal.Lines.Select(line => (line.Requested.Amount, line.Proposed.Amount, line.CappedBy)).SequenceEqual(lines);
        });

    // Each line in order: the candidates in the tie order (own cap, room, what is left), the least one below the request binds, and
    // the first of equal least ones is named; a line that gets all it asked has no cap.
    private static (List<(decimal Requested, decimal Proposed, AllocationCap? CappedBy)> Lines, decimal Remainder) Walk(Case @case)
    {
        var left = @case.Payment;
        var rooms = @case.Rooms.ToArray();
        var lines = new List<(decimal, decimal, AllocationCap?)>();
        foreach (var line in @case.Lines)
        {
            var candidates = new List<(decimal Amount, AllocationCap Kind)>();
            if (line.Kind == 0)
            {
                candidates.Add((line.Cap, AllocationCap.PlanDue));
            }
            else if (line.Kind == 1)
            {
                candidates.Add((line.Cap, AllocationCap.LoanOutstanding));
            }

            var usesRoom = line.Kind is 0 or 2 && rooms[line.Bucket] is not null;
            if (usesRoom)
            {
                candidates.Add((rooms[line.Bucket]!.Value, AllocationCap.LimitRoom));
            }

            candidates.Add((left, AllocationCap.PaymentUsedUp));
            var least = candidates.Min(candidate => candidate.Amount);
            var proposed = Math.Min(line.Requested, least);
            AllocationCap? cappedBy = least < line.Requested ? candidates.First(candidate => candidate.Amount == least).Kind : null;
            lines.Add((line.Requested, proposed, cappedBy));
            left -= proposed;
            if (usesRoom)
            {
                rooms[line.Bucket] -= proposed;
            }
        }

        return (lines, left);
    }

    private static AllocationProposal Propose(Case @case)
    {
        var lines = @case.Lines.Select(line => line.Kind switch
        {
            0 => AllocationLineInput.ForPlan(MoneyOf(@case, line.Requested), MoneyOf(@case, line.Cap), Buckets[line.Bucket]),
            1 => AllocationLineInput.ForLoan(MoneyOf(@case, line.Requested), MoneyOf(@case, line.Cap)),
            2 => AllocationLineInput.ForBucket(MoneyOf(@case, line.Requested), Buckets[line.Bucket]),
            _ => AllocationLineInput.ForBucket(MoneyOf(@case, line.Requested), bucket: null),
        }).ToList();
        var rooms = Enumerable.Range(0, Buckets.Length)
            .Where(index => @case.Rooms[index] is not null)
            .ToDictionary(index => Buckets[index], index => MoneyOf(@case, @case.Rooms[index]!.Value));
        return AllocationEngine.Propose(MoneyOf(@case, @case.Payment), lines, rooms);
    }

    private static Money MoneyOf(Case @case, decimal amount) => Money.From(amount, @case.Currency);
}
