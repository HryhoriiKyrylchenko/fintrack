using CsCheck;
using FinTrack.Budget.Domain.Allocations;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Tests.Allocations;

/// <summary>
/// Property-based tests of the automatic planner (invariant 9, plan 2 C15): for any demands, the planned lines go through the engine
/// unchanged and sum with the remainder to the payment; the same input gives the same answer; nothing worse gets money while a better
/// priority wants more, nor a due while a debt of its priority does; the planner asks exactly at a tie the payment cannot cover, and
/// proposes nothing at that stage or after it; answering an ask takes nothing from a proposed line, leaves no remainder and is never asked
/// again; and every figure equals an independent walk written here with plain decimals.
/// </summary>
public class AllocationPlannerPropertyTests
{
    private const int BucketCount = 4;

    private static readonly BucketId[] Buckets = [.. Enumerable.Range(0, BucketCount).Select(_ => BucketId.From(Guid.CreateVersion7()))];
    private static readonly PlanId[] PlanIds = [.. Enumerable.Range(0, 6).Select(_ => PlanId.From(Guid.CreateVersion7()))];
    private static readonly LoanId[] LoanIds = [.. Enumerable.Range(0, 5).Select(_ => LoanId.From(Guid.CreateVersion7()))];

    private sealed record PlanCase(int Bucket, decimal Shortfall, decimal Due, int Since);

    private sealed record LoanCase(int Bucket, decimal Outstanding);

    private sealed record Case(decimal Left, int[] Priorities, decimal?[] Rooms, PlanCase[] Plans, LoanCase[] Loans, int MaxLines, Currency Currency);

    /// <summary>One amount wanted at one stage, with its bucket's room already taken into account; <c>Index</c> is the plan's or the loan's.</summary>
    private sealed record Want(int Priority, AllocationStage Stage, int Bucket, int Index, decimal Amount);

    // Whole tens and cents, zero often, so that equal sums, exact covers and full buckets are frequent.
    private static readonly Gen<decimal> Amounts = Gen.OneOf(Gen.Int[1, 8].Select(tens => tens * 10m), Gen.Int[1, 9_000].Select(cents => cents / 100m));
    private static readonly Gen<decimal> OrZero = Gen.Frequency((1, Gen.Const(0m)), (3, Amounts));

    // Few priorities, so ties are frequent; the values outside 1 to 99 are what a stored bucket may hold unchecked.
    private static readonly Gen<int> AnyPriority = Gen.Int[0, 5].Select(index => new[] { 1, 1, 2, 99, -7, 1_000_000 }[index]);

    private static readonly Gen<Case> ZlotyCases = Gen.Select(
        Gen.OneOf(OrZero, Gen.Int[0, 60].Select(tens => tens * 10m)),
        AnyPriority.Array[BucketCount],
        Gen.OneOf(Gen.Const((decimal?)null), OrZero.Select(room => (decimal?)room)).Array[BucketCount],
        Gen.Select(Gen.Int[0, BucketCount - 1], OrZero, OrZero, Gen.Int[0, 3], (bucket, shortfall, due, since) => new PlanCase(bucket, shortfall, due, since)).Array[0, 6],
        Gen.Select(Gen.Int[0, BucketCount - 1], Amounts, (bucket, outstanding) => new LoanCase(bucket, outstanding)).Array[0, 5],
        Gen.Frequency((3, Gen.Const(50)), (1, Gen.Int[0, 5])),
        (left, priorities, rooms, plans, loans, maxLines) => new Case(left, priorities, rooms, plans, loans, maxLines, Currency.Pln));

    // Half of the cases in yen, which have no decimals: the same number of minor units.
    private static readonly Gen<Case> Cases = Gen.Select(ZlotyCases, Gen.Bool, (@case, yen) => yen
        ? @case with
        {
            Left = @case.Left * 100m,
            Rooms = [.. @case.Rooms.Select(room => room * 100m)],
            Plans = [.. @case.Plans.Select(plan => plan with { Shortfall = plan.Shortfall * 100m, Due = plan.Due * 100m })],
            Loans = [.. @case.Loans.Select(loan => loan with { Outstanding = loan.Outstanding * 100m })],
            Currency = Currency.Jpy,
        }
        : @case);

    [Fact]
    public void ThePlannedLines_PassTheEngineUnchanged_AndSumWithTheRemainderToThePayment_TheSameTwice() =>
        Cases.Sample(@case =>
        {
            var planned = Plan(@case);
            var again = Plan(@case);
            var proposal = Fill(@case, planned.Lines);

            return planned.Lines.SequenceEqual(again.Lines)
                && planned.Ask?.Priority == again.Ask?.Priority && planned.Ask?.Stage == again.Ask?.Stage
                && (planned.Ask?.Targets ?? []).SequenceEqual(again.Ask?.Targets ?? [])
                && proposal.Lines.All(line => line.CappedBy is null && line.Proposed == line.Requested && line.Proposed.Amount > 0m)
                && proposal.Lines.Sum(line => line.Proposed.Amount) + proposal.Remainder.Amount == @case.Left
                && proposal.Remainder.Amount >= 0m
                && planned.Lines.Count <= @case.MaxLines
                && planned.Lines.Select(line => (line.PlanId, line.LoanId)).Distinct().Count() == planned.Lines.Count;
        }, iter: 5_000);

