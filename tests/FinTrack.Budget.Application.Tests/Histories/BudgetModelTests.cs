using CsCheck;
using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Loans;
using FinTrack.Budget.Application.Overview;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;
using Codes = FinTrack.Budget.Domain.BudgetErrorCodes;
using Contract = FinTrack.Budget.Contracts.V1.Buckets;
using AllocationMode = FinTrack.Budget.Contracts.V1.Allocations.AllocationMode;
using GetBudgetOverview = FinTrack.Budget.Contracts.V1.Overview.GetBudgetOverview;
using GetJournal = FinTrack.Budget.Contracts.V1.Journal.GetJournal;
using GetLoans = FinTrack.Budget.Contracts.V1.Loans.GetLoans;
using GetPlan = FinTrack.Budget.Contracts.V1.Plans.GetPlan;
using GetPlans = FinTrack.Budget.Contracts.V1.Plans.GetPlans;
using PreviewAllocation = FinTrack.Budget.Contracts.V1.Allocations.PreviewAllocation;
using PreviewAllocationLine = FinTrack.Budget.Contracts.V1.Allocations.PreviewAllocationLine;

namespace FinTrack.Budget.Application.Tests.Histories;

/// <summary>
/// The model test of plan 1a step 10: random sequences of every Budget command (buckets in three
/// currencies, opening balances, deposits, spends, adjustments up and down (plan 1b step 4), borrows and repayments (step 5), transfers
/// with and without fee and across currencies, contribution plans with versions and ends and deposits and transfers linked to them
/// (step 9), pauses, their changes and waivers (step 10), bulk pauses and their changes in one group (plan 2 step 10), bucket limits and deposits with a limit raise (step 11), repayment plans of
/// loans (step 12), allocations of new money and from a bucket with their raises (step 17), reversals, archiving,
/// unarchiving (plan 1b step 2), renaming, goals (plan 2 step 25), priorities and saved settings with their remainder policy (step 27;
/// neither changes a replayed figure), backdating,
/// and repeats of earlier commands) run through
/// the real handlers. After every command and at the end, invariants 1, 2, 4, 5, 6, 10, 11 and 13 must hold, and after every
/// accepted command no entry it wrote left a bucket above the limit of the entry's date (B12). At the
/// end, the read queries (step 12) must agree with the state: the overview's balances and totals, and the
/// journal read page by page; every plan's dues must equal an independent month-by-month sum, limit cap included; and every loan's
/// repayment plan (expected by now, behind) must equal an independent month walk, which also checks invariant 6 for repayment plans.
/// The plan reads of step 13 are checked the same way: the plan list (default, with ended plans, by bucket) and each plan's period table
/// against the accrual walk and an oldest-first spread of the credit; the overview's limit, due and shortfall figures; the attention
/// list, rebuilt from those walks, a limit walk day by day and the loans' expected figures, in its order; and the journal's plan filter.
/// Every allocation (step 17) is previewed first, so invariant 9 is checked on every answer (the same answer twice, the split summing
/// exactly to the payment, no line above its request, its loan's outstanding principal or its bucket's room); a request the preview
/// refuses is refused by the command with the same code (their rules are shared); and an accepted allocation's entries are checked
/// against its lines. Every previewed request is also previewed in the automatic mode (plan 2 step 28), with its lines fixed and without
/// lines, and the planned lines, the ask and the preselected remainder are worked out a second time from the journal; some allocations
/// confirm such a proposal. Accounts and their balances belong to the Accounts context (plan 2 step 17, C22; its own model test is
/// <c>AccountsModelTests</c>): no Budget command writes there, and the journal never shows an observation or names an account. The
/// month-end checkpoints (plan 2 step 6) are checked on every history: each equals a replay of the entries dated through its day plus
/// every reversal, and each plan's monthly contributions add up to its own. A few
/// fixed histories prove that the model can have every command accepted and refused.
/// </summary>
public partial class BudgetModelTests
{
    private static readonly Currency[] Currencies = [Currency.Pln, Currency.Eur, Currency.Usd];

    // The owner's accounts in the Accounts context (plan 2 step 20): fixed, stored without the write path, never changed by a Budget command.
    // Two active ones in each of two currencies, one in the third, and an archived one of Pln and of Usd.
    private static readonly IReadOnlyList<FinTrack.Accounts.Domain.Accounts.Account> HomeAccountPool =
    [
        StoredAccounts.Of(Guid.Parse("0190a1b2-0000-7000-8000-000000000001"), "Pln one", Currency.Pln),
        StoredAccounts.Of(Guid.Parse("0190a1b2-0000-7000-8000-000000000002"), "Pln two", Currency.Pln),
        StoredAccounts.Of(Guid.Parse("0190a1b2-0000-7000-8000-000000000003"), "Pln old", Currency.Pln, status: FinTrack.Accounts.Domain.Accounts.AccountStatus.Archived),
        StoredAccounts.Of(Guid.Parse("0190a1b2-0000-7000-8000-000000000004"), "Eur one", Currency.Eur),
        StoredAccounts.Of(Guid.Parse("0190a1b2-0000-7000-8000-000000000005"), "Eur two", Currency.Eur),
        StoredAccounts.Of(Guid.Parse("0190a1b2-0000-7000-8000-000000000006"), "Usd one", Currency.Usd),
        StoredAccounts.Of(Guid.Parse("0190a1b2-0000-7000-8000-000000000007"), "Usd old", Currency.Usd, status: FinTrack.Accounts.Domain.Accounts.AccountStatus.Archived),
    ];

    // The fake clock starts at 2026-01-15 09:30 UTC; the owner is in Warsaw.
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly YearMonth CurrentMonth = YearMonth.FromDate(Today);

    private enum Kind
    {
        CreateBucket,
        OpeningBalance,
        Deposit,
        Spend,
        Adjust,
        Borrow,
        Repay,
        Transfer,
        CreatePlan,
        ChangePlanAmount,
        SetPlanEnd,
        PausePlan,
        ChangePlanPause,
        PausePlans,
        ChangePlanPauses,
        WaiveShortfall,
        SetBucketLimit,
        RaiseLimitDeposit,
        SetRepaymentPlan,
        Allocate,
        AllocateLoans,
        Reverse,
        Archive,
        Unarchive,
        Rename,
        SetHomeAccounts,
        SetGoal,
        SetPriority,
        SaveSettings,
        Repeat,
    }

    /// <summary>
    /// One generated operation; its numbers are interpreted against the state when it runs. A negative
    /// <c>DaysBack</c> dates the entry tomorrow, which every entry type must reject.
    /// </summary>
    private sealed record Operation(Kind Kind, int A, int B, long Units, long OtherUnits, int DaysBack, int Fee, bool Unallocated, Guid IdSeed);

    // One plan's independent figures (plan 1b step 13): its state's standing (for the status and the effective end only), what it has due, in
    // shortfall and prepaid, and its period rows (month, accrued, settled, waived, state name).
    private sealed record PlanFigures(
        PlanStanding Standing,
        decimal DueNow,
        decimal Shortfall,
        decimal Prepaid,
        List<(YearMonth Month, decimal Accrued, decimal Settled, decimal Waived, string State)> Rows);

    // Every kind, with plans created and paused, pauses changed and shortfalls waived somewhat more often than the rest: those need a
    // plan (and a pause) made earlier in the same history, so they would rarely be accepted otherwise. Limits are set, and deposits
    // made (with and without a raise), more often too, so that deposits reach a limit and plans are capped in many histories. Loans
    // are borrowed, repaid and scheduled much more often, and buckets created and funded by opening balances more often, so that
    // lenders hold money and repayments and repayment plans of open loans are accepted in many histories (plan 1b step 12: before, about
    // 4 repayments per 300 histories were accepted). Plan amounts and ends are changed, plans paused (alone and together) and pauses
    // changed more often too: once plan 2 step 12 gave AllocateLoans weight 8 (so that lenders with several open loans are repaid
    // together in many histories), an accepted SetPlanEnd or ChangePlanPause(s) was missing from about 3 runs in 20 of the coverage
    // check, which counted random histories until it got the fixed ones below. Plan 2 step 27 doubled the weight of the bulk pauses,
    // after an accepted ChangePlanPauses was missing once. Priorities and settings need no more than their share of
    // all kinds: the histories that need them together with plans and loans are in BudgetModelTests.AutomaticAllocation.cs.
    private static readonly Gen<Kind> Kinds = Gen.Frequency(
        (20, Gen.Enum<Kind>()),
        (2, Gen.Const(Kind.CreatePlan)),
        (2, Gen.OneOf(Gen.Const(Kind.ChangePlanAmount), Gen.Const(Kind.SetPlanEnd))),
        (5, Gen.OneOf(Gen.Const(Kind.PausePlan), Gen.Const(Kind.ChangePlanPause))),
        (1, Gen.Const(Kind.WaiveShortfall)),
        (8, Gen.OneOf(Gen.Const(Kind.PausePlans), Gen.Const(Kind.ChangePlanPauses))),
        (3, Gen.OneOf(Gen.Const(Kind.SetBucketLimit), Gen.Const(Kind.RaiseLimitDeposit), Gen.Const(Kind.Deposit))),
        (4, Gen.OneOf(Gen.Const(Kind.CreateBucket), Gen.Const(Kind.OpeningBalance))),
        (10, Gen.OneOf(Gen.Const(Kind.Borrow), Gen.Const(Kind.Repay), Gen.Const(Kind.SetRepaymentPlan))),
        (4, Gen.Const(Kind.Allocate)),
        (8, Gen.Const(Kind.AllocateLoans)),
        (3, Gen.Const(Kind.SetHomeAccounts)),
        (4, Gen.Const(Kind.SetGoal)));

    private static readonly Gen<Operation> Operations = OperationsOf(Kinds);

    private static Gen<Operation> OperationsOf(Gen<Kind> kinds) =>
        Gen.Select(
            Gen.Select(kinds, Gen.Int[0, 50], Gen.Int[0, 50], Gen.Long[1, 30_000], Gen.Long[1, 30_000], Gen.Int[-1, 60], Gen.Int[0, 3], Gen.Bool,
                (kind, a, b, units, otherUnits, daysBack, fee, unallocated) => (kind, a, b, units, otherUnits, daysBack, fee, unallocated)),
            Gen.Guid,
            (parts, id) => new Operation(parts.kind, parts.a, parts.b, parts.units, parts.otherUnits, parts.daysBack, parts.fee, parts.unallocated, id));

    private static readonly Gen<Operation[]> Histories = Operations.Array[1, 50];

    // 700 histories: the 100 that CsCheck runs by default, and the 600 that the coverage check below ran before it got fixed histories.
    [Fact]
    public void EveryInvariantHolds_AfterAnyHistory() =>
        Histories.Sample(
            operations =>
            {
                var run = new ModelRun();
                foreach (var operation in operations)
                {
                    run.Execute(operation);
                }

                run.CheckInvariants();
            },
            iter: 700);

    // Fixed histories, not random ones: every kind is accepted, and every kind that can break a rule is refused with the code named here,
    // on every run and whatever CsCheck_Time says. A new kind needs a step of each sort. It proves that the model can send a command
    // that is accepted and one that is refused; the weights of Kinds decide how often the random histories do.
    [Fact]
    public void Histories_ExerciseEveryCommand_BothAcceptedAndRejected()
    {
        var accepted = new HashSet<Kind>();
        var rejected = new HashSet<Kind>();
        var confirmedProposal = false;

        foreach (var (name, steps) in FixedHistories)
        {
            var run = new ModelRun();
            foreach (var (index, step) in steps.Index())
            {
                var version = run.Version;
                var (kind, result) = run.Execute(step.Operation with { IdSeed = new Guid(index + 1, 0, 0, new byte[8]) });

                var because = $"{name}, step {index + 1} ({step.Operation.Kind})";
                kind.ShouldBe(step.Operation.Kind, because);
                result.Errors.Select(error => error.Message).ShouldBe(step.RefusedWith is { } code ? [code] : [], because);

                // An accepted step must write, or it would prove nothing (setting a value again succeeds too); a repeat never does.
                var writes = result.IsSuccess && step.Operation.Kind != Kind.Repeat;
                run.Version.ShouldBe(version + (writes ? 1 : 0), because);
                (result.IsSuccess ? accepted : rejected).Add(step.Operation.Kind);
            }

            run.CheckInvariants();
            confirmedProposal |= run.ConfirmedAProposal;
        }

        confirmedProposal.ShouldBeTrue("no fixed history confirms an automatic proposal");
        accepted.ShouldBe(Enum.GetValues<Kind>(), ignoreOrder: true);
        rejected.ShouldBe(Enum.GetValues<Kind>().Where(kind => kind != Kind.Repeat), ignoreOrder: true);
    }

    /// <summary>One operation of a fixed history, and the only error code it is refused with (null when it is accepted).</summary>
    private sealed record Step(Operation Operation, string? RefusedWith);

    private static Step Accepted(
        Kind kind, int a = 0, int b = 0, long units = 10_000, long otherUnits = 1, int daysBack = 0, int fee = 0, bool unallocated = false) =>
        new(new Operation(kind, a, b, units, otherUnits, daysBack, fee, unallocated, Guid.Empty), null);

    private static Step Refused(
        Kind kind, string code, int a = 0, int b = 0, long units = 10_000, long otherUnits = 1, int daysBack = 0, int fee = 0, bool unallocated = false) =>
        new(new Operation(kind, a, b, units, otherUnits, daysBack, fee, unallocated, Guid.Empty), code);

    // What the numbers mean for each kind is in ModelRun.Interpret; amounts are in cents. A bucket created with a = 3 is a savings bucket
    // in PLN, named after b.
    private static readonly (string Name, Step[] Steps)[] FixedHistories =
    [
        ("entries",
        [
            Accepted(Kind.CreateBucket, a: 3, b: 0),
            Refused(Kind.CreateBucket, Codes.BucketNameTaken, a: 3, b: 0),
            Accepted(Kind.CreateBucket, a: 3, b: 1),
            Accepted(Kind.OpeningBalance),
            Refused(Kind.OpeningBalance, Codes.BucketOpeningBalanceExists),
            Accepted(Kind.Deposit),
            Refused(Kind.Deposit, Codes.EntryDateInFuture, daysBack: -1),
            Accepted(Kind.Spend, units: 1_000),
            Refused(Kind.Spend, Codes.BucketInsufficientFunds, units: 30_000),
            Accepted(Kind.Adjust, units: 1_000),
            Refused(Kind.Adjust, Codes.BucketInsufficientFunds, b: 1, units: 30_000),
            Accepted(Kind.Transfer, b: 1, units: 1_000),
            Refused(Kind.Transfer, Codes.TransferSameBucket, b: 0, units: 1_000),
            // The sixth entry of the journal (a: 5), reversed twice.
            Accepted(Kind.Deposit, a: 1),
            Accepted(Kind.Reverse, a: 5),
            Refused(Kind.Reverse, Codes.EntryAlreadyReversed, a: 5),
            // The third accepted command: the opening balance.
            Accepted(Kind.Repeat, a: 2),
        ]),
        ("loans and allocations",
        [
            Accepted(Kind.CreateBucket, a: 3, b: 0),
            Accepted(Kind.Deposit),
            Refused(Kind.Borrow, Codes.BucketInsufficientFunds, units: 30_000, fee: 3, unallocated: true),
            Accepted(Kind.Borrow, units: 5_000),
            Accepted(Kind.SetRepaymentPlan, units: 1_000),
            Refused(Kind.SetRepaymentPlan, Codes.LoanNotFound, b: 1, units: 1_000, fee: 3),
            Accepted(Kind.Repay, units: 1_000),
            Refused(Kind.Repay, Codes.LoanRepaymentExceedsOutstanding, units: 30_000, fee: 2),
            Accepted(Kind.AllocateLoans, b: 1),
            // Paid from the lender itself; the preview refuses it, so no command is sent.
            Refused(Kind.AllocateLoans, Codes.RepaymentFromLender, b: 2, units: 1_000, fee: 3),
            Accepted(Kind.Allocate, units: 1_000, otherUnits: 4),
            // The payment is a cent above the sum of its lines.
            Refused(Kind.Allocate, Codes.AllocationSumMismatch, otherUnits: 4, fee: 3),
            // Proposed automatically (otherUnits: 1) and confirmed: the lender now has a priority, and 40.00 of its loan is repaid.
            Accepted(Kind.SetPriority),
            Accepted(Kind.Allocate, units: 4_000, otherUnits: 1),
        ]),
        ("plans",
        [
            Accepted(Kind.CreateBucket, a: 3, b: 0),
            // From September 2025 (b: 0), so four past months are unpaid.
            Accepted(Kind.CreatePlan, b: 0, units: 1_000),
            Refused(Kind.CreatePlan, Codes.BucketCurrencyMismatch, b: 0, fee: 2),
            // From this month (b: 2); from two months ago (b: 0) it would change what was due.
            Accepted(Kind.ChangePlanAmount, b: 2, units: 2_000),
            Refused(Kind.ChangePlanAmount, Codes.PlanPastPeriodChanged, b: 0, units: 2_000),
            Accepted(Kind.WaiveShortfall, units: 500),
            Refused(Kind.WaiveShortfall, Codes.PlanWaiverExceedsShortfall, units: 30_000, fee: 2),
            // Before the pauses: the model gives an end to an active plan, not to a paused one. It ends in the third month from now (b: 5).
            Accepted(Kind.SetPlanEnd, b: 5),
            Refused(Kind.SetPlanEnd, Codes.PlanPastPeriodChanged, b: 0),
            // This month only (b: 2), then the same again; the pause is then made a month longer (b: 2).
            Accepted(Kind.PausePlan, b: 2),
            Refused(Kind.PausePlan, Codes.PlanPauseOverlaps, b: 2),
            Accepted(Kind.ChangePlanPause, b: 2),
            Refused(Kind.ChangePlanPause, Codes.PlanPastPeriodChanged, b: 0, fee: 2),
            // The third month from now (b: 5), clear of the first pause; the first pause then ends this month again (b: 1).
            Accepted(Kind.PausePlans, b: 5),
            Refused(Kind.PausePlans, Codes.PlanPauseOverlaps, b: 5),
            Accepted(Kind.ChangePlanPauses, b: 1),
            Refused(Kind.ChangePlanPauses, Codes.PlanNotFound, fee: 3),
        ]),
        ("buckets and settings",
        [
            Accepted(Kind.CreateBucket, a: 3, b: 0),
            Accepted(Kind.CreateBucket, a: 3, b: 1),
            Refused(Kind.SetGoal, Codes.GoalLimitRequired, b: 5),
            Accepted(Kind.SetBucketLimit, units: 5_000),
            Refused(Kind.SetBucketLimit, Codes.BucketCurrencyMismatch, units: 5_000, fee: 2),
            Accepted(Kind.SetGoal, b: 5),
            Accepted(Kind.RaiseLimitDeposit),
            // Raised to a cent less than the bucket would hold.
            Refused(Kind.RaiseLimitDeposit, Codes.BucketLimitExceeded, fee: 2),
            Accepted(Kind.SetHomeAccounts, b: 1),
            Refused(Kind.SetHomeAccounts, Codes.AccountNotFound, b: 1, fee: 3),
            Accepted(Kind.Rename, b: 2),
            Refused(Kind.Rename, Codes.BucketNameTaken, b: 1),
            Refused(Kind.Archive, Codes.BucketNotEmpty),
            // The newest bucket, which is empty; its name is taken while it is archived, then given back.
            Accepted(Kind.Archive, unallocated: true),
            Accepted(Kind.SetPriority),
            Refused(Kind.SetPriority, Codes.BucketArchived, a: 1, fee: 2),
            Accepted(Kind.Rename, b: 1),
            Refused(Kind.Unarchive, Codes.BucketNameTaken, unallocated: true),
            Accepted(Kind.Rename, b: 0),
            Accepted(Kind.Unarchive, unallocated: true),
            Accepted(Kind.SaveSettings, b: 1),
            Refused(Kind.SaveSettings, Codes.SettingsTimeZoneUnknown, fee: 3),
        ]),
    ];

