using CsCheck;
using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using AllocationMode = FinTrack.Budget.Contracts.V1.Allocations.AllocationMode;
using AllocationPreselectedDto = FinTrack.Budget.Contracts.V1.Allocations.AllocationPreselectedDto;
using AllocationPreviewDto = FinTrack.Budget.Contracts.V1.Allocations.AllocationPreviewDto;
using AllocationStage = FinTrack.Budget.Contracts.V1.Allocations.AllocationStage;
using PreviewAllocation = FinTrack.Budget.Contracts.V1.Allocations.PreviewAllocation;
using PreviewAllocationLine = FinTrack.Budget.Contracts.V1.Allocations.PreviewAllocationLine;

namespace FinTrack.Budget.Application.Tests.Histories;

/// <summary>
/// The automatic mode of the allocation preview in the model test (plan 2 C14, C15, step 28). Every request the model previews by hand is
/// previewed automatically too, once with its lines fixed and once without lines. The answer is worked out here a second time from the
/// journal and the stored buckets, without the planner, the state's plan code or its loans
/// (except whether a plan's end is known, which is the state's).
/// </summary>
public partial class BudgetModelTests
{
    // What random histories rarely have together: buckets of one currency with equal and different priorities, plans behind and due this
    // month, open loans, and a limit. The numbers mean what ModelRun.Interpret says.
    private static readonly Step[] Prioritised =
    [
        Accepted(Kind.CreateBucket, a: 3, b: 0),
        Accepted(Kind.CreateBucket, a: 3, b: 1),
        Accepted(Kind.CreateBucket, a: 3, b: 2),
        Accepted(Kind.OpeningBalance, a: 0, units: 20_000),
        Accepted(Kind.OpeningBalance, a: 1, units: 20_000),
        Accepted(Kind.SetPriority, a: 0, b: 0),
        Accepted(Kind.SetPriority, a: 1, b: 0),
        Accepted(Kind.SetPriority, a: 2, b: 1),
        Accepted(Kind.CreatePlan, a: 0, b: 0, units: 1_000),
        Accepted(Kind.CreatePlan, a: 1, b: 3, units: 4_000),
        Accepted(Kind.CreatePlan, a: 2, b: 2, units: 3_000),
        Accepted(Kind.Borrow, a: 0, units: 5_000),
        Accepted(Kind.Borrow, a: 1, units: 2_000),
        Accepted(Kind.SetBucketLimit, a: 2, units: 10_000),
    ];

    private static readonly Gen<Operation[]> PrioritisedHistories = OperationsOf(Gen.Frequency(
        (12, Gen.Const(Kind.Allocate)),
        (3, Gen.Const(Kind.AllocateLoans)),
        (6, Gen.OneOf(Gen.Const(Kind.Borrow), Gen.Const(Kind.CreatePlan), Gen.Const(Kind.Repay), Gen.Const(Kind.Deposit))),
        (4, Gen.OneOf(Gen.Const(Kind.SetPriority), Gen.Const(Kind.SaveSettings))),
        (3, Gen.OneOf(Gen.Const(Kind.SetBucketLimit), Gen.Const(Kind.PausePlan), Gen.Const(Kind.SetPlanEnd), Gen.Const(Kind.WaiveShortfall), Gen.Const(Kind.Reverse))))).Array[1, 25];

    // The checks are Preview's (CheckAutomatic) and Execute's.
    [Fact]
    public void AutomaticAllocations_FollowTheJournal_AfterHistoriesWithPriorities() =>
        PrioritisedHistories.Sample(
            operations =>
            {
                var run = PrioritisedRun();
                foreach (var operation in operations)
                {
                    run.Execute(operation);
                }

                run.CheckInvariants();
            },
            iter: 300);