    [Fact]
    public void WhileABetterPriorityWantsMore_NothingWorseGetsMoney_NorADueWhileADebtOfItsPriorityDoes() =>
        Cases.Sample(@case =>
        {
            var given = Given(@case, Plan(@case).Lines);
            var wants = Wants(@case);
            for (var better = 0; better < wants.Count; better++)
            {
                if (given[better] == wants[better].Amount)
                {
                    continue;
                }

                for (var other = 0; other < wants.Count; other++)
                {
                    var isWorse = wants[other].Priority > wants[better].Priority
                        || (wants[other].Priority == wants[better].Priority && wants[other].Stage > wants[better].Stage);
                    if (isWorse && given[other] != 0m)
                    {
                        return false;
                    }
                }
            }

            return true;
        }, iter: 5_000);

    [Fact]
    public void ItAsksExactlyAtATieThatWhatIsLeftCannotCover_AndEveryLineMatchesAnIndependentWalk() =>
        Cases.Sample(@case =>
        {
            var (lines, tie) = Walk(@case);
            var planned = Plan(@case);

            return planned.Lines.Select(Shown).SequenceEqual(lines)
                && (planned.Ask is null) == (tie is null)
                && (planned.Ask is not { } ask || (
                    (ask.Priority, ask.Stage) == (tie![0].Priority, tie[0].Stage)
                    && ask.Targets.Select(Shown).SequenceEqual(tie.Select(want => (want.Stage == AllocationStage.Loan, want.Index, want.Amount)))
                    && ask.Targets.Select(target => target.BucketId).SequenceEqual(tie.Select(want => Buckets[want.Bucket]))));
        }, iter: 5_000);

    [Fact]
    public void AnAnsweredAsk_InAnyOrder_TakesNothingFromAProposedLine_UsesUpThePayment_AndIsNotAskedAgain() =>
        Gen.Select(Cases, Gen.Int.Array[11]).Sample((drawn, order) =>
        {
            var @case = drawn with { MaxLines = 50 };
            if (Plan(@case) is not { Ask: { } ask } planned)
            {
                return true;
            }

            // The proposed lines stay; the tied targets share only the remainder, in the owner's order, on their line when they have one.
            var left = Fill(@case, planned.Lines).Remainder;
            List<PlannedLine> answer = [.. planned.Lines];
            foreach (var target in ask.Targets.Select((target, index) => (Target: target, Key: order[index])).OrderBy(pair => pair.Key).Select(pair => pair.Target))
            {
                var share = target.Amount <= left ? target.Amount : left;
                if (share.Amount <= 0m)
                {
                    continue;
                }

                left -= share;
                var index = answer.FindIndex(line => Same(line, target));
                if (index < 0)
                {
                    answer.Add(target with { Amount = share });
                }
                else
                {
                    answer[index] = answer[index] with { Amount = answer[index].Amount + share };
                }
            }

            var filled = Fill(@case, answer);
            var after = AllocationPlanner.Plan(
                filled.Remainder,
                [.. Demands(@case).Where(plan => !answer.Exists(line => line.PlanId == plan.PlanId))],
                [.. LoanDemands(@case).Where(loan => !answer.Exists(line => line.LoanId == loan.LoanId))],
                RoomsOf(@case),
                50 - answer.Count);
            return filled.Remainder.Amount == 0m && after.Lines.Count == 0 && after.Ask is null
                && filled.Lines.Select(line => line.Proposed).SequenceEqual(answer.Select(line => line.Amount))
                && planned.Lines.Select((line, index) => Same(line, answer[index]) && filled.Lines[index].Proposed >= line.Amount).All(kept => kept);
        }, iter: 5_000);

    private static bool Same(PlannedLine left, PlannedLine right) => left.PlanId == right.PlanId && left.LoanId == right.LoanId;

    private static (bool IsLoan, int Index, decimal Amount) Shown(PlannedLine line) =>
        (line.LoanId is not null, line.PlanId is { } plan ? Array.IndexOf(PlanIds, plan) : Array.IndexOf(LoanIds, line.LoanId!.Value), line.Amount.Amount);