    /// <summary>One owner's history, run through the real handlers against <see cref="InMemoryBudget"/>.</summary>
    private sealed partial class ModelRun
    {
        private readonly InMemoryBudget budget = new();
        private readonly FakeClock clock = new();
        private readonly FakeOwnerContext owner = new();
        private readonly List<object> succeeded = [];

        public long Version => budget.Version;

        public ModelRun()
        {
            foreach (var account in HomeAccountPool)
            {
                budget.Accounts.Store(account);
            }

            var saved = Send(new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL"));
            saved.IsSuccess.ShouldBeTrue();
        }

        // The kind is null when nothing was sent (a LoansOfBucket preview that left nothing to confirm), so it counts nowhere.
        public (Kind? Kind, Result Result) Execute(Operation operation)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            var command = Interpret(operation);
            if (command is NothingToConfirm)
            {
                return (null, Result.Ok());
            }

            // Only the very command object taken from the history is a repeat (commands are records, so an
            // equal new command, for example the same rename after another one, is not); with nothing to
            // repeat, the model creates a bucket instead.
            var isRepeat = operation.Kind == Kind.Repeat && succeeded.Exists(earlier => ReferenceEquals(earlier, command));

            var version = budget.Version;
            var entries = budget.Journal.Count;
            var buckets = budget.Buckets.ToList();
            var journalBefore = budget.Journal.ToList();
            var policyBefore = StoredPolicy();

            // Invariant 9 and the rules the preview and the command share (B16): the preview of the very request, before it is sent.
            var preview = !isRepeat && command is AllocatePayment previewed ? Preview(previewed) : null;

            var result = Send(command);
            if (preview is { IsFailed: true } && command is AllocatePayment refused)
            {
                CheckSameRefusal(refused, preview, result);
            }

            if (!isRepeat && command is AllocatePayment proposed && confirmedAsProposed.Contains(proposed.GroupId))
            {
                result.Errors.Select(error => error.Message).ShouldBeEmpty("an allocation confirmed as proposed was refused");
            }

            if (isRepeat)
            {
                // Invariant 13: a repeated command never writes. It succeeds, except a bucket's creation
                // repeated after the bucket was renamed: its values differ now, so it is bucket.id_reused (step 5).
                budget.Version.ShouldBe(version, "a repeat wrote something");
                if (command is CreateBucket create && buckets.Single(bucket => bucket.Id == create.Id).Name != create.Name)
                {
                    result.Errors.ShouldHaveSingleItem().Message.ShouldBe(Domain.BudgetErrorCodes.BucketIdReused);
                }
                else
                {
                    result.IsSuccess.ShouldBeTrue($"a repeat of {command.GetType().Name} failed: {string.Join(", ", result.Errors.Select(error => error.Message))}");
                }
            }
            else if (result.IsFailed)
            {
                // A rejected command writes nothing.
                budget.Version.ShouldBe(version);
                budget.Journal.Count.ShouldBe(entries);
                budget.Buckets.ShouldBe(buckets);
            }
            else
            {
                succeeded.Add(command);
                var written = budget.Journal.Skip(entries).ToList();
                CheckPastMonthsUnchanged(command, journalBefore, written);
                CheckWithinLimits(written);
                if (command is AllocatePayment allocation)
                {
                    CheckAllocationWritten(allocation, journalBefore, written);
                }

                if (command is SetBucketHomeAccounts homeAccounts)
                {
                    CheckHomeAccounts(homeAccounts, buckets, version);
                }

                if (command is SetBucketGoal goal)
                {
                    CheckGoalSet(goal, buckets, version);
                }

                if (command is SetBucketPriority priority)
                {
                    CheckPrioritySet(priority, buckets, journalBefore, version);
                }

                if (command is SaveOwnerSettings save)
                {
                    CheckSettingsSaved(save, buckets, entries, version, policyBefore);
                }
            }

            return (operation.Kind, result);
        }

        // Fee 0 and 1 name active accounts of the bucket's currency (accepted when the bucket may have them), Fee 2 any account of the pool
        // (archived and other currencies), Fee 3 adds an account the owner does not have; B picks how many (0 clears the set, 4 names one
        // twice when the currency has only 3 candidates), and the flag adds the first account again.
        private static SetBucketHomeAccounts HomeAccountsCommand(Operation operation, IReadOnlyList<Bucket> all)
        {
            if (all.Count == 0)
            {
                return new SetBucketHomeAccounts(Guid.CreateVersion7(), []);
            }

            var bucket = all[operation.A % all.Count];
            var candidates = HomeAccountPool
                .Where(account => operation.Fee == 2 || (account.Currency == bucket.Currency && account.Status == FinTrack.Accounts.Domain.Accounts.AccountStatus.Active))
                .ToList();
            var ids = candidates.Count == 0
                ? []
                : Enumerable.Range(0, operation.B % 4).Select(index => candidates[(operation.B / 4 + index) % candidates.Count].Id).Distinct().ToList();
            if (operation.Fee == 3)
            {
                ids.Add(Guid.CreateVersion7());
            }

            if (operation.Unallocated && ids.Count > 0)
            {
                ids.Add(ids[0]);
            }

            return new SetBucketHomeAccounts(bucket.Id, ids);
        }

        // Usually (Fee 0 to 2) an active bucket, one with a limit today when there is one; otherwise any bucket or an unknown one. The
        // month lies from two before the current one to 37 after it, and every fourth command clears the goal.
        private SetBucketGoal GoalCommand(Operation operation, List<Bucket> active, IReadOnlyList<Bucket> all)
        {
            var state = BudgetState.Replay(all, budget.Journal, Today);
            var limited = active.Where(bucket => state.LimitOn(bucket.BucketId, Today) is not null).ToList();
            var bucket = operation.Fee < 3 && limited.Count > 0 ? limited[operation.A % limited.Count]
                : all.Count == 0 ? null
                : all[operation.A % all.Count];
            YearMonth? target = operation.OtherUnits % 4 == 0 ? null : CurrentMonth.AddMonths((operation.B % 40) - 2);
            return new SetBucketGoal(bucket?.Id ?? Guid.CreateVersion7(), target);
        }

        // Checked without the handler's code: an accepted command left the bucket active with exactly the month named; a month set is not
        // before the current one and the bucket has a limit today; and a month that did not change wrote nothing.
        private void CheckGoalSet(SetBucketGoal command, List<Bucket> bucketsBefore, long versionBefore)
        {
            var bucket = budget.Buckets.Single(candidate => candidate.Id == command.Id);
            bucket.Status.ShouldBe(BucketStatus.Active);
            bucket.TargetMonth.ShouldBe(command.TargetMonth);
            if (command.TargetMonth is { } target)
            {
                (target >= CurrentMonth).ShouldBeTrue("a goal in the past was accepted");
                BudgetState.Replay(budget.Buckets, budget.Journal, Today).LimitOn(bucket.BucketId, Today).ShouldNotBeNull();
            }

            var changed = bucketsBefore.Single(candidate => candidate.Id == command.Id).TargetMonth != command.TargetMonth;
            budget.Version.ShouldBe(changed ? versionBefore + 1 : versionBefore);
        }

        // Usually an active bucket, otherwise any bucket (archived ones are refused) or an unknown one. A few values, so that the same one
        // is set again often, the bounds among them; every fifth command clears it. The validator's refusals have their own tests.
        private static SetBucketPriority PriorityCommand(Operation operation, List<Bucket> active, IReadOnlyList<Bucket> all)
        {
            var bucket = operation.Fee < 2 && active.Count > 0 ? active[operation.A % active.Count]
                : operation.Fee == 3 || all.Count == 0 ? null
                : all[operation.A % all.Count];
            int? priority = operation.OtherUnits % 5 == 0 ? null : (operation.B % 3) switch { 0 => 1, 1 => 2, _ => 99 };
            return new SetBucketPriority(bucket?.Id ?? Guid.CreateVersion7(), priority);
        }

        // An accepted command left the bucket active with the priority named, no new entry and every balance as before; the same value wrote nothing.
        private void CheckPrioritySet(SetBucketPriority command, List<Bucket> bucketsBefore, List<JournalEntry> journalBefore, long versionBefore)
        {
            var bucket = budget.Buckets.Single(candidate => candidate.Id == command.Id);
            bucket.Status.ShouldBe(BucketStatus.Active);
            bucket.Priority.ShouldBe(command.Priority);
            budget.Journal.Count.ShouldBe(journalBefore.Count);

            var before = BudgetState.Replay(bucketsBefore, journalBefore, Today);
            var after = BudgetState.Replay(budget.Buckets, budget.Journal, Today);
            foreach (var each in bucketsBefore)
            {
                after.BalanceOf(each.BucketId).ShouldBe(before.BalanceOf(each.BucketId));
            }

            var changed = bucketsBefore.Single(candidate => candidate.Id == command.Id).Priority != command.Priority;
            budget.Version.ShouldBe(changed ? versionBefore + 1 : versionBefore);
        }

        private Domain.Settings.RemainderPolicy? StoredPolicy() =>
            budget.GetSettingsAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult()?.RemainderPolicy;

        // Saving settings writes only the settings: a version step exactly when the policy (the only accepted value that varies) changed.
        private void CheckSettingsSaved(SaveOwnerSettings command, List<Bucket> bucketsBefore, int entriesBefore, long versionBefore, Domain.Settings.RemainderPolicy? policyBefore)
        {
            var saved = StoredPolicy();
            saved.ToString().ShouldBe(command.RemainderPolicy.ToString());
            budget.Buckets.ShouldBe(bucketsBefore);
            budget.Journal.Count.ShouldBe(entriesBefore);
            budget.Version.ShouldBe(saved == policyBefore ? versionBefore : versionBefore + 1);
        }

        // Every goal the overview shows, against figures worked out without BudgetState.GoalOf: the missing amount over the months left,
        // rounded up, and a forecast that is the current month exactly when what is held and due reaches the limit, never earlier.
        // The bucket list shows the same goals.
        private void CheckGoals(BudgetState state, List<Bucket> bucketList, Contracts.V1.Overview.BudgetOverviewDto overview)
        {
            var listed = new GetBucketsHandler(new BudgetStateLoader(budget, budget), clock)
                .Handle(new Contract.GetBuckets(IncludeArchived: true), TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult().Value;
            listed.Where(bucket => bucket.Goal is not null).Select(bucket => bucket.Id)
                .ShouldBe(bucketList.Where(bucket => bucket.TargetMonth is not null).Select(bucket => bucket.Id), ignoreOrder: true);

            foreach (var summary in overview.Buckets)
            {
                var bucket = bucketList.Single(candidate => candidate.Id == summary.Id);
                summary.Goal.ShouldBe(listed.Single(candidate => candidate.Id == summary.Id).Goal);
                (summary.Goal is not null).ShouldBe(bucket.TargetMonth is not null);
                if (summary.Goal is not { } goal)
                {
                    continue;
                }

                goal.TargetMonth.ShouldBe(bucket.TargetMonth!.Value);
                var held = state.BalanceOf(bucket.BucketId).NetContributed.Amount;
                var limit = state.LimitOn(bucket.BucketId, Today)?.Amount;
                decimal? required = limit is not { } wanted ? null
                    : held >= wanted ? 0m
                    : goal.TargetMonth < CurrentMonth ? null
                    : decimal.Round((wanted - held) / (YearMonth.MonthsBetween(CurrentMonth, goal.TargetMonth) + 1), 2, MidpointRounding.ToPositiveInfinity);
                (goal.RequiredMonthly?.Amount).ShouldBe(required);

                if (limit is not { } goalAmount)
                {
                    goal.ForecastMonth.ShouldBeNull();
                    continue;
                }

                var due = state.Plans.Where(plan => plan.BucketId == bucket.BucketId).Sum(plan => state.StandingOf(plan).DueNow.Amount);
                (goal.ForecastMonth == CurrentMonth).ShouldBe(held + due >= goalAmount);
                (goal.ForecastMonth < CurrentMonth).ShouldBeFalse();
            }
        }

        // Checked without the handler's code: an accepted command left the bucket active and savings, with exactly the distinct accounts
        // named, each active and of the bucket's currency, in ascending order; and a set that did not change wrote nothing.
        private void CheckHomeAccounts(SetBucketHomeAccounts command, List<Bucket> bucketsBefore, long versionBefore)
        {
            var bucket = budget.Buckets.Single(candidate => candidate.Id == command.Id);
            bucket.Status.ShouldBe(BucketStatus.Active);
            bucket.Kind.ShouldBe(BucketKind.Savings);
            bucket.HomeAccountIds.ShouldBe([.. command.AccountIds.Distinct().Order()]);
            command.AccountIds.Count.ShouldBeLessThanOrEqualTo(10);
            command.AccountIds.Distinct().Count().ShouldBe(command.AccountIds.Count);
            foreach (var accountId in command.AccountIds)
            {
                var account = HomeAccountPool.Single(candidate => candidate.Id == accountId);
                account.Currency.ShouldBe(bucket.Currency);
                account.Status.ShouldBe(FinTrack.Accounts.Domain.Accounts.AccountStatus.Active);
            }

            var before = bucketsBefore.Single(candidate => candidate.Id == command.Id);
            budget.Version.ShouldBe(before.HomeAccountIds.SequenceEqual(bucket.HomeAccountIds) ? versionBefore : versionBefore + 1);
        }

        // Invariant 6, checked independently: an accepted plan, limit or repayment-plan command, a deposit with a raise, or the reversal
        // of a definition entry, leaves what every plan that existed before accrued, and what every repayment plan that existed before
        // expected repaid, in each month before the current one unchanged. Money entries are not held to it (B8): the command's own
        // money entries (a raise's deposit) are part of the baseline.
        private void CheckPastMonthsUnchanged(object command, List<JournalEntry> journalBefore, List<JournalEntry> written)
        {
            var isDefinitionChange = command is CreatePlan or ChangePlanAmount or SetPlanEnd or PausePlan or ChangePlanPause or PausePlans or ChangePlanPauses or WaiveShortfall or SetBucketLimit or SetRepaymentPlan
                || command is AddDeposit { RaiseLimit: not null }
                || (command is AllocatePayment allocation && allocation.Lines.Any(line => line.RaiseLimit is not null))
                || (command is ReverseEntry reverse && journalBefore.Exists(entry => entry.Id == reverse.ReversedEntryId && entry is IDefinitionEntry));
            if (!isDefinitionChange)
            {
                return;
            }

            List<JournalEntry> baseline = [.. journalBefore, .. written.Where(entry => entry is not IDefinitionEntry and not Reversal)];
            var before = Accruals(baseline, CurrentMonth.Previous());
            var after = Accruals([.. budget.Journal], CurrentMonth.Previous());
            var plansBefore = before.Keys.Select(key => key.Plan).ToHashSet();
            foreach (var key in before.Keys.Union(after.Keys).Where(key => plansBefore.Contains(key.Plan)))
            {
                after.GetValueOrDefault(key).ShouldBe(before.GetValueOrDefault(key), $"plan {key.Plan} changed in {key.Month}");
            }

            // Repayment plans (B13): what each loan that had a schedule before expected by every month before the current one.
            var expectedBefore = ExpectedRepaid(baseline, CurrentMonth.Previous());
            var expectedAfter = ExpectedRepaid([.. budget.Journal], CurrentMonth.Previous());
            var scheduledBefore = Schedules(baseline).Keys.ToHashSet();
            foreach (var key in expectedBefore.Keys.Union(expectedAfter.Keys).Where(key => scheduledBefore.Contains(key.Loan)))
            {
                expectedAfter.GetValueOrDefault(key).ShouldBe(expectedBefore.GetValueOrDefault(key), $"the repayment plan of loan {key.Loan} changed in {key.Month}");
            }
        }

        // The effective repayment-plan versions of each effective loan, in replay order, rebuilt without BudgetState.
        private static Dictionary<Guid, List<(YearMonth From, decimal Amount)>> Schedules(List<JournalEntry> journal)
        {
            var reversed = BudgetState.ReversedEntryIds(journal);
            var effective = ReplayOrder.Sort(journal.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id)));
            var loans = effective.OfType<Borrow>().Select(borrow => borrow.Id).ToHashSet();
            return effective.OfType<RepaymentPlanChanged>()
                .Where(version => loans.Contains(version.LoanId.Value))
                .GroupBy(version => version.LoanId.Value)
                .ToDictionary(group => group.Key, group => group.Select(version => (version.From, version.Amount.Amount)).ToList());
        }