    // Fixed previews, not a count over random histories, prove that the checks reach each case (as for the commands: the fixed histories
    // of BudgetModelTests.cs, which also confirm an automatic proposal).
    [Fact]
    public void AutomaticAllocations_ReachEveryCase()
    {
        var run = PrioritisedRun();

        // Buckets 0 and 1 share the best priority: shortfalls of 40 and 40, loans of 50 and 20, dues of 10 and 40.
        run.CasesOf(70m).ShouldContain("asked at Shortfall");
        run.CasesOf(130m).ShouldContain("asked at Loan");
        run.CasesOf(180m).ShouldBe(["planned", "planned after fixed lines", "asked at Due"], ignoreOrder: true);

        // Bucket 0 alone has the best priority, so each policy has a target.
        run.Execute(Accepted(Kind.SetPriority, a: 1, b: 1).Operation with { IdSeed = new Guid(101, 0, 0, new byte[8]) }).Result.IsSuccess.ShouldBeTrue();
        foreach (var (policy, reached) in new[]
        {
            (Domain.Settings.RemainderPolicy.ExtraDeposit, "preselected a bucket"),
            (Domain.Settings.RemainderPolicy.RepayLoan, "preselected a loan"),
            (Domain.Settings.RemainderPolicy.Prepay, "preselected a plan"),
        })
        {
            run.Execute(Accepted(Kind.SaveSettings, b: (int)policy).Operation).Result.IsSuccess.ShouldBeTrue();
            run.CasesOf(1_000m).ShouldContain(reached);
        }
    }

    private static ModelRun PrioritisedRun()
    {
        var run = new ModelRun();
        foreach (var (index, step) in Prioritised.Index())
        {
            run.Execute(step.Operation with { IdSeed = new Guid(index + 1, 0, 0, new byte[8]) }).Result.IsSuccess.ShouldBeTrue($"step {index + 1}");
        }

        return run;
    }

    private sealed partial class ModelRun
    {
        // Commands made from an automatic proposal and its preselected target, dated today and without a raise: they must be accepted.
        private readonly HashSet<Guid> confirmedAsProposed = [];

        // The cases of an answer that the checks reached since CasesOf cleared them.
        private readonly HashSet<string> cases = [];

        /// <summary>Previews and checks a payment from outside, by hand with 1 to Unallocated and automatically with and without that line, and names the cases reached.</summary>
        public IReadOnlyCollection<string> CasesOf(decimal payment)
        {
            cases.Clear();
            Preview(new PreviewAllocation(Money.From(payment, Currency.Pln), [new PreviewAllocationLine(Money.From(1m, Currency.Pln), Unallocated: Currency.Pln)])).IsSuccess.ShouldBeTrue();
            return [.. cases];
        }

        private void Reach(string name, bool reached)
        {
            if (reached)
            {
                cases.Add(name);
            }
        }

        private void ReachPreselected(AllocationPreviewDto answer)
        {
            Reach("preselected a plan", answer.Preselected?.PlanId is not null);
            Reach("preselected a loan", answer.Preselected?.LoanId is not null);
            Reach("preselected a bucket", answer.Preselected?.BucketId is not null);
        }

        /// <summary>Whether an automatic proposal was confirmed (every one must be accepted).</summary>
        public bool ConfirmedAProposal => confirmedAsProposed.Count > 0;

        private Result<AllocationPreviewDto> Ask(PreviewAllocation query) =>
            Wait(new PreviewAllocationHandler(new BudgetStateLoader(budget, budget), clock).Handle(query, TestContext.Current.CancellationToken));

        // The automatic answers to a request whose manual preview is given.
        private void CheckAutomatic(PreviewAllocation query, Result<AllocationPreviewDto> manual)
        {
            var semiAutomatic = Ask(query with { Mode = AllocationMode.Automatic });
            semiAutomatic.Errors.Select(error => error.Message).ShouldBe(manual.Errors.Select(error => error.Message), "the modes share their rules");
            if (manual.IsSuccess)
            {
                manual.Value.Ask.ShouldBeNull();
                manual.Value.Preselected.ShouldBe(ExpectedPreselected(query, manual.Value));
                ReachPreselected(manual.Value);
                CheckAutomatic(query, manual.Value, semiAutomatic.Value);
            }

            var alone = query with { Lines = [] };
            var automatic = Ask(alone with { Mode = AllocationMode.Automatic });
            if (automatic.IsSuccess)
            {
                CheckAutomatic(alone, new AllocationPreviewDto(query.Amount, [], query.Amount), automatic.Value);
            }
        }