    // Everything wanted, in the order it is served, each plan's part within its bucket's room after the bucket's earlier parts.
    private static List<Want> Wants(Case @case)
    {
        var wants = @case.Plans.SelectMany((plan, index) => new[]
            {
                (Want: new Want(@case.Priorities[plan.Bucket], AllocationStage.Shortfall, plan.Bucket, index, plan.Shortfall), Age: plan.Since),
                (Want: new Want(@case.Priorities[plan.Bucket], AllocationStage.Due, plan.Bucket, index, plan.Due), Age: 0),
            })
            .Concat(@case.Loans.Select((loan, index) => (Want: new Want(@case.Priorities[loan.Bucket], AllocationStage.Loan, loan.Bucket, index, loan.Outstanding), Age: 0)))
            .OrderBy(each => each.Want.Priority).ThenBy(each => each.Want.Stage).ThenBy(each => each.Age).ThenBy(each => each.Want.Index)
            .Select(each => each.Want);
        var rooms = @case.Rooms.ToArray();
        var capped = new List<Want>();
        foreach (var want in wants)
        {
            var amount = want.Amount;
            if (want.Stage != AllocationStage.Loan && rooms[want.Bucket] is { } room)
            {
                amount = Math.Min(amount, room);
                rooms[want.Bucket] = room - amount;
            }

            if (amount > 0m)
            {
                capped.Add(want with { Amount = amount });
            }
        }

        return capped;
    }

    // The expected lines (a loan or a plan, its index, the amount), and the tied wants when the payment cannot cover a stage of two buckets.
    private static (List<(bool IsLoan, int Index, decimal Amount)> Lines, List<Want>? Tie) Walk(Case @case)
    {
        var left = @case.Left;
        var lines = new List<(bool IsLoan, int Index, decimal Amount)>();
        foreach (var stage in Wants(@case).GroupBy(want => (want.Priority, want.Stage)))
        {
            if (left == 0m || lines.Count >= @case.MaxLines)
            {
                break;
            }

            if (stage.Sum(want => want.Amount) > left && stage.Any(want => want.Bucket != stage.First().Bucket))
            {
                return (lines, [.. stage]);
            }

            foreach (var want in stage.TakeWhile(_ => left > 0m && lines.Count < @case.MaxLines))
            {
                var amount = Math.Min(want.Amount, left);
                left -= amount;
                var isLoan = want.Stage == AllocationStage.Loan;
                var existing = lines.FindIndex(line => !isLoan && !line.IsLoan && line.Index == want.Index);
                if (existing < 0)
                {
                    lines.Add((isLoan, want.Index, amount));
                }
                else
                {
                    lines[existing] = lines[existing] with { Amount = lines[existing].Amount + amount };
                }
            }
        }

        return (lines, null);
    }

    // What each want got: a plan's line covers its shortfall first, then its due.
    private static List<decimal> Given(Case @case, IReadOnlyList<PlannedLine> lines)
    {
        var unspent = lines.Select(Shown).ToDictionary(line => (line.IsLoan, line.Index), line => line.Amount);
        return
        [
            .. Wants(@case).Select(want =>
            {
                var key = (want.Stage == AllocationStage.Loan, want.Index);
                var got = Math.Min(want.Amount, unspent.GetValueOrDefault(key));
                unspent[key] = unspent.GetValueOrDefault(key) - got;
                return got;
            }),
        ];
    }

    private static PlannedAllocation Plan(Case @case) =>
        AllocationPlanner.Plan(MoneyOf(@case, @case.Left), Demands(@case), LoanDemands(@case), RoomsOf(@case), @case.MaxLines);

    private static List<PlanDemand> Demands(Case @case) =>
        [.. @case.Plans.Select((plan, index) => new PlanDemand(PlanIds[index], Buckets[plan.Bucket], @case.Priorities[plan.Bucket],
            MoneyOf(@case, plan.Shortfall + plan.Due), MoneyOf(@case, plan.Shortfall), plan.Shortfall > 0m ? new YearMonth(2025, 1).AddMonths(plan.Since) : null))];

    private static List<LoanDemand> LoanDemands(Case @case) =>
        [.. @case.Loans.Select((loan, index) => new LoanDemand(LoanIds[index], Buckets[loan.Bucket], @case.Priorities[loan.Bucket], MoneyOf(@case, loan.Outstanding)))];

    private static Dictionary<BucketId, Money> RoomsOf(Case @case) =>
        Enumerable.Range(0, BucketCount).Where(index => @case.Rooms[index] is not null).ToDictionary(index => Buckets[index], index => MoneyOf(@case, @case.Rooms[index]!.Value));

    // The engine over lines to plans and loans, with the caps the handler gives it.
    private static AllocationProposal Fill(Case @case, IReadOnlyList<PlannedLine> lines) =>
        AllocationEngine.Propose(
            MoneyOf(@case, @case.Left),
            [.. lines.Select(line => line.PlanId is { } plan
                ? AllocationLineInput.ForPlan(line.Amount, Demands(@case).Single(demand => demand.PlanId == plan).DueNow, line.BucketId)
                : AllocationLineInput.ForLoan(line.Amount, LoanDemands(@case).Single(demand => demand.LoanId == line.LoanId).Outstanding))],
            RoomsOf(@case));

    private static Money MoneyOf(Case @case, decimal amount) => Money.From(amount, @case.Currency);
}