        // What each scheduled loan's plan expects repaid by each month from its start through "last" (B13), walked month by month:
        // the amount of the version with the latest "from" at or before the month (the later on a tie), summed, never above the principal.
        private static Dictionary<(Guid Loan, YearMonth Month), decimal> ExpectedRepaid(List<JournalEntry> journal, YearMonth last)
        {
            var principals = journal.OfType<Borrow>().ToDictionary(borrow => borrow.Id, borrow => borrow.Principal.Amount);
            var expected = new Dictionary<(Guid, YearMonth), decimal>();
            foreach (var (loan, versions) in Schedules(journal))
            {
                var sum = 0m;
                for (var month = versions.Min(version => version.From); month <= last; month = month.Next())
                {
                    sum += MonthlyRepayment(versions, month);
                    expected[(loan, month)] = Math.Min(principals[loan], sum);
                }
            }

            return expected;
        }

        // The amount of the version with the latest "from" at or before the month, the later in the list on a tie; zero before all.
        private static decimal MonthlyRepayment(List<(YearMonth From, decimal Amount)> versions, YearMonth month)
        {
            var amount = 0m;
            YearMonth? inForce = null;
            foreach (var (from, value) in versions)
            {
                if (from <= month && (inForce is null || from >= inForce))
                {
                    inForce = from;
                    amount = value;
                }
            }

            return amount;
        }