        private void CheckAutomatic(PreviewAllocation query, AllocationPreviewDto manual, AllocationPreviewDto answer)
        {
            var again = Ask(query with { Mode = AllocationMode.Automatic }).Value;
            Shown(again).ShouldBe(Shown(answer), "invariant 9: the same input gave another answer");
            (answer.Lines.Sum(line => line.Proposed.Amount) + answer.Remainder.Amount).ShouldBe(query.Amount.Amount, "invariant 9: the split does not sum to the payment");
            answer.Remainder.Amount.ShouldBeGreaterThanOrEqualTo(0m);

            // The owner's lines come first and get what they get by hand; the planned ones ask what they get.
            var fixedCount = query.Lines.Count;
            answer.Lines.Take(fixedCount).Select(line => line with { Loans = null }).ShouldBe(manual.Lines.Select(line => line with { Loans = null }));
            answer.Lines.Take(fixedCount).Select(Items).ShouldBe(manual.Lines.Select(Items));
            var planned = answer.Lines.Skip(fixedCount).ToList();
            planned.ShouldAllBe(line => line.Proposed.Amount > 0m && line.Proposed == line.Requested && line.CappedBy == null
                && line.BucketId == null && line.Unallocated == null && line.LoansOfBucketId == null && line.Loans == null);

            var (lines, tie) = Walk(Wants(query, manual), manual.Remainder.Amount, PreviewAllocation.MaxLines - fixedCount);
            planned.Select(line => (line.PlanId ?? line.LoanId!.Value, line.Proposed.Amount)).ShouldBe(lines);
            (answer.Ask is null).ShouldBe(tie is null);
            answer.Preselected.ShouldBe(answer.Ask is null ? ExpectedPreselected(query, answer) : null);
            Reach("planned", planned.Count > 0);
            Reach("planned after fixed lines", planned.Count > 0 && fixedCount > 0);
            Reach($"asked at {answer.Ask?.Stage}", answer.Ask is not null);
            ReachPreselected(answer);
            if (answer.Ask is not { } ask)
            {
                return;
            }

            (ask.Priority, ask.Stage).ShouldBe((tie![0].Priority, tie[0].Stage));
            ask.Targets.Select(target => (target.PlanId ?? target.LoanId!.Value, target.BucketId, target.Amount.Amount)).ShouldBe(tie.Select(want => (want.TargetId, want.Bucket, want.Amount)));
            (ask.Stage == AllocationStage.Loan ? ask.Targets.All(target => target.PlanId is null) : ask.Targets.All(target => target.LoanId is null)).ShouldBeTrue();

            // The answer to the ask: the proposed lines stay, and the targets share only the remainder in the owner's order (here backwards).
            var left = answer.Remainder;
            var sent = planned.Select(line => new PreviewAllocationLine(line.Proposed, line.PlanId, line.LoanId)).ToList();
            foreach (var wanted in ask.Targets.Reverse())
            {
                var share = wanted.Amount <= left ? wanted.Amount : left;
                if (share.Amount <= 0m)
                {
                    continue;
                }

                left -= share;
                var index = wanted.PlanId is null ? -1 : sent.FindIndex(line => line.PlanId == wanted.PlanId);
                if (index < 0)
                {
                    sent.Add(new PreviewAllocationLine(share, wanted.PlanId, wanted.LoanId));
                }
                else
                {
                    sent[index] = sent[index] with { Amount = sent[index].Amount + share };
                }
            }

            var answered = Ask(query with { Mode = AllocationMode.Automatic, Lines = [.. query.Lines, .. sent] }).Value;
            answered.Ask.ShouldBeNull("an answered ask was asked again");
            answered.Remainder.Amount.ShouldBe(0m);
            answered.Lines.Skip(query.Lines.Count).Select(line => (line.PlanId, line.LoanId, line.Proposed))
                .ShouldBe(sent.Select(line => (line.PlanId, line.LoanId, Proposed: line.Amount)));
        }

        // One amount wanted at one stage, within its bucket's room.
        private sealed record Want(int Priority, AllocationStage Stage, Guid Bucket, Guid TargetId, decimal Amount);

        // Everything the buckets with a priority want after the owner's lines, in the order it is served, from the journal: a plan's
        // shortfall and due are what its months accrued (Accruals) less its credit (CreditOf), a loan's what is not repaid.
        private List<Want> Wants(PreviewAllocation query, AllocationPreviewDto manual)
        {
            var effective = Effective();
            var priorities = MayReceive(query).Where(bucket => bucket.Priority is not null).ToDictionary(bucket => bucket.Id, bucket => bucket.Priority!.Value);
            var accruals = Accruals(effective, CurrentMonth);
            var wants = new List<(Want Want, YearMonth Since)>();
            foreach (var plan in effective.OfType<PlanCreated>().Where(plan => priorities.ContainsKey(plan.BucketId.Value) && !query.Lines.Any(line => line.PlanId == plan.Id)))
            {
                var (contributed, waived, _) = CreditOf(accruals, effective, plan.PlanId);
                var unpaid = -(contributed + waived);
                var shortfall = 0m;
                YearMonth? since = null;
                for (var month = plan.ValidFrom; month <= CurrentMonth; month = month.Next())
                {
                    unpaid += accruals.GetValueOrDefault((plan.Id, month));
                    if (month < CurrentMonth && unpaid > 0m)
                    {
                        since ??= month;
                        shortfall = unpaid;
                    }
                }

                wants.Add((new Want(priorities[plan.BucketId.Value], AllocationStage.Shortfall, plan.BucketId.Value, plan.Id, shortfall), since ?? CurrentMonth));
                wants.Add((new Want(priorities[plan.BucketId.Value], AllocationStage.Due, plan.BucketId.Value, plan.Id, Math.Max(0m, unpaid) - shortfall), CurrentMonth));
            }

            wants.AddRange(Outstanding(effective)
                .Where(loan => priorities.ContainsKey(loan.Lender) && !query.Lines.Any(line => line.LoanId == loan.Loan || line.LoansOfBucketId == loan.Lender))
                .Select(loan => (new Want(priorities[loan.Lender], AllocationStage.Loan, loan.Lender, loan.Loan, loan.Left), CurrentMonth)));

            var used = new Dictionary<Guid, decimal>();
            var within = new List<Want>();
            foreach (var (want, _) in wants.OrderBy(each => each.Want.Priority).ThenBy(each => each.Want.Stage).ThenBy(each => each.Since))
            {
                var amount = want.Stage != AllocationStage.Loan && RoomAfter(effective, want.Bucket, manual) is { } room
                    ? Math.Min(want.Amount, room - used.GetValueOrDefault(want.Bucket))
                    : want.Amount;
                if (amount > 0m)
                {
                    within.Add(want with { Amount = amount });
                    used[want.Bucket] = used.GetValueOrDefault(want.Bucket) + (want.Stage == AllocationStage.Loan ? 0m : amount);
                }
            }

            return within;
        }

        // The planned lines and the tie: stage by stage, until the money or the lines run out or two buckets want more than what is left.
        private static (List<(Guid Target, decimal Amount)> Lines, List<Want>? Tie) Walk(List<Want> wants, decimal left, int maxLines)
        {
            var lines = new List<(Guid Target, decimal Amount)>();
            foreach (var stage in wants.GroupBy(want => (want.Priority, want.Stage)).Select(group => group.ToList()))
            {
                if (left > 0m && lines.Count < maxLines && stage.Sum(want => want.Amount) > left && stage.Select(want => want.Bucket).Distinct().Count() > 1)
                {
                    return (lines, stage);
                }

                foreach (var want in stage.Where(_ => left > 0m && lines.Count < maxLines))
                {
                    var amount = Math.Min(left, want.Amount);
                    left -= amount;
                    var line = lines.FindIndex(earlier => earlier.Target == want.TargetId);
                    if (line >= 0)
                    {
                        lines[line] = (want.TargetId, lines[line].Amount + amount);
                    }
                    else
                    {
                        lines.Add((want.TargetId, amount));
                    }
                }
            }

            return (lines, null);
        }