        // B12, checked independently: every deposit, transfer in or borrow into a bucket that the command wrote leaves the bucket's
        // NetContributed, right after it in replay order, at most at the limit in force at its date (the latest limit change dated on or
        // before it, the later of one day).
        private void CheckWithinLimits(List<JournalEntry> written)
        {
            var journal = budget.Journal.ToList();
            var reversed = BudgetState.ReversedEntryIds(journal);
            var effective = ReplayOrder.Sort(journal.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id))).ToList();
            var ids = written.Select(entry => entry.Id).ToHashSet();
            var net = new Dictionary<BucketId, decimal>();
            foreach (var entry in effective)
            {
                foreach (var (bucketId, change) in NetChanges(entry))
                {
                    net[bucketId] = net.GetValueOrDefault(bucketId) + change;
                }

                BucketId? received = entry switch
                {
                    Deposit deposit => deposit.BucketId,
                    Transfer transfer => transfer.ToBucketId,
                    Borrow borrow => borrow.ToBucketId,
                    _ => null,
                };
                if (ids.Contains(entry.Id) && received is { } bucket && LimitOn(effective, bucket, entry.OccurredOn) is { } limit)
                {
                    net[bucket].ShouldBeLessThanOrEqualTo(limit, $"{entry.GetType().Name} {entry.Id} left its bucket above the limit of {entry.OccurredOn}");
                }
            }
        }

        // The limit of a bucket in force on a day, from the effective entries in replay order, or null.
        private static decimal? LimitOn(IReadOnlyList<JournalEntry> effective, BucketId bucketId, DateOnly day) =>
            effective.OfType<LimitChanged>().LastOrDefault(changed => changed.BucketId == bucketId && changed.OccurredOn <= day) is { } found
                ? found.Limit?.Amount
                : null;

        // A month's room under the limit (B12): the limit on its first day minus NetContributed after every entry dated before it,
        // never below zero; null without a limit.
        private static decimal? Room(IReadOnlyList<JournalEntry> effective, BucketId bucketId, YearMonth month)
        {
            if (LimitOn(effective, bucketId, month.FirstDay) is not { } limit)
            {
                return null;
            }

            var held = effective.Where(entry => entry.OccurredOn < month.FirstDay)
                .SelectMany(NetChanges)
                .Where(change => change.Bucket == bucketId)
                .Sum(change => change.Change);
            return Math.Max(0m, limit - held);
        }

        // What each effective plan accrues in each month through "last", rebuilt from the entries without BudgetState: versions
        // and ends in replay order, the version with the latest "from" at or before the month (later on a tie); then the limit cap,
        // the month's room shared by the bucket's plans in the order they were created, each earlier plan taking its uncapped amount.
        private static Dictionary<(Guid Plan, YearMonth Month), decimal> Accruals(List<JournalEntry> journal, YearMonth last)
        {
            var reversed = BudgetState.ReversedEntryIds(journal);
            var effective = ReplayOrder.Sort(journal.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id)));
            var uncapped = Uncapped(effective, last);
            var plans = effective.OfType<PlanCreated>().ToList();
            var accruals = new Dictionary<(Guid, YearMonth), decimal>();
            foreach (var ((plan, month), amount) in uncapped)
            {
                var created = plans.Single(candidate => candidate.Id == plan);
                var room = amount == 0m ? null : Room(effective, created.BucketId, month);
                var earlier = plans.TakeWhile(candidate => candidate.Id != plan).Where(candidate => candidate.BucketId == created.BucketId)
                    .Sum(candidate => uncapped.GetValueOrDefault((candidate.Id, month)));
                accruals[(plan, month)] = room is { } free ? Math.Min(amount, Math.Max(0m, free - earlier)) : amount;
            }

            return accruals;
        }

        // What each effective plan accrues in each month through "last" before the limit cap.
        private static Dictionary<(Guid Plan, YearMonth Month), decimal> Uncapped(IReadOnlyList<JournalEntry> effective, YearMonth last)
        {
            var accruals = new Dictionary<(Guid, YearMonth), decimal>();
            foreach (var created in effective.OfType<PlanCreated>())
            {
                var versions = new List<(YearMonth From, decimal Amount)> { (created.ValidFrom, created.Amount.Amount) };
                var validTo = created.ValidTo;
                var pauses = new Dictionary<Guid, (YearMonth From, YearMonth? To, Domain.Plans.PauseMode Mode)>();
                foreach (var paused in effective.OfType<PlanPaused>().Where(paused => paused.PlanId == created.PlanId))
                {
                    pauses[paused.Id] = (paused.From, paused.To, paused.Mode);
                }

                foreach (var entry in effective)
                {
                    if (entry is PlanAmountChanged changed && changed.PlanId == created.PlanId)
                    {
                        versions.Add((changed.From, changed.Amount.Amount));
                    }
                    else if (entry is PlanEndChanged ended && ended.PlanId == created.PlanId)
                    {
                        validTo = ended.ValidTo;
                    }
                    else if (entry is PlanPauseChanged pauseChanged && pauses.ContainsKey(pauseChanged.PauseId.Value))
                    {
                        pauses[pauseChanged.PauseId.Value] = (pauseChanged.From, pauseChanged.To, pauseChanged.Mode);
                    }
                }

                // Walk the months: a paused month accrues nothing; with an end, the plan has as many months as it defines, a
                // skip-paused month uses one up and a shift-paused month none (an open shift pause never ends).
                var left = validTo is { } definedEnd ? YearMonth.MonthsBetween(created.ValidFrom, definedEnd) + 1 : int.MaxValue;
                for (var month = created.ValidFrom; month <= last; month = month.Next())
                {
                    var pause = pauses.Values.Where(candidate => month >= candidate.From && !(month > candidate.To)).Select(candidate => (Domain.Plans.PauseMode?)candidate.Mode).FirstOrDefault();
                    var accrues = left > 0 && pause is null;
                    if (left > 0 && pause != Domain.Plans.PauseMode.Shift && validTo is not null)
                    {
                        left--;
                    }

                    if (!accrues)
                    {
                        accruals[(created.Id, month)] = 0m;
                        continue;
                    }

                    decimal amount = 0m;
                    YearMonth? inForce = null;
                    foreach (var (from, value) in versions)
                    {
                        if (from <= month && (inForce is null || from >= inForce))
                        {
                            inForce = from;
                            amount = value;
                        }
                    }

                    accruals[(created.Id, month)] = amount;
                }
            }

            return accruals;
        }

        public void CheckInvariants()
        {
            var bucketList = budget.Buckets.ToList();
            var journal = budget.Journal.ToList();
            var state = BudgetState.Replay(bucketList, journal, Today);

            var reversed = BudgetState.ReversedEntryIds(journal);
            var effective = journal.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id)).ToList();

            // Invariants 1 and 4, checked independently: running sums of Available per bucket and of the outstanding
            // principal per loan over the effective journal in replay order.
            var sums = bucketList.ToDictionary(bucket => bucket.BucketId, _ => 0m);
            var outstanding = new Dictionary<Guid, decimal>();
            var borrows = journal.OfType<Borrow>().ToDictionary(borrow => borrow.Id);
            foreach (var entry in ReplayOrder.Sort(effective))
            {
                foreach (var (bucketId, change) in Changes(entry, borrows))
                {
                    sums[bucketId] += change;
                }

                bucketList.Where(bucket => bucket.Kind == BucketKind.Savings)
                    .ShouldAllBe(bucket => sums[bucket.BucketId] >= 0m, "a savings bucket went below zero");

                if (entry is Borrow borrow)
                {
                    outstanding[borrow.Id] = borrow.Principal.Amount;
                }
                else if (entry is Repayment repayment)
                {
                    outstanding.ShouldContainKey(repayment.LoanId.Value, "a repayment came before its borrow");
                    outstanding[repayment.LoanId.Value] -= repayment.Amount.Amount;
                    outstanding[repayment.LoanId.Value].ShouldBeGreaterThanOrEqualTo(0m, "a repayment exceeded the outstanding principal");
                }
            }

            state.FirstOverRepayment.ShouldBeNull();
            state.Loans.Select(loan => (loan.LoanId.Value, loan.Outstanding.Amount)).ShouldBe(outstanding.Select(pair => (pair.Key, pair.Value)), ignoreOrder: true);
            bucketList.ShouldAllBe(bucket => state.BalanceOf(bucket.BucketId).OutstandingPrincipal.Amount
                == state.Loans.Where(loan => loan.LenderBucketId == bucket.BucketId).Sum(loan => loan.Outstanding.Amount));

            // Invariant 5, checked independently: income is the effective deposits only (adjustments, opening balances and
            // transfers never count), and adjustments are tracked apart by direction.
            foreach (var bucket in bucketList)
            {
                var balance = state.BalanceOf(bucket.BucketId);
                balance.Deposited.Amount.ShouldBe(effective.OfType<Deposit>().Where(deposit => deposit.BucketId == bucket.BucketId).Sum(deposit => deposit.Amount.Amount));
                balance.AdjustedIn.Amount.ShouldBe(effective.OfType<Adjustment>()
                    .Where(adjustment => adjustment.BucketId == bucket.BucketId && adjustment.Direction == AdjustmentDirection.Increase).Sum(adjustment => adjustment.Amount.Amount));
                balance.AdjustedOut.Amount.ShouldBe(effective.OfType<Adjustment>()
                    .Where(adjustment => adjustment.BucketId == bucket.BucketId && adjustment.Direction == AdjustmentDirection.Decrease).Sum(adjustment => adjustment.Amount.Amount));
            }

            // Invariant 2.
            state.Balances.ShouldAllBe(balance => balance.Available == balance.NetContributed - balance.OutstandingPrincipal);
            state.FirstOverdraft.ShouldBeNull();

            // Invariant 10: the replay equals the step-by-step build and does not depend on the stored order.
            var stepByStep = ReplayOrder.Sort(effective).Aggregate(BudgetState.Replay(bucketList, [], Today), (current, entry) => current.Apply(entry));
            state.Balances.ShouldBe(stepByStep.Balances);
            BudgetState.Replay(bucketList, Enumerable.Reverse(journal), Today).Balances.ShouldBe(state.Balances);

            // Invariant 11: per-currency totals equal the independent sums; no currency is added to another.
            foreach (var bucket in bucketList)
            {
                state.BalanceOf(bucket.BucketId).Available.Amount.ShouldBe(sums[bucket.BucketId]);
                state.BalanceOf(bucket.BucketId).Available.Currency.ShouldBe(bucket.Currency);
            }

            // Archived buckets are empty, and nothing references a bucket that does not exist.
            bucketList.Where(bucket => bucket.Status == BucketStatus.Archived)
                .ShouldAllBe(bucket => sums[bucket.BucketId] == 0m);

            // Invariant 8 for plans: an archived bucket has no active plan.
            bucketList.Where(bucket => bucket.Status == BucketStatus.Archived)
                .ShouldAllBe(bucket => !state.Plans.Any(plan => plan.BucketId == bucket.BucketId && state.StandingOf(plan).IsActive));

            CheckPlans(state, effective);
            CheckOverview(state, bucketList);
            CheckLoans(state, journal);
            CheckPlanReads(state, bucketList, journal, effective);
            CheckNoAccounts();
            CheckMonthEnds(bucketList, journal, effective);
            CheckJournalPages(journal);
        }

        // Month-end checkpoints (plan 2 C6, step 6), from the month of the first entry (or today's) through today's: each equals one
        // Replay of the entries dated through its day plus every reversal (compared by every observable view, StateView), the last one
        // equals the state for today, and per plan the monthly contributions, checked against sums filtered from the effective journal,
        // add up to the plan's, and the current month carries out the plan's due amount.
        private static void CheckMonthEnds(List<Bucket> bucketList, List<JournalEntry> journal, List<JournalEntry> effective)
        {
            var first = journal.Count == 0 ? CurrentMonth : YearMonth.FromDate(journal.Min(entry => entry.OccurredOn));
            var ends = BudgetState.ReplayMonthEnds(bucketList, Enumerable.Reverse(journal), Today, first, CurrentMonth);

            ends.Select(end => end.Month).ShouldBe(Enumerable.Range(0, YearMonth.MonthsBetween(first, CurrentMonth) + 1).Select(first.AddMonths));
            foreach (var end in ends)
            {
                var expected = BudgetState.Replay(bucketList, journal.Where(entry => entry is Reversal || entry.OccurredOn <= end.Day), end.Day);
                StateView.Describe(end.State, bucketList).ShouldBe(StateView.Describe(expected, bucketList), $"month end {end.Month}");
            }

            var last = ends[^1].State;
            StateView.Describe(last, bucketList).ShouldBe(StateView.Describe(BudgetState.Replay(bucketList, journal, Today), bucketList));
            foreach (var plan in last.Plans)
            {
                var rows = ends.Select(end => PlanSchedule.StandingAt(plan, end.Month)).ToList();
                rows.Sum(row => row.Contributed.Amount).ShouldBe(plan.Contributed.Amount);
                foreach (var row in rows)
                {
                    row.Contributed.Amount.ShouldBe(
                        effective.OfType<Deposit>().Where(deposit => deposit.PlanId == plan.PlanId && YearMonth.FromDate(deposit.OccurredOn) == row.Month).Sum(deposit => deposit.Amount.Amount)
                        + effective.OfType<Transfer>().Where(transfer => transfer.PlanId == plan.PlanId && YearMonth.FromDate(transfer.OccurredOn) == row.Month).Sum(transfer => transfer.ToAmount.Amount),
                        $"plan {plan.PlanId} in {row.Month}");
                }

                rows[^1].ShortfallCarriedOut.ShouldBe(last.StandingOf(plan).DueNow);
            }
        }

        // Accounts are the Accounts context's (plan 2 C22): no Budget command writes to its ledger (a commit to another ledger throws in
        // InMemoryBudget and AccountsSide; the journal pages below never show an observation or name an account).
        private void CheckNoAccounts()
        {
            budget.Accounts.Version.ShouldBe(0);
            budget.Accounts.Journal.ShouldBeEmpty();
            budget.Accounts.Accounts.ShouldBe(HomeAccountPool);
        }

        // Every plan's dues, checked independently: accrued through the current month (or its end) month by month, credit the
        // effective linked deposits and transfers in, DueNow, Shortfall and Prepaid from them (B7).
        private static void CheckPlans(BudgetState state, List<JournalEntry> effective)
        {
            var accruals = Accruals(effective, CurrentMonth);
            state.Plans.Select(plan => plan.PlanId.Value).ShouldBe(effective.OfType<PlanCreated>().Select(created => created.Id), ignoreOrder: true);
            foreach (var plan in state.Plans)
            {
                var standing = state.StandingOf(plan);
                var before = accruals.Where(pair => pair.Key.Plan == plan.PlanId.Value && pair.Key.Month < CurrentMonth).Sum(pair => pair.Value);
                var current = accruals.GetValueOrDefault((plan.PlanId.Value, CurrentMonth));
                var (contributed, waived, _) = CreditOf(accruals, effective, plan.PlanId);
                var credit = contributed + waived;
                standing.Waived.Amount.ShouldBe(waived);

                standing.Credit.Amount.ShouldBe(credit);
                standing.Accrued.Amount.ShouldBe(before + current);
                standing.DueNow.Amount.ShouldBe(Math.Max(0m, before + current - credit));
                standing.Shortfall.Amount.ShouldBe(Math.Max(0m, before - credit));
                standing.Prepaid.Amount.ShouldBe(Math.Max(0m, credit - before - current));
            }
        }

        // What credits a plan (B7, B11), independently, from the journal in replay order: the effective linked deposits and transfers
        // in, and the effective part of each waiver: at most what the months before the waiver's month still lack after the
        // contributions and the waivers before it in that order. The pieces are the credit in the order it arrived.
        private static (decimal Contributed, decimal Waived, List<(decimal Amount, bool IsWaiver)> Pieces) CreditOf(
            Dictionary<(Guid Plan, YearMonth Month), decimal> accruals, List<JournalEntry> effective, PlanId plan)
        {
            var contributed = 0m;
            var waived = 0m;
            var pieces = new List<(decimal Amount, bool IsWaiver)>();
            foreach (var entry in ReplayOrder.Sort(effective))
            {
                switch (entry)
                {
                    case Deposit deposit when deposit.PlanId == plan:
                        contributed += deposit.Amount.Amount;
                        pieces.Add((deposit.Amount.Amount, false));
                        break;
                    case Transfer transfer when transfer.PlanId == plan:
                        contributed += transfer.ToAmount.Amount;
                        pieces.Add((transfer.ToAmount.Amount, false));
                        break;
                    case ShortfallWaived waiver when waiver.PlanId == plan:
                        var month = YearMonth.FromDate(waiver.OccurredOn);
                        var lacking = accruals.Where(pair => pair.Key.Plan == plan.Value && pair.Key.Month < month).Sum(pair => pair.Value) - contributed - waived;
                        var amount = Math.Min(waiver.Amount.Amount, Math.Max(0m, lacking));
                        waived += amount;
                        pieces.Add((amount, true));
                        break;
                }
            }

            return (contributed, waived, pieces);
        }

        // The plan queries and the overview's plan figures (plan 1b step 13), against walks that do not use BudgetState's plan code:
        // accruals month by month (Accruals, Uncapped), the credit (CreditOf) spread over the months oldest first, in replay order,
        // a limit walk day by day and the loans' expected figures month by month. Not independent, and compared with the state
        // instead (the domain properties cover them): a plan's status and effective end, and which pause covers a month and its mode.
        private void CheckPlanReads(BudgetState state, List<Bucket> bucketList, List<JournalEntry> journal, List<JournalEntry> effective)
        {
            effective = [.. ReplayOrder.Sort(effective)];
            var token = TestContext.Current.CancellationToken;
            var loader = new BudgetStateLoader(budget, budget);
            var plansHandler = new GetPlansHandler(loader, clock);
            var planHandler = new GetPlanHandler(loader, clock);
            var created = ReplayOrder.Sort(effective).OfType<PlanCreated>().ToList();
            state.Plans.Select(plan => plan.PlanId.Value).ShouldBe(created.Select(plan => plan.Id));

            var horizon = state.Plans.Select(plan => state.StandingOf(plan).EffectiveEnd ?? CurrentMonth).Append(CurrentMonth).Max();
            var accruals = Accruals(effective, horizon);
            var uncapped = Uncapped(ReplayOrder.Sort(effective), horizon);
            var figures = new Dictionary<Guid, PlanFigures>();
            foreach (var plan in state.Plans)
            {
                var standing = state.StandingOf(plan);
                var (contributed, waived, pieces) = CreditOf(accruals, effective, plan.PlanId);
                var credit = contributed + waived;
                var before = accruals.Where(pair => pair.Key.Plan == plan.PlanId.Value && pair.Key.Month < CurrentMonth).Sum(pair => pair.Value);
                var current = accruals.GetValueOrDefault((plan.PlanId.Value, CurrentMonth));
                var rows = PeriodRows(plan, standing.EffectiveEnd, accruals, uncapped, pieces);
                figures[plan.PlanId.Value] = new PlanFigures(
                    standing,
                    Math.Max(0m, before + current - credit),
                    Math.Max(0m, before - credit),
                    Math.Max(0m, credit - before - current),
                    rows);
            }

            // GetPlans: every plan with its dues, in creation order; by default those that count (not ended, or money due); by bucket.
            var all = Wait(plansHandler.Handle(new GetPlans(IncludeEnded: true), token)).Value;
            all.Select(dto => dto.Id).ShouldBe(created.Select(plan => plan.Id));
            foreach (var dto in all)
            {
                var plan = state.Plans.Single(candidate => candidate.PlanId.Value == dto.Id);
                var expected = figures[dto.Id];
                dto.BucketId.ShouldBe(plan.BucketId.Value);
                dto.ValidFrom.ShouldBe(plan.ValidFrom);
                dto.ValidTo.ShouldBe(plan.ValidTo);
                dto.EffectiveEnd.ShouldBe(expected.Standing.EffectiveEnd);
                dto.Status.ToString().ShouldBe(expected.Standing.Status.ToString());
                dto.DueNow.Amount.ShouldBe(expected.DueNow);
                dto.Shortfall.Amount.ShouldBe(expected.Shortfall);
                dto.Prepaid.Amount.ShouldBe(expected.Prepaid);
                dto.Amount.Amount.ShouldBe(PlanAmount(effective, plan.PlanId, plan.ValidFrom));
                (dto.CurrentPause?.Id).ShouldBe(plan.PauseIn(CurrentMonth)?.PauseId.Value);
            }

            var counting = all.Where(dto => figures[dto.Id].Standing.Status != Domain.Plans.PlanStatus.Ended || figures[dto.Id].DueNow > 0m).Select(dto => dto.Id).ToList();
            Wait(plansHandler.Handle(new GetPlans(), token)).Value.Select(dto => dto.Id).ShouldBe(counting);
            foreach (var bucket in bucketList)
            {
                Wait(plansHandler.Handle(new GetPlans(bucket.Id, IncludeEnded: true), token)).Value.Select(dto => dto.Id)
                    .ShouldBe(all.Where(dto => dto.BucketId == bucket.Id).Select(dto => dto.Id));
            }

            // GetPlan: the figures of GetPlans, the versions and pauses from the journal, and the period table.
            foreach (var plan in state.Plans)
            {
                var detail = planHandler.Handle(new GetPlan(plan.PlanId.Value), token).AsTask().GetAwaiter().GetResult().Value;
                var expected = figures[plan.PlanId.Value];
                detail.DueNow.Amount.ShouldBe(expected.DueNow);
                detail.Shortfall.Amount.ShouldBe(expected.Shortfall);
                detail.Prepaid.Amount.ShouldBe(expected.Prepaid);
                detail.Versions.Select(version => version.Id).ShouldBe(
                    ReplayOrder.Sort(effective.Where(entry => (entry is PlanCreated creation && creation.PlanId == plan.PlanId) || (entry is PlanAmountChanged changed && changed.PlanId == plan.PlanId)))
                        .Select(entry => entry.Id));
                detail.Pauses.Select(pause => pause.Id).ShouldBe(plan.Pauses.Select(pause => pause.PauseId.Value));
                detail.Periods.Select(row => (row.Month, row.Accrued.Amount, row.Settled.Amount, row.Waived.Amount, row.State.ToString()))
                    .ShouldBe(expected.Rows.Select(row => (row.Month, row.Accrued, row.Settled, row.Waived, row.State)));
            }

            // The overview's bucket figures: dues over all the bucket's plans, the limit in force and whether it is reached.
            var overview = new GetBudgetOverviewHandler(loader, new FakeFxRateProvider(), clock).Handle(new GetBudgetOverview(), token).AsTask().GetAwaiter().GetResult().Value;
            var net = bucketList.ToDictionary(bucket => bucket.BucketId, bucket => effective.SelectMany(NetChanges).Where(change => change.Bucket == bucket.BucketId).Sum(change => change.Change));
            foreach (var summary in overview.Buckets)
            {
                var bucketId = BucketId.From(summary.Id);
                var own = state.Plans.Where(plan => plan.BucketId == bucketId).Select(plan => figures[plan.PlanId.Value]).ToList();
                summary.DueByPlans.Amount.ShouldBe(own.Sum(plan => plan.DueNow));
                summary.Shortfall.Amount.ShouldBe(own.Sum(plan => plan.Shortfall));
                summary.DueByPlans.Currency.ShouldBe(summary.Currency);
                summary.Shortfall.Currency.ShouldBe(summary.Currency);
                var limit = LimitOn(effective, bucketId, Today);
                (summary.Limit?.Amount).ShouldBe(limit);
                (summary.Limit is null).ShouldBe(limit is null);
                summary.LimitReached.ShouldBe(limit is { } value && net[bucketId] >= value);
            }

            // The attention list, rebuilt: shortfalls of plans, loans behind, plans at a limit; by kind, then oldest first, ties in creation order.
            var active = bucketList.Where(bucket => bucket.Status == BucketStatus.Active).Select(bucket => bucket.BucketId).ToHashSet();
            var expectedItems = new List<(string Kind, Guid Bucket, Guid? Plan, Guid? Loan, decimal Amount, YearMonth Since)>();
            foreach (var plan in created.Where(plan => active.Contains(plan.BucketId)))
            {
                var expected = figures[plan.Id];
                if (expected.Shortfall > 0m)
                {
                    expectedItems.Add(("PlanShortfall", plan.BucketId.Value, plan.Id, null, expected.Shortfall, expected.Rows.First(row => row.Month < CurrentMonth && row.Settled < row.Accrued).Month));
                }
            }

            var expectedRepaid = ExpectedRepaid(journal, CurrentMonth.Previous());
            foreach (var borrow in ReplayOrder.Sort(effective).OfType<Borrow>().Where(borrow => active.Contains(borrow.LenderBucketId)))
            {
                var repaid = effective.OfType<Repayment>().Where(repayment => repayment.LoanId == borrow.LoanId).Sum(repayment => repayment.Amount.Amount);
                if (repaid >= borrow.Principal.Amount || !expectedRepaid.TryGetValue((borrow.Id, CurrentMonth.Previous()), out var byLastMonth) || byLastMonth <= repaid)
                {
                    continue;
                }

                var since = expectedRepaid.Where(pair => pair.Key.Loan == borrow.Id && pair.Value > repaid).Min(pair => pair.Key.Month);
                expectedItems.Add(("RepaymentBehind", borrow.LenderBucketId.Value, null, borrow.Id, byLastMonth - repaid, since));
            }

            foreach (var plan in created.Where(plan => active.Contains(plan.BucketId)))
            {
                if (figures[plan.Id].Standing.Status != Domain.Plans.PlanStatus.Ended && LimitOn(effective, plan.BucketId, Today) is { } limit && net[plan.BucketId] >= limit)
                {
                    expectedItems.Add(("LimitReached", plan.BucketId.Value, plan.Id, null, limit, YearMonth.FromDate(LimitReachedSince(effective, plan.BucketId))));
                }
            }

            overview.Attention.Select(item => (item.Kind.ToString(), item.BucketId, item.PlanId, item.LoanId, item.Amount.Amount, item.Since)).ShouldBe(
                expectedItems.Select((item, index) => (item, index)).OrderBy(pair => KindOrder(pair.item.Kind)).ThenBy(pair => pair.item.Since).ThenBy(pair => pair.index).Select(pair => pair.item));
            overview.Attention.ShouldAllBe(item => active.Contains(BucketId.From(item.BucketId)));

            // The journal's planId filter, for every plan ever created, a reversed one included.
            foreach (var creation in journal.OfType<PlanCreated>())
            {
                bool OfPlan(JournalEntry entry) => entry switch
                {
                    PlanCreated own => own.Id == creation.Id,
                    PlanAmountChanged changed => changed.PlanId == creation.PlanId,
                    PlanEndChanged ended => ended.PlanId == creation.PlanId,
                    PlanPaused paused => paused.PlanId == creation.PlanId,
                    PlanPauseChanged changed => journal.OfType<PlanPaused>().Single(paused => paused.Id == changed.PauseId.Value).PlanId == creation.PlanId,
                    ShortfallWaived waived => waived.PlanId == creation.PlanId,
                    Deposit deposit => deposit.PlanId == creation.PlanId,
                    Transfer transfer => transfer.PlanId == creation.PlanId,
                    _ => false,
                };
                var history = new GetJournalHandler(loader).Handle(new GetJournal(Limit: GetJournal.MaxLimit, PlanId: creation.Id), token).AsTask().GetAwaiter().GetResult().Value;
                var expected = journal.Where(entry => OfPlan(entry) || (entry is Reversal reversal && journal.Any(target => target.Id == reversal.ReversedEntryId.Value && OfPlan(target))));
                history.Entries.Select(entry => entry.Id).ShouldBe(ReplayOrder.Sort(expected).Reverse().Select(entry => entry.Id));
                history.Entries.Where(entry => entry.Type != Contracts.V1.Journal.JournalEntryType.Reversal).ShouldAllBe(entry => entry.PlanId == creation.Id);
            }
        }

        private static int KindOrder(string kind) => kind switch
        {
            "PlanShortfall" => 0,
            "RepaymentBehind" => 1,
            "LimitReached" => 2,
            _ => throw new InvalidOperationException($"Unknown attention kind {kind}."),
        };

        // The monthly amount a plan shows: the version in force this month, or its first one when it starts later (latest "from" at or before, the later on a tie).
        private static decimal PlanAmount(List<JournalEntry> effective, PlanId plan, YearMonth validFrom)
        {
            var versions = ReplayOrder.Sort(effective)
                .Select(entry => entry switch
                {
                    PlanCreated creation when creation.PlanId == plan => ((YearMonth From, decimal Amount)?)(creation.ValidFrom, creation.Amount.Amount),
                    PlanAmountChanged changed when changed.PlanId == plan => (changed.From, changed.Amount.Amount),
                    _ => null,
                })
                .OfType<(YearMonth From, decimal Amount)>()
                .ToList();
            return MonthlyRepayment(versions, CurrentMonth < validFrom ? validFrom : CurrentMonth);
        }

        // The period table of a plan from the independent figures: each month from the first through the end (when known) or the current
        // month; the credit, contributions and effective waivers in replay order, spent on the oldest month first.
        private static List<(YearMonth Month, decimal Accrued, decimal Settled, decimal Waived, string State)> PeriodRows(
            Domain.Plans.Plan plan,
            YearMonth? end,
            Dictionary<(Guid Plan, YearMonth Month), decimal> accruals,
            Dictionary<(Guid Plan, YearMonth Month), decimal> uncapped,
            List<(decimal Amount, bool IsWaiver)> pieces)
        {
            var rows = new List<(YearMonth, decimal, decimal, decimal, string)>();
            var credit = new Queue<(decimal Amount, bool IsWaiver)>(pieces);
            var piece = (Amount: 0m, IsWaiver: false);
            for (var month = plan.ValidFrom; month <= (end ?? CurrentMonth); month = month.Next())
            {
                var accrued = accruals[(plan.PlanId.Value, month)];
                var settled = 0m;
                var waived = 0m;
                while (settled < accrued && (piece.Amount > 0m || credit.Count > 0))
                {
                    if (piece.Amount == 0m)
                    {
                        piece = credit.Dequeue();
                        continue;
                    }

                    var take = Math.Min(piece.Amount, accrued - settled);
                    piece.Amount -= take;
                    settled += take;
                    waived += piece.IsWaiver ? take : 0m;
                }

                var pause = plan.PauseIn(month)?.Mode;
                var state = pause == Domain.Plans.PauseMode.Shift ? "Paused"
                    : pause == Domain.Plans.PauseMode.Skip ? "Skipped"
                    : month > CurrentMonth ? "Future"
                    : accrued == 0m && uncapped[(plan.PlanId.Value, month)] > 0m ? "CappedByLimit"
                    : settled == 0m ? "Unpaid"
                    : settled < accrued ? "PartlyPaid"
                    : waived > 0m ? "Waived"
                    : "Paid";
                rows.Add((month, accrued, settled, waived, state));
            }

            return rows;
        }

        // The first day of the unbroken run, through today, on which the bucket was at its limit, found by walking the days back from
        // today to the earliest entry: a limit is in force that day (a change counts for its whole day) and NetContributed after every entry dated on or before
        // the day is at or above it.
        private static DateOnly LimitReachedSince(List<JournalEntry> effective, BucketId bucket)
        {
            var net = effective.SelectMany(entry => NetChanges(entry).Select(change => (entry.OccurredOn, change.Bucket, change.Change))).Where(change => change.Bucket == bucket).ToList();
            var since = Today;
            var earliest = effective.Min(entry => entry.OccurredOn);
            for (var day = Today; day >= earliest; day = day.AddDays(-1))
            {
                if (LimitOn(effective, bucket, day) is not { } limit || net.Where(change => change.OccurredOn <= day).Sum(change => change.Change) < limit)
                {
                    break;
                }

                since = day;
            }

            return since;
        }

        // The overview shows the replayed balances; each currency's total is the sum of its active buckets,
        // and the reporting total converts each subtotal once.
        private void CheckOverview(BudgetState state, List<Bucket> bucketList)
        {
            var rateDates = new Dictionary<Currency, DateOnly> { [Currency.Eur] = Today.AddDays(-1), [Currency.Usd] = Today.AddDays(-3) };
            var rates = new FakeFxRateProvider()
                .With(Currency.Eur, Currency.Pln, 4.2735m, rateDates[Currency.Eur])
                .With(Currency.Usd, Currency.Pln, 3.6125m, rateDates[Currency.Usd]);
            var overview = new GetBudgetOverviewHandler(new BudgetStateLoader(budget, budget), rates, clock)
                .Handle(new GetBudgetOverview(), TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult().Value;

            var active = bucketList.Where(bucket => bucket.Status == BucketStatus.Active).ToList();
            overview.Buckets.Select(summary => summary.Id).ShouldBe(active.OrderBy(bucket => bucket.CreatedAt).ThenBy(bucket => bucket.Id).Select(bucket => bucket.Id));
            foreach (var summary in overview.Buckets)
            {
                var balance = state.BalanceOf(BucketId.From(summary.Id));
                summary.Available.ShouldBe(balance.Available);
                summary.NetContributed.ShouldBe(balance.NetContributed);
                summary.OutstandingPrincipal.ShouldBe(balance.OutstandingPrincipal);
                summary.OpenLoans.ShouldBe(state.Loans.Count(loan => loan.LenderBucketId == balance.BucketId && loan.Status == LoanStatus.Open));
            }

            var expected = Currencies
                .Select(currency => (Currency: currency, Buckets: active.Where(bucket => bucket.Currency == currency).ToList()))
                .Where(group => group.Buckets.Count > 0)
                .ToDictionary(group => group.Currency, group => group.Buckets.Sum(bucket => state.BalanceOf(bucket.BucketId).Available.Amount));
            overview.Totals.Select(total => total.Currency).ShouldBe(expected.Keys, ignoreOrder: true);
            overview.Totals.ShouldAllBe(total => total.Available.Amount == expected[total.Currency] && total.Available.Currency == total.Currency);

            var converted = expected.Sum(pair => pair.Key == Currency.Pln
                ? pair.Value
                : decimal.Round(pair.Value * (pair.Key == Currency.Eur ? 4.2735m : 3.6125m), 2, MidpointRounding.ToEven));
            var used = expected.Keys.Where(currency => currency != Currency.Pln).Select(currency => rateDates[currency]).ToList();
            overview.ReportingTotal.Amount.ShouldBe(Money.From(converted, Currency.Pln));
            overview.ReportingTotal.RateDate.ShouldBe(used.Count > 0 ? used.Min() : null);
            overview.ReportingTotal.UnavailableReason.ShouldBeNull();
            CheckGoals(state, bucketList, overview);
        }

        // The loan list is the state's loans, field by field, open ones alone by default; and each loan's journal filter is
        // its borrow, its repayments, its repayment-plan versions and their reversals.
        private void CheckLoans(BudgetState state, List<JournalEntry> journal)
        {
            var handler = new GetLoansHandler(new BudgetStateLoader(budget, budget), clock);
            var all = Wait(handler.Handle(new GetLoans(IncludeClosed: true), TestContext.Current.CancellationToken)).Value;
            var open = Wait(handler.Handle(new GetLoans(), TestContext.Current.CancellationToken)).Value;

            all.Select(loan => loan.Id).ShouldBe(state.Loans.Select(loan => loan.LoanId.Value));
            open.Select(loan => loan.Id).ShouldBe(state.Loans.Where(loan => loan.Status == LoanStatus.Open).Select(loan => loan.LoanId.Value));
            var schedules = Schedules(journal);
            var expectedByNow = ExpectedRepaid(journal, CurrentMonth);
            var reversed = BudgetState.ReversedEntryIds(journal);
            foreach (var (dto, loan) in all.Zip(state.Loans))
            {
                dto.LenderBucketId.ShouldBe(loan.LenderBucketId.Value);
                dto.ToBucketId.ShouldBe(loan.ToBucketId?.Value);
                dto.Principal.ShouldBe(loan.Principal);
                dto.BorrowedOn.ShouldBe(loan.BorrowedOn);
                dto.Repaid.ShouldBe(loan.Repaid);
                dto.Outstanding.ShouldBe(loan.Outstanding);
                dto.Status.ToString().ShouldBe(loan.Status.ToString());
                dto.ClosedOn.ShouldBe(loan.ClosedOn);

                // Its repayment plan (B13), checked independently: none without versions; otherwise the version in force this month
                // (the first one before the start), the start, expected by the end of this month and how far the repayments are behind.
                if (!schedules.TryGetValue(loan.LoanId.Value, out var versions))
                {
                    dto.RepaymentPlan.ShouldBeNull();
                }
                else
                {
                    var start = versions.Min(version => version.From);
                    var byNow = expectedByNow.GetValueOrDefault((loan.LoanId.Value, CurrentMonth));
                    var repaid = journal.OfType<Repayment>().Where(repayment => repayment.LoanId == loan.LoanId && !reversed.Contains(repayment.Id)).Sum(repayment => repayment.Amount.Amount);
                    var plan = dto.RepaymentPlan.ShouldNotBeNull();
                    plan.From.ShouldBe(start);
                    plan.Amount.ShouldBe(Money.From(MonthlyRepayment(versions, start > CurrentMonth ? start : CurrentMonth), loan.Principal.Currency));
                    plan.ExpectedByNow.ShouldBe(Money.From(byNow, loan.Principal.Currency));
                    plan.Behind.ShouldBe(Money.From(Math.Max(0m, byNow - repaid), loan.Principal.Currency));
                }

                var history = new GetJournalHandler(new BudgetStateLoader(budget, budget))
                    .Handle(new GetJournal(Limit: GetJournal.MaxLimit, LoanId: loan.LoanId.Value), TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult().Value;
                bool OfLoan(JournalEntry entry) => entry.Id == loan.LoanId.Value
                    || (entry is Repayment repayment && repayment.LoanId == loan.LoanId)
                    || (entry is RepaymentPlanChanged version && version.LoanId == loan.LoanId);
                var expected = journal.Where(entry => OfLoan(entry)
                    || (entry is Reversal reversal && journal.Any(target => target.Id == reversal.ReversedEntryId.Value && OfLoan(target))));
                history.Entries.Select(entry => entry.Id).ShouldBe(ReplayOrder.Sort(expected).Reverse().Select(entry => entry.Id));
            }
        }

        // Read page by page, the journal is every entry exactly once, newest first, each reversed entry
        // names its reversal, and no entry is an observation or names an account.
        private void CheckJournalPages(List<JournalEntry> journal)
        {
            var handler = new GetJournalHandler(new BudgetStateLoader(budget, budget));
            var read = new List<Contracts.V1.Journal.JournalEntryDto>();
            string? cursor = null;
            do
            {
                var page = Wait(handler.Handle(new GetJournal(Limit: 3, Cursor: cursor), TestContext.Current.CancellationToken)).Value;
                page.Entries.Count.ShouldBeLessThanOrEqualTo(3);
                read.AddRange(page.Entries);
                cursor = page.NextCursor;
            }
            while (cursor is not null);

            read.Select(entry => entry.Id).ShouldBe(ReplayOrder.Sort(journal).Reverse().Select(entry => entry.Id));
            var reversals = journal.OfType<Reversal>().ToDictionary(reversal => reversal.ReversedEntryId.Value, reversal => reversal.Id);
            read.ShouldAllBe(entry => entry.ReversedBy == (reversals.ContainsKey(entry.Id) ? reversals[entry.Id] : null));

            // V1 keeps BalanceObserved and AccountId, never returned since plan 2 step 17 (C22).
            read.ShouldAllBe(entry => entry.Type != Contracts.V1.Journal.JournalEntryType.BalanceObserved && entry.AccountId == null);
        }

        // How an effective entry changes NetContributed, written without BudgetState (a lender's does not change).
        private static IEnumerable<(BucketId Bucket, decimal Change)> NetChanges(JournalEntry entry) => entry switch
        {
            Spend spend => [(spend.BucketId, -spend.Amount.Amount)],
            Adjustment { Direction: AdjustmentDirection.Decrease } decrease => [(decrease.BucketId, -decrease.Amount.Amount)],
            SingleBucketEntry single => [(single.BucketId, single.Amount.Amount)],
            Transfer transfer => [(transfer.FromBucketId, -transfer.FromAmount.Amount), (transfer.ToBucketId, transfer.ToAmount.Amount)],
            Borrow { ToBucketId: { } to } borrow => [(to, borrow.Principal.Amount)],
            Repayment { FromBucketId: { } from } repayment => [(from, -repayment.Amount.Amount)],
            _ => [],
        };

        // How an effective entry changes Available, written without BudgetState; a repayment's lender is its borrow's.
        private static IEnumerable<(BucketId Bucket, decimal Change)> Changes(JournalEntry entry, Dictionary<Guid, Borrow> borrows) => entry switch
        {
            Spend spend => [(spend.BucketId, -spend.Amount.Amount)],
            Adjustment { Direction: AdjustmentDirection.Decrease } decrease => [(decrease.BucketId, -decrease.Amount.Amount)],
            SingleBucketEntry single => [(single.BucketId, single.Amount.Amount)],
            Transfer transfer => [(transfer.FromBucketId, -transfer.FromAmount.Amount), (transfer.ToBucketId, transfer.ToAmount.Amount)],
            Borrow borrow => [(borrow.LenderBucketId, -borrow.Principal.Amount), .. (borrow.ToBucketId is { } to ? [(to, borrow.Principal.Amount)] : Array.Empty<(BucketId, decimal)>())],
            Repayment repayment => [(borrows[repayment.LoanId.Value].LenderBucketId, repayment.Amount.Amount),
                .. (repayment.FromBucketId is { } from ? [(from, -repayment.Amount.Amount)] : Array.Empty<(BucketId, decimal)>())],
            PlanCreated or PlanAmountChanged or PlanEndChanged or PlanPaused or PlanPauseChanged or ShortfallWaived or LimitChanged or RepaymentPlanChanged => [],
            _ => throw new InvalidOperationException($"The model does not know the entry type {entry.GetType().Name}."),
        };

        // A plan to change: usually (Fee 0 to 2) one that exists (Fee 0 and 1: one that has not ended), otherwise any plan ever
        // created or an unknown one.
        private (Guid Id, Domain.Plans.Plan? Plan) PickPlan(Operation operation)
        {
            var state = BudgetState.Replay(budget.Buckets, budget.Journal, Today);
            var running = state.Plans.Where(plan => operation.Fee >= 2 || state.StandingOf(plan).Status != Domain.Plans.PlanStatus.Ended).ToList();
            var created = budget.Journal.OfType<PlanCreated>().ToList();
            var picked = operation.Fee < 3 && running.Count > 0 ? running[operation.A % running.Count] : null;
            var id = picked?.PlanId.Value ?? (created.Count > 0 && operation.Unallocated ? created[operation.A % created.Count].Id : Guid.CreateVersion7());
            return (id, state.Plans.FirstOrDefault(plan => plan.PlanId.Value == id));
        }

        private object Interpret(Operation operation)
        {
            var id = Version7(operation.IdSeed);
            var occurredOn = Today.AddDays(-operation.DaysBack);
            var active = budget.Buckets.Where(bucket => bucket.Status == BucketStatus.Active).ToList();
            var all = budget.Buckets;

            switch (operation.Kind)
            {
                case Kind.CreateBucket:
                    var investment = operation.A % 4 == 0;
                    return new CreateBucket(id, $"Bucket {operation.B % 6}", Currencies[operation.A % 3],
                        investment ? Contract.BucketKind.Investment : Contract.BucketKind.Savings,
                        investment ? Contract.InvestmentProfile.Crypto : null);

                case Kind.OpeningBalance or Kind.Deposit or Kind.Spend:
                    var (bucketId, unallocated, currency) = Target(operation.Unallocated, operation.A, active);

                    // A deposit pays a plan: usually (Fee 1) into the plan's own active bucket, sometimes (Fee 2) naming a plan
                    // ever created, reversed ones included, at the generated target.
                    var plans = budget.Journal.OfType<PlanCreated>().ToList();
                    Guid? paidPlan = null;
                    if (operation.Kind == Kind.Deposit && operation.Fee is 1 or 2 && plans.Count > 0)
                    {
                        var plan = plans[operation.B % plans.Count];
                        paidPlan = plan.Id;
                        if (operation.Fee == 1 && active.Find(bucket => bucket.BucketId == plan.BucketId) is { } planBucket)
                        {
                            (bucketId, unallocated, currency) = (planBucket.Id, null, planBucket.Currency);
                        }
                    }

                    var amount = Money.From(operation.Units / 100m, currency);
                    return operation.Kind switch
                    {
                        Kind.OpeningBalance => new AddOpeningBalance(id, amount, occurredOn, bucketId, unallocated, null, []),
                        Kind.Deposit => new AddDeposit(id, amount, occurredOn, bucketId, unallocated, null, [], paidPlan),
                        _ => new AddSpend(id, amount, occurredOn, bucketId, unallocated, null, []),
                    };

                case Kind.Adjust:
                    // Up or down on any active bucket or Unallocated, always with its reason (the handlers run without the
                    // validator, which rejects a missing note before the domain sees it).
                    var adjusted = Target(operation.Unallocated, operation.A, active);
                    return new AddAdjustment(id, Money.From(operation.Units / 100m, adjusted.Currency),
                        operation.B % 2 == 0 ? Contracts.V1.Journal.AdjustmentDirection.Increase : Contracts.V1.Journal.AdjustmentDirection.Decrease,
                        occurredOn, adjusted.BucketId, adjusted.Unallocated, "Recount", []);

                case Kind.Borrow:
                    // Usually (Fee 0 and 1) an active savings bucket of the user lends at most what it holds today, into another
                    // bucket of its currency, into Unallocated of that currency, or to the outside, so borrows are accepted often:
                    // today (Fee 0), or (Fee 1) at the generated date but not before the last entry that touched the lender, so loans
                    // start in past months too (a repayment plan's past periods, B8) and the lender holds the same at every point since.
                    // Otherwise any bucket lends (Fee 2: investment, system and archived ones included), or (Fee 3) the
                    // destination is any bucket, the lender itself or one of another currency included, at the generated date and
                    // amount.
                    var today = BudgetState.Replay(all, budget.Journal, Today);
                    var lenders = active.Where(bucket => bucket.Kind == BucketKind.Savings && bucket.SystemRole == BucketSystemRole.None)
                        .OrderByDescending(bucket => today.BalanceOf(bucket.BucketId).Available.Amount > 0m)
                        .ToList();
                    var funded = lenders.Count(bucket => today.BalanceOf(bucket.BucketId).Available.Amount > 0m);
                    var lender = operation.Fee != 2 && lenders.Count > 0
                        ? lenders[operation.A % (funded > 0 ? funded : lenders.Count)]
                        : all.Count == 0 ? null : all[operation.A % all.Count];
                    var lenderCurrency = lender?.Currency ?? Currencies[operation.A % 3];
                    var principal = operation.Units / 100m;
                    Guid? toBucket = null;
                    Currency? toUnallocated = null;
                    if (operation.Fee == 3)
                    {
                        (toBucket, toUnallocated, _) = Target(operation.Unallocated, operation.B, active);
                    }
                    else
                    {
                        var available = lender is null ? 0m : today.BalanceOf(lender.BucketId).Available.Amount;
                        principal = available >= 0.01m ? Math.Min(principal, available) : principal;
                        var borrowsById = budget.Journal.OfType<Borrow>().ToDictionary(borrow => borrow.Id);
                        var lastTouched = budget.Journal
                            .Where(entry => entry is not Reversal && Changes(entry, borrowsById).Any(change => change.Bucket.Value == lender?.Id))
                            .Select(entry => entry.OccurredOn)
                            .DefaultIfEmpty(DateOnly.MinValue)
                            .Max();
                        occurredOn = operation.Fee == 0 ? Today : occurredOn < lastTouched ? lastTouched : occurredOn;
                        var destinations = active.Where(bucket => bucket.Currency == lenderCurrency && bucket.Id != lender?.Id).ToList();
                        if (operation.B % 3 == 1 && destinations.Count > 0)
                        {
                            toBucket = destinations[operation.B % destinations.Count].Id;
                        }
                        else if (operation.B % 3 == 2)
                        {
                            toUnallocated = lenderCurrency;
                        }
                    }

                    return new AddBorrow(id, lender?.Id ?? Guid.CreateVersion7(), Money.From(principal, lenderCurrency), occurredOn, toBucket, toUnallocated, null, []);

                case Kind.Repay:
                    // Usually (Fee 0 and 1) a loan open today, dated no earlier than its borrow, within what it owes, paid from
                    // outside or from the bucket the money went to, so repayments are accepted often. Otherwise any loan ever
                    // opened (Fee 2: closed and reversed ones included) or an unknown one (Fee 3), at the generated date and
                    // amount, from any bucket (perhaps the lender), from Unallocated of the loan's currency, or from outside.
                    var open = BudgetState.Replay(all, budget.Journal, Today).Loans.Where(candidate => candidate.Status == LoanStatus.Open).ToList();
                    var loans = budget.Journal.OfType<Borrow>().ToList();
                    var regular = operation.Fee < 2 && open.Count > 0;
                    var loan = regular
                        ? loans.Single(borrow => borrow.LoanId == open[operation.A % open.Count].LoanId)
                        : operation.Fee == 3 || loans.Count == 0 ? null : loans[operation.A % loans.Count];
                    var loanCurrency = loan?.Principal.Currency ?? Currencies[operation.A % 3];
                    var units = operation.Units / 100m;
                    Guid? fromBucket = null;
                    Currency? fromUnallocated = null;
                    if (regular)
                    {
                        occurredOn = occurredOn < loan!.OccurredOn ? loan.OccurredOn : occurredOn;
                        units = Math.Min(units, open.Single(candidate => candidate.LoanId == loan.LoanId).Outstanding.Amount);
                        fromBucket = operation.B % 2 == 1 ? loan.ToBucketId?.Value : null;
                    }
                    else if (operation.B % 3 == 1)
                    {
                        (fromBucket, fromUnallocated, _) = Target(false, operation.B, active);
                    }
                    else if (operation.B % 3 == 2)
                    {
                        fromUnallocated = loanCurrency;
                    }

                    return new AddRepayment(id, loan?.Id ?? Guid.CreateVersion7(), Money.From(units, loanCurrency), occurredOn, fromBucket, fromUnallocated, null, []);

                case Kind.Transfer:
                    var from = Target(operation.Unallocated && operation.A % 2 == 0, operation.A, active);
                    var to = Target(operation.Unallocated && operation.A % 2 == 1, operation.B, active);

                    // A quarter of the transfers pay a plan, usually into its own active bucket.
                    var planIds = budget.Journal.OfType<PlanCreated>().ToList();
                    Guid? transferPlan = null;
                    if (operation.B % 4 == 3 && planIds.Count > 0)
                    {
                        var plan = planIds[operation.A % planIds.Count];
                        transferPlan = plan.Id;
                        if (active.Find(bucket => bucket.BucketId == plan.BucketId) is { } planBucket && planBucket.Id != from.BucketId)
                        {
                            to = (planBucket.Id, null, planBucket.Currency);
                        }
                    }
                    var fee = operation.Fee == 0 ? null : Money.From(operation.Fee, from.Currency);
                    var fromAmount = Money.From(operation.Units / 100m + operation.Fee, from.Currency);
                    var toAmount = from.Currency == to.Currency
                        ? Money.From(operation.Units / 100m, to.Currency)
                        : Money.From(operation.OtherUnits / 100m, to.Currency);
                    return new AddTransfer(id, fromAmount, toAmount, fee, occurredOn, from.BucketId, from.Unallocated, to.BucketId, to.Unallocated, null, [], transferPlan);

                case Kind.CreatePlan:
                    // Usually (Fee 0 and 1) an active bucket of the user in its currency, starting up to four months back or two
                    // ahead, sometimes ending; otherwise (Fee 2) another currency, or (Fee 3) any bucket, Unallocated and
                    // archived ones included. An end may come before the start.
                    var users = active.Where(bucket => bucket.SystemRole == BucketSystemRole.None).ToList();
                    var planned = operation.Fee < 3 && users.Count > 0 ? users[operation.A % users.Count] : all.Count == 0 ? null : all[operation.A % all.Count];
                    var planCurrency = planned is null ? Currency.Pln : operation.Fee == 2 ? Currencies[(Array.IndexOf(Currencies, planned.Currency) + 1) % 3] : planned.Currency;
                    var validFrom = CurrentMonth.AddMonths((operation.B % 7) - 4);
                    YearMonth? validTo = operation.Unallocated ? validFrom.AddMonths((int)(operation.OtherUnits % 6) - 1) : null;
                    return new CreatePlan(id, planned?.Id ?? Guid.CreateVersion7(), Money.From(operation.Units / 100m, planCurrency), validFrom, validTo, occurredOn, null, []);

                case Kind.ChangePlanAmount or Kind.SetPlanEnd:
                    // Usually (Fee 0 to 2) a plan that exists (Fee 0 and 1: one that has not ended), otherwise any plan ever
                    // created or an unknown one; a month from two back to three ahead, so past months are tried (and refused
                    // unless nothing changes), kept within the plan's months for Fee 0 and 1 so changes are accepted often.
                    var state = BudgetState.Replay(all, budget.Journal, Today);
                    var running = state.Plans.Where(plan => operation.Fee >= 2 || state.StandingOf(plan).Status == PlanStatus.Active).ToList();
                    var created = budget.Journal.OfType<PlanCreated>().ToList();
                    var planTarget = operation.Fee < 3 && running.Count > 0 ? running[operation.A % running.Count] : null;
                    var changedPlan = planTarget?.PlanId.Value
                        ?? (created.Count > 0 && operation.Unallocated ? created[operation.A % created.Count].Id : Guid.CreateVersion7());
                    var planMoney = state.Plans.FirstOrDefault(plan => plan.PlanId.Value == changedPlan)?.Currency ?? Currency.Pln;
                    var month = CurrentMonth.AddMonths((operation.B % 6) - 2);
                    if (planTarget is not null && operation.Fee < 2)
                    {
                        month = month < planTarget.ValidFrom ? planTarget.ValidFrom : month;
                        month = planTarget.ValidTo is { } end && month > end ? end : month;
                    }

                    return operation.Kind == Kind.ChangePlanAmount
                        ? new ChangePlanAmount(id, changedPlan, Money.From(operation.Units / 100m, planMoney), month, Today, null, [])
                        : new SetPlanEnd(id, changedPlan, operation.OtherUnits % 4 == 0 ? null : month, Today, null, []);

                case Kind.PausePlan or Kind.ChangePlanPause:
                    // A month from two back to three ahead and an optional length; a change usually names a pause of the plan.
                    var (pausedPlan, pausedState) = PickPlan(operation);
                    var pauseFrom = CurrentMonth.AddMonths((operation.B % 6) - 2);
                    YearMonth? pauseTo = operation.OtherUnits % 3 == 0 ? null : pauseFrom.AddMonths((int)(operation.OtherUnits % 4) - 1);
                    var pauseMode = operation.Units % 2 == 0 ? Contracts.V1.Plans.PauseMode.Shift : Contracts.V1.Plans.PauseMode.Skip;
                    if (operation.Kind == Kind.PausePlan)
                    {
                        return new PausePlan(id, pausedPlan, pauseFrom, pauseTo, pauseMode, Today, null, []);
                    }

                    // Usually (Fee 0 to 2) a pause of a plan that has one; for Fee 0 and 1 it keeps its first month and mode and
                    // ends last month, this month or later (a resume or an extension), so changes are accepted often.
                    var withPauses = BudgetState.Replay(budget.Buckets, budget.Journal, Today).Plans.Where(plan => plan.Pauses.Count > 0).ToList();
                    if (operation.Fee < 3 && withPauses.Count > 0)
                    {
                        var paused = withPauses[operation.A % withPauses.Count];
                        var existing = paused.Pauses[operation.B % paused.Pauses.Count];
                        if (operation.Fee < 2)
                        {
                            var resumeTo = CurrentMonth.AddMonths((operation.B % 3) - 1);
                            return new ChangePlanPause(id, paused.PlanId.Value, existing.PauseId.Value, existing.From, resumeTo < existing.From ? existing.From : resumeTo,
                                existing.Mode == Domain.Plans.PauseMode.Shift ? Contracts.V1.Plans.PauseMode.Shift : Contracts.V1.Plans.PauseMode.Skip, Today, null, []);
                        }

                        return new ChangePlanPause(id, paused.PlanId.Value, existing.PauseId.Value, pauseFrom, pauseTo, pauseMode, Today, null, []);
                    }

                    var pauses = pausedState?.Pauses ?? [];
                    var pauseId = pauses.Count > 0 ? pauses[operation.A % pauses.Count].PauseId.Value : Guid.CreateVersion7();
                    return new ChangePlanPause(id, pausedPlan, pauseId, pauseFrom, pauseTo, pauseMode, Today, null, []);

                case Kind.PausePlans:
                {
                    // One to four distinct plans (the validator keeps a plan to one line), usually (Fee 0 and 1) plans that have not ended,
                    // otherwise any plan ever created (Fee 2) or unknown ones (Fee 3); one set of months and one mode for every line, as a
                    // single pause; a date in the future now and then.
                    var bulkState = BudgetState.Replay(budget.Buckets, budget.Journal, Today);
                    var bulkRunning = bulkState.Plans.Where(plan => operation.Fee >= 2 || bulkState.StandingOf(plan).Status != PlanStatus.Ended).ToList();
                    var bulkCreated = budget.Journal.OfType<PlanCreated>().ToList();
                    var bulkPlans = new List<Guid>();
                    for (var index = 0; index <= operation.A % 4; index++)
                    {
                        var candidate = operation.Fee < 3 && bulkRunning.Count > 0 ? bulkRunning[(operation.A + index) % bulkRunning.Count].PlanId.Value
                            : operation.Fee == 3 && bulkCreated.Count > 0 && operation.Unallocated ? bulkCreated[(operation.A + index) % bulkCreated.Count].Id
                            : Guid.CreateVersion7();
                        if (!bulkPlans.Contains(candidate))
                        {
                            bulkPlans.Add(candidate);
                        }
                    }

                    var bulkFrom = CurrentMonth.AddMonths((operation.B % 6) - 2);
                    YearMonth? bulkTo = operation.OtherUnits % 3 == 0 ? null : bulkFrom.AddMonths((int)(operation.OtherUnits % 4) - 1);
                    return new PausePlans(
                        Derived(operation.IdSeed, 1),
                        bulkFrom,
                        bulkTo,
                        operation.Units % 2 == 0 ? Contracts.V1.Plans.PauseMode.Shift : Contracts.V1.Plans.PauseMode.Skip,
                        operation.DaysBack < 0 ? occurredOn : Today,
                        [.. bulkPlans.Select((plan, index) => new PausePlansLine(plan, Derived(operation.IdSeed, (byte)(30 + index))))],
                        null,
                        []);
                }

                case Kind.ChangePlanPauses:
                {
                    // One to four distinct pauses (the validator keeps a pause to one line). Usually (Fee 0 and 1) pauses that exist, keeping
                    // their first month and mode and ending last month, this month or later (a "resume all"); Fee 2 gives them new months and a
                    // new mode; Fee 3 names pauses and plans that do not exist.
                    var changeState = BudgetState.Replay(budget.Buckets, budget.Journal, Today);
                    var pausesOfPlans = changeState.Plans.SelectMany(plan => plan.Pauses.Select(pause => (Plan: plan.PlanId.Value, Pause: pause))).ToList();
                    var lines = new List<ChangePlanPausesLine>();
                    for (var index = 0; index <= operation.A % 4; index++)
                    {
                        var lineId = Derived(operation.IdSeed, (byte)(30 + index));
                        var lineFrom = CurrentMonth.AddMonths(((operation.B + index) % 6) - 2);
                        YearMonth? lineTo = operation.OtherUnits % 3 == 0 ? null : lineFrom.AddMonths((int)(operation.OtherUnits % 4) - 1);
                        var lineMode = operation.Units % 2 == 0 ? Contracts.V1.Plans.PauseMode.Shift : Contracts.V1.Plans.PauseMode.Skip;
                        if (operation.Fee == 3 || pausesOfPlans.Count == 0)
                        {
                            lines.Add(new ChangePlanPausesLine(lineId, Guid.CreateVersion7(), Guid.CreateVersion7(), lineFrom, lineMode, lineTo));
                            continue;
                        }

                        var (linePlan, existingPause) = pausesOfPlans[(operation.A + index) % pausesOfPlans.Count];
                        if (lines.Exists(line => line.PauseId == existingPause.PauseId.Value))
                        {
                            continue;
                        }

                        if (operation.Fee == 2)
                        {
                            lines.Add(new ChangePlanPausesLine(lineId, linePlan, existingPause.PauseId.Value, lineFrom, lineMode, lineTo));
                            continue;
                        }

                        var lineResume = CurrentMonth.AddMonths(((operation.B + index) % 3) - 1);
                        lines.Add(new ChangePlanPausesLine(
                            lineId, linePlan, existingPause.PauseId.Value, existingPause.From,
                            existingPause.Mode == Domain.Plans.PauseMode.Shift ? Contracts.V1.Plans.PauseMode.Shift : Contracts.V1.Plans.PauseMode.Skip,
                            lineResume < existingPause.From ? existingPause.From : lineResume));
                    }

                    return new ChangePlanPauses(Derived(operation.IdSeed, 1), operation.DaysBack < 0 ? occurredOn : Today, lines, null, []);
                }

                case Kind.WaiveShortfall:
                    // Usually (Fee 0 and 1) at most the plan's shortfall today, otherwise the generated amount.
                    var (waivedPlan, waivedState) = PickPlan(operation);
                    var waiverCurrency = waivedState?.Currency ?? Currency.Pln;
                    var shortfall = waivedState is null ? 0m : Domain.Plans.PlanSchedule.ShortfallAt(waivedState, CurrentMonth).Amount;
                    var waiverUnits = operation.Units / 100m;
                    var waiverAmount = operation.Fee < 2 && shortfall > 0m ? Math.Min(waiverUnits, shortfall) : waiverUnits;
                    return new WaiveShortfall(id, waivedPlan, Money.From(waiverAmount, waiverCurrency), Today, "Agreed", []);

                case Kind.SetBucketLimit:
                    // Usually (Fee 0 and 1) an active bucket of the user, with a limit near what it holds today (from 20 below to 80
                    // above, so later deposits reach it), dated today (Fee 0) or at the generated date (Fee 1, so past caps are tried);
                    // sometimes no limit. Otherwise (Fee 2) another currency, or (Fee 3) any bucket, Unallocated and archived ones
                    // included, or an unknown one.
                    var limitable = active.Where(bucket => bucket.SystemRole == BucketSystemRole.None).ToList();
                    var limited = operation.Fee < 3 && limitable.Count > 0 ? limitable[operation.A % limitable.Count] : all.Count == 0 ? null : all[operation.A % all.Count];
                    var limitCurrency = limited is null ? Currency.Pln : operation.Fee == 2 ? Currencies[(Array.IndexOf(Currencies, limited.Currency) + 1) % 3] : limited.Currency;
                    var held = limited is null ? 0m : BudgetState.Replay(all, budget.Journal, Today).BalanceOf(limited.BucketId).NetContributed.Amount;
                    Money? limit = operation.OtherUnits % 6 == 0 ? null : Money.From(Math.Max(0.01m, held - 20m + (operation.Units % 10_000) / 100m), limitCurrency);
                    return new SetBucketLimit(id, limited?.Id ?? Guid.CreateVersion7(), limit, operation.Fee == 0 ? Today : occurredOn, null, []);

                case Kind.RaiseLimitDeposit:
                    // A deposit with the confirmed raise. Usually (Fee 0 and 1) into an active bucket of the user, raised to what it
                    // holds today plus the amount (the form's "Raise the limit to X?"), dated today (Fee 0) or at the generated date;
                    // Fee 2 raises a little too little; Fee 3 goes to the generated target (Unallocated too) or names another currency.
                    var raisable = active.Where(bucket => bucket.SystemRole == BucketSystemRole.None).ToList();
                    var raised = operation.Fee < 3 && raisable.Count > 0
                        ? (raisable[operation.A % raisable.Count].Id, (Currency?)null, raisable[operation.A % raisable.Count].Currency)
                        : Target(operation.Unallocated, operation.A, active);
                    var deposited = operation.Units / 100m;
                    var holds = raised.Item1 is { } raisedId ? BudgetState.Replay(all, budget.Journal, Today).BalanceOf(BucketId.From(raisedId)).NetContributed.Amount : 0m;
                    var raiseTo = Math.Max(0.01m, holds + deposited - (operation.Fee == 2 ? 0.01m : 0m));
                    var raiseCurrency = operation.Fee == 3 && operation.B % 2 == 0 ? Currencies[(Array.IndexOf(Currencies, raised.Item3) + 1) % 3] : raised.Item3;
                    return new AddDeposit(
                        id, Money.From(deposited, raised.Item3), operation.Fee == 0 ? Today : occurredOn, raised.Item1, raised.Item2, null, [], null,
                        new RaiseLimit(Derived(operation.IdSeed, 1), Money.From(raiseTo, raiseCurrency)), Derived(operation.IdSeed, 2));

                case Kind.SetRepaymentPlan:
                    // Usually (Fee 0 and 1) a loan open today, in its currency, from a month between three back and two ahead but not
                    // before its borrow's: Fee 0 from the current month on, so versions are accepted often; Fee 1 tries past months
                    // too (a loan's first version may start there, a later one is refused unless no expected figure changes).
                    // Otherwise any loan ever opened (Fee 2: closed and reversed ones, months before the borrow included) or an
                    // unknown one (Fee 3), half of the time in another currency.
                    var scheduledToday = BudgetState.Replay(all, budget.Journal, Today).Loans.Where(candidate => candidate.Status == LoanStatus.Open).ToList();
                    var borrowed = budget.Journal.OfType<Borrow>().ToList();
                    var scheduled = operation.Fee < 2 && scheduledToday.Count > 0
                        ? borrowed.Single(borrow => borrow.LoanId == scheduledToday[operation.A % scheduledToday.Count].LoanId)
                        : operation.Fee == 3 || borrowed.Count == 0 ? null : borrowed[operation.A % borrowed.Count];
                    var scheduleCurrency = scheduled?.Principal.Currency ?? Currencies[operation.A % 3];
                    if (operation.Fee == 3 && operation.B % 2 == 0)
                    {
                        scheduleCurrency = Currencies[(Array.IndexOf(Currencies, scheduleCurrency) + 1) % 3];
                    }

                    var scheduleFrom = CurrentMonth.AddMonths((operation.B % 6) - 3);
                    if (scheduled is not null && operation.Fee < 2)
                    {
                        var borrowMonth = YearMonth.FromDate(scheduled.OccurredOn);
                        scheduleFrom = scheduleFrom < borrowMonth ? borrowMonth : scheduleFrom;
                        scheduleFrom = operation.Fee == 0 && scheduleFrom < CurrentMonth ? CurrentMonth : scheduleFrom;
                    }

                    return new SetRepaymentPlan(id, scheduled?.Id ?? Guid.CreateVersion7(), Money.From(operation.Units / 100m, scheduleCurrency), scheduleFrom, Today, null, []);

                case Kind.Allocate:
                    return Allocation(operation, occurredOn, active, all);

                case Kind.AllocateLoans:
                    return AllocationOfLoans(operation, occurredOn, active, all);

                case Kind.Reverse:
                    var journal = budget.Journal;
                    var target = journal.Count == 0 ? Guid.CreateVersion7() : journal[operation.A % journal.Count].Id;
                    return new ReverseEntry(id, target, Today, null, []);

                case Kind.Archive:
                    // Half of the time the newest bucket of the user, which is often still empty, so that
                    // archiving succeeds often enough to matter; otherwise any bucket, system ones included.
                    var newest = all.LastOrDefault(bucket => bucket.SystemRole == BucketSystemRole.None);
                    return new ArchiveBucket(operation.Unallocated && newest is not null
                        ? newest.Id
                        : all.Count == 0 ? Guid.CreateVersion7() : all[operation.A % all.Count].Id);

                case Kind.Unarchive:
                    // Half of the time an archived bucket, so that unarchiving succeeds often enough to matter (its
                    // name may have been taken again by then); otherwise any bucket, active and system ones included.
                    var archived = all.Where(bucket => bucket.Status == BucketStatus.Archived).ToList();
                    return new UnarchiveBucket(operation.Unallocated && archived.Count > 0
                        ? archived[operation.A % archived.Count].Id
                        : all.Count == 0 ? Guid.CreateVersion7() : all[operation.A % all.Count].Id);

                case Kind.SetHomeAccounts:
                    return HomeAccountsCommand(operation, all);

                case Kind.SetGoal:
                    return GoalCommand(operation, active, all);

                case Kind.SetPriority:
                    return PriorityCommand(operation, active, all);

                case Kind.SaveSettings:
                    // The time zone stays Warsaw (today depends on it); Fee 3 names an unknown one, which is refused.
                    return new SaveOwnerSettings(Currency.Pln, operation.Fee == 3 ? "Mars/Olympus" : "Europe/Warsaw", "pl-PL",
                        (Contracts.V1.Settings.RemainderPolicy)(operation.B % 4));

                case Kind.Rename:
                    return new RenameBucket(all.Count == 0 ? Guid.CreateVersion7() : all[operation.A % all.Count].Id, $"Bucket {operation.B % 6}");

                default:
                    // A repeat of an earlier successful command that has a client ID (CreateBucket or an entry).
                    var repeatable = succeeded.Where(command => command is CreateBucket or IBucketEntryCommand or AddTransfer or AddBorrow or AddRepayment or ReverseEntry
                        or CreatePlan or ChangePlanAmount or SetPlanEnd or PausePlan or ChangePlanPause or PausePlans or ChangePlanPauses or WaiveShortfall or SetBucketLimit or SetRepaymentPlan or AllocatePayment).ToList();
                    return repeatable.Count == 0
                        ? new CreateBucket(id, "Repeatable", Currency.Pln, Contract.BucketKind.Savings, null)
                        : repeatable[operation.A % repeatable.Count];
            }
        }

        // An allocation (B16). Usually (Fee 0 to 2) in the currency of an open loan, a running plan or a user's bucket, so lines to
        // them are common; otherwise any of the three. The source: from outside (Fee 0, and Fee 2 and 3 a third of the time), otherwise
        // (Fee 1) a savings bucket of the currency that holds money today, Unallocated included, or from outside when none does; Fee 2
        // and 3 take Unallocated of the currency or (B odd) a user's savings bucket of it, held money or not; Fee 3 sometimes any bucket.
        // The targets: open loans of the currency not lent by the source, plans that have not ended in active buckets of it, its active
        // user buckets and its Unallocated, never the source; the first line is usually a loan or a plan when there is one. Fee 3 adds
        // unknown plans and loans, every loan ever opened, every bucket and Unallocated of another currency, and may repeat a target.
        // Fee 0 and 1 send what the preview proposes for a payment within the source's money (lines it brings to zero dropped) and the
        // remainder to Unallocated when it is not a target yet, so they are accepted often. Every second one of them (OtherUnits odd) takes
        // the automatic proposal instead, half of the time without lines of its own, with what it preselects, dated today and without a
        // raise: it must be accepted. Fee 2 sends the requests as they are
        // (prepayments, repayments above what is outstanding, lines above a limit); Fee 3 may also miss the sum by a cent either way. A third of
        // the plan and bucket lines carry a raise to what their bucket holds plus its lines (one per bucket).
        private AllocatePayment Allocation(Operation operation, DateOnly occurredOn, List<Bucket> active, IReadOnlyList<Bucket> all)
        {
            var state = BudgetState.Replay(all, budget.Journal, Today);
            var running = state.Plans.Where(plan => state.StandingOf(plan).Status != PlanStatus.Ended && active.Exists(bucket => bucket.BucketId == plan.BucketId)).ToList();
            var open = state.Loans.Where(loan => loan.Status == LoanStatus.Open).ToList();
            List<Currency> used = [.. open.Select(loan => loan.Principal.Currency), .. running.Select(plan => plan.Currency),
                .. active.Where(bucket => bucket.SystemRole == BucketSystemRole.None).Select(bucket => bucket.Currency)];
            var owed = used.Count - active.Count(bucket => bucket.SystemRole == BucketSystemRole.None);
            var currency = operation.Fee < 3 && owed > 0 && operation.A % 3 != 0 ? used[operation.A % owed]
                : operation.Fee < 3 && used.Count > 0 ? used[operation.A % used.Count]
                : Currencies[operation.A % 3];
            Guid? fromBucket = null;
            Currency? fromUnallocated = null;
            if (operation.Fee == 1)
            {
                var funded = active.Where(bucket => bucket.Currency == currency && bucket.Kind == BucketKind.Savings && state.BalanceOf(bucket.BucketId).Available.Amount > 0m).ToList();
                if (funded.Count > 0)
                {
                    var picked = funded[operation.B % funded.Count];
                    if (picked.SystemRole == BucketSystemRole.Unallocated && operation.B % 2 == 0)
                    {
                        fromUnallocated = currency;
                    }
                    else
                    {
                        fromBucket = picked.Id;
                    }
                }
            }
            else if (operation.Fee >= 2 && operation.B % 3 != 0)
            {
                var savings = active.Where(bucket => bucket.Currency == currency && bucket.Kind == BucketKind.Savings && bucket.SystemRole == BucketSystemRole.None).ToList();
                if (operation.B % 2 == 1 && savings.Count > 0)
                {
                    fromBucket = savings[operation.A % savings.Count].Id;
                }
                else
                {
                    fromUnallocated = currency;
                }

                if (operation.Fee == 3 && operation.B % 5 == 0 && all.Count > 0)
                {
                    (fromBucket, fromUnallocated) = (all[operation.A % all.Count].Id, null);
                }
            }

            var source = fromBucket is { } sourceId ? all.First(bucket => bucket.Id == sourceId)
                : fromUnallocated is { } sourceCurrency ? all.FirstOrDefault(bucket => bucket.SystemRole == BucketSystemRole.Unallocated && bucket.Currency == sourceCurrency)
                : null;
            bool IsSource(Guid bucket) => source?.Id == bucket;

            var targets = new List<(Guid? Plan, Guid? Loan, Guid? Bucket, Currency? Unallocated)>();
            targets.AddRange(open.Where(loan => loan.Principal.Currency == currency && loan.LenderBucketId.Value != fromBucket)
                .Select(loan => ((Guid?)null, (Guid?)loan.LoanId.Value, (Guid?)null, (Currency?)null)));
            targets.AddRange(running.Where(plan => plan.Currency == currency && !IsSource(plan.BucketId.Value))
                .Select(plan => ((Guid?)plan.PlanId.Value, (Guid?)null, (Guid?)null, (Currency?)null)));
            var preferred = targets.Count;
            targets.AddRange(active.Where(bucket => bucket.Currency == currency && bucket.SystemRole == BucketSystemRole.None && !IsSource(bucket.Id))
                .Select(bucket => ((Guid?)null, (Guid?)null, (Guid?)bucket.Id, (Currency?)null)));
            if (fromUnallocated != currency && !(source is { SystemRole: BucketSystemRole.Unallocated } && source.Currency == currency))
            {
                targets.Add((null, null, null, currency));
            }

            if (targets.Count == 0)
            {
                // Nothing to pay from the source (no other bucket of the currency): new money into Unallocated instead.
                (fromBucket, fromUnallocated, source) = (null, null, null);
                targets.Add((null, null, null, currency));
            }

            if (operation.Fee == 3)
            {
                targets.Add((Guid.CreateVersion7(), null, null, null));
                targets.Add((null, Guid.CreateVersion7(), null, null));
                targets.AddRange(budget.Journal.OfType<Borrow>().Select(borrow => ((Guid?)null, (Guid?)borrow.Id, (Guid?)null, (Currency?)null)));
                targets.AddRange(all.Select(bucket => ((Guid?)null, (Guid?)null, (Guid?)bucket.Id, (Currency?)null)));
                targets.Add((null, null, null, Currencies[(operation.A + 1) % 3]));
            }

            var count = 1 + (int)(operation.OtherUnits % 4);
            var picks = new List<(Guid? Plan, Guid? Loan, Guid? Bucket, Currency? Unallocated)>();
            for (var index = 0; index < count; index++)
            {
                var target = index == 0 && preferred > 0 && operation.B % 4 != 0 ? targets[operation.B % preferred] : targets[(operation.B + (7 * index)) % targets.Count];
                if (operation.Fee == 3 || !picks.Contains(target))
                {
                    picks.Add(target);
                }
            }

            var requested = picks.Select((target, index) => (Target: target, Amount: ((operation.OtherUnits * (index + 1)) % 30_000 + 1) / 100m)).ToList();
            var asProposed = false;
            if (operation.Fee <= 1)
            {
                var payment = operation.Units / 100m;
                if (source is not null && state.BalanceOf(source.BucketId).Available.Amount is var held && held < payment)
                {
                    payment = Math.Max(0.01m, held);
                }

                var query = new PreviewAllocation(
                    Money.From(payment, currency),
                    [.. requested.Select(line => new PreviewAllocationLine(Money.From(line.Amount, currency), line.Target.Plan, line.Target.Loan, line.Target.Bucket, line.Target.Unallocated))],
                    fromBucket,
                    fromUnallocated);
                var proposal = Preview(query);
                if (operation.OtherUnits % 2 == 1
                    && Ask(query with { Mode = AllocationMode.Automatic, Lines = operation.OtherUnits % 4 == 1 ? [] : query.Lines }) is { IsSuccess: true } automatic
                    && AsProposed(automatic.Value) is { Count: > 0 } proposedLines)
                {
                    requested = proposedLines;
                    asProposed = true;
                }
                else if (proposal.IsSuccess)
                {
                    var proposed = requested.Zip(proposal.Value.Lines, (line, dto) => (line.Target, dto.Proposed.Amount)).Where(line => line.Amount > 0m).ToList();
                    var remainder = proposal.Value.Remainder.Amount;
                    (Guid?, Guid?, Guid?, Currency?) toUnallocated = (null, null, null, currency);
                    if (remainder > 0m && targets.Contains(toUnallocated) && !proposed.Exists(line => line.Target == toUnallocated))
                    {
                        proposed.Add((toUnallocated, remainder));
                    }

                    if (proposed.Count > 0)
                    {
                        requested = proposed;
                    }
                }
            }

            var raised = new HashSet<Guid>();
            var lines = requested.Select((line, index) =>
            {
                RaiseLimit? raise = null;
                var bucket = line.Target.Bucket ?? (line.Target.Plan is { } plan ? state.FindPlan(PlanId.From(plan))?.BucketId.Value : null);
                if (operation.Fee < 3 && !asProposed && (operation.OtherUnits + index) % 3 == 0 && bucket is { } raisedBucket && all.Any(candidate => candidate.Id == raisedBucket && candidate.SystemRole == BucketSystemRole.None)
                    && raised.Add(raisedBucket))
                {
                    var into = requested.Where(other => (other.Target.Bucket ?? (other.Target.Plan is { } otherPlan ? state.FindPlan(PlanId.From(otherPlan))?.BucketId.Value : null)) == raisedBucket).Sum(other => other.Amount);
                    raise = new RaiseLimit(Derived(operation.IdSeed, (byte)(20 + index)), Money.From(state.BalanceOf(BucketId.From(raisedBucket)).NetContributed.Amount + into, currency));
                }

                return new AllocationLine(Derived(operation.IdSeed, (byte)(2 + index)), Money.From(line.Amount, currency), line.Target.Plan, line.Target.Loan, line.Target.Bucket, line.Target.Unallocated, raise);
            }).ToList();

            var sum = lines.Sum(line => line.Amount.Amount);
            var amount = operation.Fee != 3 ? sum : operation.B % 4 == 0 ? sum + 0.01m : operation.B % 4 == 1 && sum > 0.01m ? sum - 0.01m : sum;
            if (asProposed)
            {
                confirmedAsProposed.Add(Derived(operation.IdSeed, 1));
            }

            return new AllocatePayment(Derived(operation.IdSeed, 1), Money.From(amount, currency), operation.Fee == 0 || asProposed ? Today : occurredOn, lines, fromBucket, fromUnallocated, null, []);
        }

        // The preview of the very request a command sends (its lines without raises).
        private Result<Contracts.V1.Allocations.AllocationPreviewDto> Preview(AllocatePayment command) =>
            Preview(new PreviewAllocation(
                command.Amount,
                [.. command.Lines.Select(line => new PreviewAllocationLine(line.Amount, line.PlanId, line.LoanId, line.BucketId, line.Unallocated))],
                command.FromBucketId,
                command.FromUnallocated));

        // The preview of an allocation, with invariant 9 checked on every answer: asked twice, the same answer; the lines and the
        // remainder sum exactly to the payment; no line above what it asked, a plan line not above the plan's due now, a loan line not above
        // the loan's outstanding principal, and the lines to a limited bucket not above its room today, the last three computed here
        // from the journal. The same request is then previewed automatically (CheckAutomatic).
        private Result<Contracts.V1.Allocations.AllocationPreviewDto> Preview(PreviewAllocation query)
        {
            var answer = Ask(query);
            var again = Ask(query);
            CheckAutomatic(query, answer);
            if (answer.IsFailed)
            {
                again.Errors.Select(error => error.Message).ShouldBe(answer.Errors.Select(error => error.Message));
                return answer;
            }

            var preview = answer.Value;
            again.Value.Lines.Select(line => line with { Loans = null }).ShouldBe(preview.Lines.Select(line => line with { Loans = null }));
            again.Value.Lines.Select(Items).ShouldBe(preview.Lines.Select(Items));
            again.Value.Remainder.ShouldBe(preview.Remainder);
            (preview.Lines.Sum(line => line.Proposed.Amount) + preview.Remainder.Amount).ShouldBe(query.Amount.Amount, "invariant 9: the split does not sum to the payment");
            preview.Remainder.Amount.ShouldBeGreaterThanOrEqualTo(0m);
            preview.Lines.ShouldAllBe(line => line.Proposed.Amount >= 0m && line.Proposed.Amount <= line.Requested.Amount);

            var journal = budget.Journal.ToList();
            var reversed = BudgetState.ReversedEntryIds(journal);
            var effective = ReplayOrder.Sort(journal.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id))).ToList();
            foreach (var line in preview.Lines.Where(line => line.LoanId is not null))
            {
                var principal = effective.OfType<Borrow>().Single(borrow => borrow.Id == line.LoanId).Principal.Amount;
                var repaid = effective.OfType<Repayment>().Where(repayment => repayment.LoanId.Value == line.LoanId).Sum(repayment => repayment.Amount.Amount);
                line.Proposed.Amount.ShouldBeLessThanOrEqualTo(principal - repaid);
            }

            // A plan line: at most the plan's due now, from the independent walk (accrued through the current month, limit cap
            // included, minus the linked contributions and the effective waivers), as the plan reads are checked.
            var planLines = preview.Lines.Where(line => line.PlanId is not null).ToList();
            if (planLines.Count > 0)
            {
                var accruals = Accruals(effective, CurrentMonth);
                foreach (var line in planLines)
                {
                    var planId = PlanId.From(line.PlanId!.Value);
                    var accrued = accruals.Where(pair => pair.Key.Plan == planId.Value).Sum(pair => pair.Value);
                    var (contributed, waived, _) = CreditOf(accruals, effective, planId);
                    line.Proposed.Amount.ShouldBeLessThanOrEqualTo(Math.Max(0m, accrued - contributed - waived), $"plan line above the due of plan {planId}");
                }
            }

            var planBuckets = effective.OfType<PlanCreated>().ToDictionary(created => created.Id, created => created.BucketId);
            foreach (var group in preview.Lines.Where(line => line.BucketId is not null || line.PlanId is not null)
                .GroupBy(line => line.BucketId is { } bucket ? BucketId.From(bucket) : planBuckets[line.PlanId!.Value]))
            {
                if (LimitOn(effective, group.Key, Today) is { } limit)
                {
                    var held = effective.SelectMany(NetChanges).Where(change => change.Bucket == group.Key).Sum(change => change.Change);
                    group.Sum(line => line.Proposed.Amount).ShouldBeLessThanOrEqualTo(Math.Max(0m, limit - held));
                }
            }

            return answer;
        }

        // A line's per-loan items as one comparable string (a list inside a record has no value equality), "-" when it has none.
        private static string Items(Contracts.V1.Allocations.AllocationPreviewLineDto line) =>
            line.Loans is null ? "-" : string.Join(";", line.Loans.Select(item => $"{item.LoanId}:{item.Proposed.Amount}"));

        // A preview the model sent that was refused, standing for the command the owner could not confirm (plan 2 step 12): it writes nothing.
        private sealed record RefusedPreview(IError Error);

        // A preview that answered but left nothing to confirm: the operation is skipped, counted neither as accepted nor as refused.
        private sealed record NothingToConfirm;

        // An allocation with a line to all loans of a lender (plan 2 C13, step 12): previewed, and when the preview answers, its items
        // above zero are confirmed as ordinary loan lines of AllocatePayment (with the lines before them as proposed, and the remainder to
        // Unallocated when that is possible); a refused preview is the refusal the owner would see. Usually (Fee 0 to 2) the lender is a
        // bucket with an open loan (any bucket when none has one, so that the line capped to zero is also confirmed); Fee 1 pays from a savings bucket that holds money, Fee 2 half the time from Unallocated; Fee 3 takes
        // any bucket or an unknown one as the lender, may pay from the lender itself, name another currency, or add a loan line of the
        // lender (a duplicate). The items are checked here against the journal without the handler's code: the open loans of the lender,
        // largest outstanding first, in the order of their borrows at a tie, the shares summing exactly to the line's proposal, none above
        // its loan, each less than one minor unit below and at most one above its exact proportional share, and the proposal capped at
        // the total outstanding.
        private object AllocationOfLoans(Operation operation, DateOnly occurredOn, List<Bucket> active, IReadOnlyList<Bucket> all)
        {
            var state = BudgetState.Replay(all, budget.Journal, Today);
            var openLoans = state.Loans.Where(loan => loan.Status == LoanStatus.Open).ToList();
            var lenders = openLoans.Select(loan => loan.LenderBucketId.Value).Distinct().ToList();
            var several = lenders.Where(candidate => openLoans.Count(loan => loan.LenderBucketId.Value == candidate) > 1).ToList();
            if (several.Count > 0 && operation.A % 4 != 0)
            {
                lenders = several;
            }

            var lender = operation.Fee < 3 && lenders.Count > 0 ? lenders[operation.A % lenders.Count]
                : all.Count > 0 && (operation.Fee < 3 || operation.B % 2 == 0) ? all[operation.A % all.Count].Id
                : Guid.CreateVersion7();
            var lenderBucket = all.FirstOrDefault(bucket => bucket.Id == lender);
            var currency = lenderBucket is not null && operation.B % 7 != 0 ? lenderBucket.Currency : Currencies[operation.A % 3];

            Guid? fromBucket = null;
            Currency? fromUnallocated = null;
            var payment = operation.Units / 100m;
            if (operation.Fee == 1)
            {
                var funded = active.Where(bucket => bucket.Currency == currency && bucket.Kind == BucketKind.Savings && bucket.SystemRole == BucketSystemRole.None
                    && bucket.Id != lender && state.BalanceOf(bucket.BucketId).Available.Amount > 0m).ToList();
                if (funded.Count > 0)
                {
                    var picked = funded[operation.B % funded.Count];
                    fromBucket = picked.Id;
                    payment = Math.Max(0.01m, Math.Min(payment, state.BalanceOf(picked.BucketId).Available.Amount));
                }
            }
            else if (operation.Fee == 2 && operation.B % 2 == 0)
            {
                fromUnallocated = currency;
            }
            else if (operation.Fee == 3 && lenderBucket is not null && operation.B % 3 != 0)
            {
                fromBucket = lender;
            }

            var lines = new List<PreviewAllocationLine>();
            var before = active.Where(bucket => bucket.Currency == currency && bucket.SystemRole == BucketSystemRole.None && bucket.Id != lender && bucket.Id != fromBucket).ToList();
            if (operation.OtherUnits % 3 == 0 && before.Count > 0)
            {
                lines.Add(new PreviewAllocationLine(Money.From((operation.OtherUnits % 5_000 + 1) / 100m, currency), BucketId: before[operation.B % before.Count].Id));
            }

            lines.Add(new PreviewAllocationLine(Money.From((operation.OtherUnits * 7 % 300_000 + 1) / 100m, currency), LoansOfBucketId: lender));
            if (operation.Fee == 3 && operation.B % 5 == 0 && state.Loans.FirstOrDefault(loan => loan.LenderBucketId.Value == lender && loan.Status == LoanStatus.Open) is { } own)
            {
                lines.Add(new PreviewAllocationLine(Money.From(0.01m, currency), LoanId: own.LoanId.Value));
            }

            var answer = Preview(new PreviewAllocation(Money.From(payment, currency), lines, fromBucket, fromUnallocated));
            if (answer.IsFailed)
            {
                return new RefusedPreview(answer.Errors[0]);
            }

            var preview = answer.Value;
            var itemsLine = preview.Lines.Single(line => line.LoansOfBucketId is not null);
            CheckExpandedLoans(itemsLine, lender);

            var confirmed = new List<AllocationLine>();
            for (var index = 0; index < lines.Count; index++)
            {
                var dto = preview.Lines[index];
                if (dto.Loans is { } items)
                {
                    confirmed.AddRange(items.Where(item => item.Proposed.Amount > 0m)
                        .Select(item => new AllocationLine(Derived(operation.IdSeed, (byte)(2 + confirmed.Count)), item.Proposed, null, item.LoanId, null, null)));
                }
                else if (dto.Proposed.Amount > 0m)
                {
                    confirmed.Add(new AllocationLine(Derived(operation.IdSeed, (byte)(2 + confirmed.Count)), dto.Proposed, dto.PlanId, dto.LoanId, dto.BucketId, dto.Unallocated));
                }
            }

            var sourceIsUnallocated = fromUnallocated == currency || (fromBucket is { } sourceId && all.Any(bucket => bucket.Id == sourceId && bucket.SystemRole == BucketSystemRole.Unallocated));
            var amount = confirmed.Sum(line => line.Amount.Amount);
            if (preview.Remainder.Amount > 0m && !sourceIsUnallocated)
            {
                confirmed.Add(new AllocationLine(Derived(operation.IdSeed, (byte)(2 + confirmed.Count)), preview.Remainder, null, null, null, currency));
                amount += preview.Remainder.Amount;
            }

            return confirmed.Count == 0
                ? new NothingToConfirm()
                : new AllocatePayment(Derived(operation.IdSeed, 1), Money.From(amount, currency), occurredOn, confirmed, fromBucket, fromUnallocated, null, []);
        }

        // The expanded line of a preview, against the journal alone (plan 2 C13).
        private void CheckExpandedLoans(Contracts.V1.Allocations.AllocationPreviewLineDto line, Guid lender)
        {
            var journal = budget.Journal.ToList();
            var reversed = BudgetState.ReversedEntryIds(journal);
            var effective = ReplayOrder.Sort(journal.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id))).ToList();
            var open = effective.OfType<Borrow>().Where(borrow => borrow.LenderBucketId.Value == lender)
                .Select(borrow => (Loan: borrow.Id, Outstanding: borrow.Principal.Amount - effective.OfType<Repayment>().Where(repayment => repayment.LoanId.Value == borrow.Id).Sum(repayment => repayment.Amount.Amount)))
                .Where(loan => loan.Outstanding > 0m)
                .OrderByDescending(loan => loan.Outstanding)
                .ToList();
            var total = open.Sum(loan => loan.Outstanding);
            var items = line.Loans.ShouldNotBeNull();

            items.Select(item => item.LoanId).ShouldBe(open.Select(loan => loan.Loan));
            items.Sum(item => item.Proposed.Amount).ShouldBe(line.Proposed.Amount, "the items do not sum to the line");
            line.Proposed.Amount.ShouldBeLessThanOrEqualTo(total);
            if (line.Requested.Amount > total)
            {
                line.CappedBy.ShouldNotBeNull();
            }

            for (var index = 0; index < open.Count; index++)
            {
                items[index].Proposed.Amount.ShouldBeInRange(0m, open[index].Outstanding);
                // Less than one unit below and at most one unit above the exact share: C13 gives the units left after the cut largest
                // outstanding first, also to a loan whose exact share is whole.
                var deviation = (items[index].Proposed.Amount * total) - (line.Proposed.Amount * open[index].Outstanding);
                deviation.ShouldBeGreaterThan(-0.01m * total);
                deviation.ShouldBeLessThanOrEqualTo(0.01m * total);
            }
        }

        // The preview and the command share their rules (B16): a request the preview refused for a reason other than the source's
        // funds (the command leaves those to invariant 1), sent without raises and with lines that sum to the payment, is refused by the
        // command with the same first code.
        private static void CheckSameRefusal(AllocatePayment command, Result<Contracts.V1.Allocations.AllocationPreviewDto> preview, Result result)
        {
            var code = ((Shared.Kernel.Results.AppError)preview.Errors[0]).Code;
            if (code == Domain.BudgetErrorCodes.BucketInsufficientFunds || command.Lines.Any(line => line.RaiseLimit is not null)
                || command.Lines.Sum(line => line.Amount.Amount) != command.Amount.Amount)
            {
                return;
            }

            result.IsFailed.ShouldBeTrue($"the preview refused with {code}, the command was accepted");
            ((Shared.Kernel.Results.AppError)result.Errors[0]).Code.ShouldBe(code);
        }

        // The entries an accepted allocation wrote, checked against its lines without the handler's code (B16): one per line in order,
        // each line's raise right after it; from outside a deposit (linked to a plan line's plan) or a repayment without a source, from a
        // bucket a transfer of the same amount on both sides without a fee or a repayment from it; every entry with the group and date;
        // and the lines sum exactly to the payment (invariant 9).
        private void CheckAllocationWritten(AllocatePayment command, List<JournalEntry> journalBefore, List<JournalEntry> written)
        {
            command.Lines.Sum(line => line.Amount.Amount).ShouldBe(command.Amount.Amount);
            written.Select(entry => entry.Id).ShouldBe(command.Lines.SelectMany(line => line.RaiseLimit is { } raise ? new[] { line.Id, raise.Id } : [line.Id]));
            written.ShouldAllBe(entry => entry.GroupId == command.GroupId && entry.OccurredOn == command.OccurredOn);

            BucketId UnallocatedOf(Currency currency) => budget.Buckets.Single(bucket => bucket.SystemRole == BucketSystemRole.Unallocated && bucket.Currency == currency).BucketId;
            BucketId? source = command.FromBucketId is { } from ? BucketId.From(from) : command.FromUnallocated is { } currency ? UnallocatedOf(currency) : null;
            var index = 0;
            foreach (var line in command.Lines)
            {
                var entry = written[index++];
                if (line.LoanId is { } loan)
                {
                    var repayment = entry.ShouldBeOfType<Repayment>();
                    (repayment.LoanId.Value, repayment.Amount, repayment.FromBucketId).ShouldBe((loan, line.Amount, source));
                    continue;
                }

                var receiving = line.PlanId is { } plan ? journalBefore.OfType<PlanCreated>().Single(created => created.Id == plan).BucketId
                    : line.BucketId is { } bucket ? BucketId.From(bucket)
                    : UnallocatedOf(line.Unallocated!);
                if (source is null)
                {
                    var deposit = entry.ShouldBeOfType<Deposit>();
                    (deposit.BucketId, deposit.Amount, deposit.PlanId?.Value).ShouldBe((receiving, line.Amount, line.PlanId));
                }
                else
                {
                    var transfer = entry.ShouldBeOfType<Transfer>();
                    (transfer.FromBucketId, transfer.ToBucketId, transfer.FromAmount, transfer.ToAmount, transfer.Fee, transfer.PlanId?.Value)
                        .ShouldBe((source.Value, receiving, line.Amount, line.Amount, (Money?)null, line.PlanId));
                }

                if (line.RaiseLimit is { } raise)
                {
                    var changed = written[index++].ShouldBeOfType<LimitChanged>();
                    (changed.BucketId, changed.Limit).ShouldBe((receiving, (Money?)raise.Limit));
                }
            }

            written.Count.ShouldBe(index);
        }

        // A target: one of the active buckets, or Unallocated of a currency (also when there is no bucket yet).
        private static (Guid? BucketId, Currency? Unallocated, Currency Currency) Target(bool unallocated, int index, List<Bucket> active)
        {
            if (unallocated || active.Count == 0)
            {
                var currency = Currencies[index % 3];
                return (null, currency, currency);
            }

            var bucket = active[index % active.Count];
            return (bucket.Id, null, bucket.Currency);
        }

        // Another version 7 UUID from the same seed (a raise's entry, a group), different from the command's own ID.
        private static Guid Derived(Guid seed, byte salt)
        {
            var bytes = seed.ToByteArray(bigEndian: true);
            bytes[0] ^= salt;
            bytes[15] ^= salt;
            return Version7(new Guid(bytes, bigEndian: true));
        }

        // A version 7 UUID derived from a generated GUID, so a failing case can be replayed from its seed.
        private static Guid Version7(Guid seed)
        {
            var bytes = seed.ToByteArray(bigEndian: true);
            bytes[6] = (byte)((bytes[6] & 0x0F) | 0x70);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes, bigEndian: true);
        }

        // The handlers run against memory, so they have finished when they return.
        private static T Wait<T>(ValueTask<T> answer) => answer.AsTask().GetAwaiter().GetResult();

        private Result Send(object command)
        {
            var loader = new BudgetStateLoader(budget, budget);
            var writer = new JournalWriter(loader, budget, owner, clock);
            var entries = new BucketEntryWriter(loader, budget, owner, clock);
            var cancellation = TestContext.Current.CancellationToken;

            return (command switch
            {
                SaveOwnerSettings save => new SaveOwnerSettingsHandler(loader, budget, owner, clock).Handle(save, cancellation),
                CreateBucket create => new CreateBucketHandler(loader, budget, owner).Handle(create, cancellation),
                RenameBucket rename => new RenameBucketHandler(loader, budget).Handle(rename, cancellation),
                SetBucketHomeAccounts homeAccounts => new SetBucketHomeAccountsHandler(loader, budget, budget.Accounts).Handle(homeAccounts, cancellation),
                SetBucketGoal goal => new SetBucketGoalHandler(loader, budget, clock).Handle(goal, cancellation),
                SetBucketPriority priority => new SetBucketPriorityHandler(loader, budget).Handle(priority, cancellation),
                ArchiveBucket archive => new ArchiveBucketHandler(loader, budget, clock).Handle(archive, cancellation),
                UnarchiveBucket unarchive => new UnarchiveBucketHandler(loader, budget).Handle(unarchive, cancellation),
                AddOpeningBalance opening => new AddOpeningBalanceHandler(entries).Handle(opening, cancellation),
                AddDeposit deposit => new AddDepositHandler(entries).Handle(deposit, cancellation),
                AddSpend spend => new AddSpendHandler(entries).Handle(spend, cancellation),
                AddAdjustment adjustment => new AddAdjustmentHandler(entries).Handle(adjustment, cancellation),
                AddBorrow borrow => new AddBorrowHandler(writer).Handle(borrow, cancellation),
                AddRepayment repayment => new AddRepaymentHandler(writer).Handle(repayment, cancellation),
                AddTransfer transfer => new AddTransferHandler(writer).Handle(transfer, cancellation),
                CreatePlan plan => new CreatePlanHandler(writer).Handle(plan, cancellation),
                ChangePlanAmount change => new ChangePlanAmountHandler(writer).Handle(change, cancellation),
                SetPlanEnd end => new SetPlanEndHandler(writer).Handle(end, cancellation),
                PausePlan pause => new PausePlanHandler(writer).Handle(pause, cancellation),
                ChangePlanPause change => new ChangePlanPauseHandler(writer).Handle(change, cancellation),
                PausePlans pauses => new PausePlansHandler(writer).Handle(pauses, cancellation),
                ChangePlanPauses changes => new ChangePlanPausesHandler(writer).Handle(changes, cancellation),
                WaiveShortfall waive => new WaiveShortfallHandler(writer).Handle(waive, cancellation),
                SetBucketLimit limit => new SetBucketLimitHandler(writer).Handle(limit, cancellation),
                SetRepaymentPlan schedule => new SetRepaymentPlanHandler(writer).Handle(schedule, cancellation),
                AllocatePayment allocation => new AllocatePaymentHandler(writer).Handle(allocation, cancellation),
                RefusedPreview refused => ValueTask.FromResult(Result.Fail(refused.Error)),
                ReverseEntry reverse => new ReverseEntryHandler(writer, new JournalEntryDependencies()).Handle(reverse, cancellation),
                _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
            }).AsTask().GetAwaiter().GetResult();
        }
    }
}