        // Where the owner's policy puts the remainder of an answer that asks nothing, from the journal and the stored buckets.
        private AllocationPreselectedDto? ExpectedPreselected(PreviewAllocation query, AllocationPreviewDto answer)
        {
            var left = answer.Remainder.Amount;
            var policy = StoredPolicy();
            if (left == 0m || policy == Domain.Settings.RemainderPolicy.Ask)
            {
                return null;
            }

            var effective = Effective();
            var receivers = MayReceive(query);
            var state = BudgetState.Replay(budget.Buckets, budget.Journal, Today);
            AllocationPreselectedDto Preselected(Guid? plan, Guid? loan, Guid? bucket, decimal? cap) =>
                new(plan, loan, bucket, Money.From(Math.Min(left, cap ?? left), query.Amount.Currency));

            if (policy == Domain.Settings.RemainderPolicy.RepayLoan)
            {
                foreach (var loan in Outstanding(effective).Where(loan => receivers.Exists(bucket => bucket.Id == loan.Lender)))
                {
                    var paid = answer.Lines.Where(line => line.LoanId == loan.Loan).Sum(line => line.Proposed.Amount)
                        + answer.Lines.SelectMany(line => line.Loans ?? []).Where(share => share.LoanId == loan.Loan).Sum(share => share.Proposed.Amount);
                    if (loan.Left > paid)
                    {
                        return Preselected(null, loan.Loan, null, loan.Left - paid);
                    }
                }

                return null;
            }

            // The model's plans and pauses end, if at all, well within three years.
            var uncapped = policy == Domain.Settings.RemainderPolicy.Prepay ? Uncapped(effective, CurrentMonth.AddMonths(36)) : [];
            var accruals = policy == Domain.Settings.RemainderPolicy.Prepay ? Accruals(effective, CurrentMonth) : [];
            Guid? Prepayable(Guid bucket) => effective.OfType<PlanCreated>()
                .Where(plan => plan.BucketId.Value == bucket && uncapped.Any(pair => pair.Key.Plan == plan.Id && pair.Key.Month > CurrentMonth && pair.Value > 0m)
                    && !(Settles(plan) <= 0m))
                .Select(plan => (Guid?)plan.Id).FirstOrDefault();

            // What a plan with a known end accrues through it, less its credit and its line; null without one (whether the end is known is
            // the state's, as in CheckPlanReads).
            decimal? Settles(PlanCreated plan)
            {
                if (state.StandingOf(state.FindPlan(plan.PlanId)!).EffectiveEnd is null)
                {
                    return null;
                }

                var (contributed, waived, _) = CreditOf(accruals, effective, plan.PlanId);
                return accruals.Where(pair => pair.Key.Plan == plan.Id).Sum(pair => pair.Value)
                    + uncapped.Where(pair => pair.Key.Plan == plan.Id && pair.Key.Month > CurrentMonth).Sum(pair => pair.Value)
                    - contributed - waived
                    - answer.Lines.Where(line => line.PlanId == plan.Id).Sum(line => line.Proposed.Amount);
            }

            // The lesser of the room and what the plan can still settle, or null without either.
            decimal? PrepayCap(Guid bucket) =>
                new[] { RoomAfter(effective, bucket, answer), Settles(effective.OfType<PlanCreated>().Single(plan => plan.Id == Prepayable(bucket))) }.Min();

            var able = receivers
                .Where(bucket => bucket.Priority is not null && !(RoomAfter(effective, bucket.Id, answer) <= 0m)
                    && (policy != Domain.Settings.RemainderPolicy.Prepay || Prepayable(bucket.Id) is not null))
                .ToList();
            var best = able.Where(bucket => bucket.Priority == able.Min(other => other.Priority)).ToList();
            return best.Count != 1 ? null
                : policy == Domain.Settings.RemainderPolicy.Prepay ? Preselected(Prepayable(best[0].Id), null, null, PrepayCap(best[0].Id))
                : Preselected(null, null, best[0].Id, RoomAfter(effective, best[0].Id, answer));
        }

        // The confirmed lines of an automatic proposal: its lines, and what it preselects added to its target's line or as one more line.
        private List<((Guid? Plan, Guid? Loan, Guid? Bucket, Currency? Unallocated) Target, decimal Amount)> AsProposed(AllocationPreviewDto answer)
        {
            var lines = answer.Lines.Where(line => line.Proposed.Amount > 0m)
                .Select(line => (Target: (line.PlanId, line.LoanId, line.BucketId, line.Unallocated), line.Proposed.Amount)).ToList();
            if (answer.Preselected is { } extra)
            {
                // Unallocated may have a line under its currency.
                Currency? byCurrency = extra.BucketId is { } id && budget.Buckets.Single(bucket => bucket.Id == id) is { SystemRole: BucketSystemRole.Unallocated } unallocated ? unallocated.Currency : null;
                var line = lines.FindIndex(each => each.Target == (extra.PlanId, extra.LoanId, extra.BucketId, null) || (byCurrency is not null && each.Target.Unallocated == byCurrency));
                if (line >= 0)
                {
                    lines[line] = lines[line] with { Amount = lines[line].Amount + extra.Amount.Amount };
                }
                else
                {
                    lines.Add(((extra.PlanId, extra.LoanId, extra.BucketId, null), extra.Amount.Amount));
                }
            }

            return lines;
        }

        // The active buckets of the payment's currency, without its source.
        private List<Bucket> MayReceive(PreviewAllocation query) =>
            [.. budget.Buckets.Where(bucket => bucket.Status == BucketStatus.Active && bucket.Currency == query.Amount.Currency && bucket.Id != query.FromBucketId
                && !(bucket.SystemRole == BucketSystemRole.Unallocated && query.FromUnallocated == bucket.Currency))];

        private List<JournalEntry> Effective()
        {
            var journal = budget.Journal.ToList();
            var reversed = BudgetState.ReversedEntryIds(journal);
            return [.. ReplayOrder.Sort(journal.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id)))];
        }

        // The loans not repaid in full, oldest first.
        private static List<(Guid Loan, Guid Lender, decimal Left)> Outstanding(List<JournalEntry> effective) =>
            [.. effective.OfType<Borrow>()
                .Select(borrow => (Loan: borrow.Id, Lender: borrow.LenderBucketId.Value,
                    Left: borrow.Principal.Amount - effective.OfType<Repayment>().Where(repayment => repayment.LoanId.Value == borrow.Id).Sum(repayment => repayment.Amount.Amount)))
                .Where(loan => loan.Left > 0m)];

        // The room under a bucket's limit today after the plan and bucket lines of an answer, or null without a limit.
        private decimal? RoomAfter(List<JournalEntry> effective, Guid bucket, AllocationPreviewDto answer)
        {
            if (LimitOn(effective, BucketId.From(bucket), Today) is not { } limit)
            {
                return null;
            }

            var held = effective.SelectMany(NetChanges).Where(change => change.Bucket.Value == bucket).Sum(change => change.Change);
            var received = answer.Lines
                .Where(line => line.BucketId == bucket || (line.PlanId is { } plan && effective.OfType<PlanCreated>().Single(created => created.Id == plan).BucketId.Value == bucket)
                    || (line.Unallocated is not null && budget.Buckets.Any(each => each.Id == bucket && each.SystemRole == BucketSystemRole.Unallocated && each.Currency == line.Unallocated)))
                .Sum(line => line.Proposed.Amount);
            return Math.Max(0m, limit - held) - received;
        }

        // An answer as text, so that its lists compare by value.
        private static string Shown(AllocationPreviewDto answer) =>
            string.Join("|", answer.Lines.Select(line => $"{line with { Loans = null }} {Items(line)}"))
            + $"|{answer.Remainder}|{answer.Ask?.Priority} {answer.Ask?.Stage} {string.Join(";", answer.Ask?.Targets.Select(target => target.ToString()) ?? [])}|{answer.Preselected}";
    }
}
