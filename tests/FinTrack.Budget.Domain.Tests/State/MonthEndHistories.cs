using CsCheck;
using FinTrack.Budget.Domain.Accounts;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// Random journals over about eight months for the month-end properties (plan 2 C6, step 6): deposits, spends, opening balances,
/// adjustments, transfers (also across currencies), borrows, repayments and their plans, contribution plans with versions, ends,
/// pauses of both modes, waivers and deposits and transfers linked to them, limits, observed balances and reversals. Every ID comes
/// from the generator, so a failing seed replays. An operation that needs something earlier in the history (a plan, a loan) and finds
/// nothing, or that an entry rule refuses, adds no entry. Today is 15 June 2026; entries are dated up to 240 days back.
/// </summary>
internal static class MonthEndHistories
{
    public static readonly DateOnly Today = new(2026, 6, 15);
    public static readonly YearMonth CurrentMonth = new(2026, 6);
    public static readonly YearMonth FirstMonth = new(2025, 9);

    public static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));

    public static readonly Bucket[] OwnerBuckets =
    [
        Bucket.Create(BucketId.From(Guid.Parse("01900000-0000-7000-8000-0000000000a1")), Owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value,
        Bucket.Create(BucketId.From(Guid.Parse("01900000-0000-7000-8000-0000000000a2")), Owner, "Holiday", Currency.Pln, BucketKind.Savings, null, []).Value,
        Bucket.Create(BucketId.From(Guid.Parse("01900000-0000-7000-8000-0000000000a3")), Owner, "Euro", Currency.Eur, BucketKind.Savings, null, []).Value,
    ];

    public static readonly Account[] Accounts =
    [
        Account.Create(AccountId.From(Guid.Parse("01900000-0000-7000-8000-0000000000b1")), Owner, "Main bank", Currency.Pln, AccountKind.Bank, []).Value,
        Account.Create(AccountId.From(Guid.Parse("01900000-0000-7000-8000-0000000000b2")), Owner, "Cash box", Currency.Eur, AccountKind.Cash, []).Value,
    ];

    public static readonly IReadOnlyList<AccountId> AccountIds = [.. Accounts.Select(account => account.AccountId)];

    /// <summary>One generated operation; its numbers are interpreted against the history built so far.</summary>
    public sealed record Op(int Kind, int A, int B, long Units, int DaysBack, bool Flag, Guid Id);

    private static readonly Gen<Op> Operations = Gen.Select(
        Gen.Int[0, 28], Gen.Int[0, 60], Gen.Int[0, 60], Gen.Long[1, 200_000], Gen.Int[0, 240], Gen.Bool, Gen.Guid,
        (kind, a, b, units, daysBack, flag, id) => new Op(kind, a, b, units, daysBack, flag, id));

    public static readonly Gen<Op[]> Histories = Operations.Array[1, 70];

    /// <summary>The kinds of entry a history has, for the check that the generator reaches them.</summary>
    public static string KindOf(JournalEntry entry) => entry.GetType().Name;

    private const int PauseSlots = 4;

    // Slot 0 starts nine months back; each slot is three months, so the pauses of one plan never overlap.
    private static YearMonth SlotStart(int slot) => CurrentMonth.AddMonths(-9 + (3 * slot));

    public static Bucket BucketOf(BucketId id) => OwnerBuckets.Single(bucket => bucket.BucketId == id);

    public static List<JournalEntry> Build(IReadOnlyList<Op> operations)
    {
        var entries = new List<JournalEntry>();
        var plans = new List<PlanCreated>();
        var pauses = new List<PlanPaused>();
        var slotsUsed = new Dictionary<PlanId, int>();
        var slotOf = new Dictionary<PauseId, int>();
        var loans = new List<Borrow>();
        var reversible = new List<JournalEntry>();
        var info = EntryInfo.None;
        var note = new EntryInfo("Agreed", [], EntrySource.Manual);

        for (var index = 0; index < operations.Count; index++)
        {
            var op = operations[index];
            var id = JournalEntryId.From(op.Id);
            var on = Today.AddDays(-op.DaysBack);
            var at = FakeClock.DefaultStart.AddSeconds(index);
            var bucket = OwnerBuckets[op.A % OwnerBuckets.Length];
            var amount = Math.Round(op.Units / 100m, 2);

            JournalEntry? entry = null;
            switch (op.Kind)
            {
                case <= 4:
                    var depositPlan = op.Flag && plans.Count > 0 ? plans[op.B % plans.Count] : null;
                    var target = depositPlan is null ? bucket : BucketOf(depositPlan.BucketId);
                    entry = Ok(Deposit.Create(id, Owner, target.BucketId, Money.From(amount, target.Currency), on, Today, info, at, depositPlan?.PlanId));
                    break;
                case <= 6:
                    entry = Ok(Spend.Create(id, Owner, bucket.BucketId, Money.From(amount, bucket.Currency), on, Today, info, at));
                    break;
                case 7:
                    entry = Ok(OpeningBalance.Create(id, Owner, bucket.BucketId, Money.From(amount, bucket.Currency), on, Today, info, at));
                    break;
                case 8:
                    entry = Ok(Adjustment.Create(id, Owner, bucket.BucketId, Money.From(amount, bucket.Currency),
                        op.Flag ? AdjustmentDirection.Increase : AdjustmentDirection.Decrease, on, Today, new EntryInfo("Counted", [], EntrySource.Manual), at));
                    break;
                case <= 11:
                    var transferPlan = op.Flag && plans.Count > 0 ? plans[op.B % plans.Count] : null;
                    var to = transferPlan is null ? OwnerBuckets[op.B % OwnerBuckets.Length] : BucketOf(transferPlan.BucketId);
                    var source = OwnerBuckets[(Array.IndexOf(OwnerBuckets, to) + 1 + (op.A % 2)) % OwnerBuckets.Length];
                    var received = source.Currency == to.Currency ? amount : Math.Max(0.01m, Math.Round(amount / 2m, 2));
                    entry = Ok(Transfer.Create(id, Owner, source.BucketId, to.BucketId, Money.From(amount, source.Currency), Money.From(received, to.Currency), null, on, Today, info, at, transferPlan?.PlanId));
                    break;
                case 12:
                    var into = op.Flag ? OwnerBuckets.FirstOrDefault(other => other != bucket && other.Currency == bucket.Currency) : null;
                    var borrow = Ok(Borrow.Create(id, Owner, bucket.BucketId, Money.From(amount, bucket.Currency), into?.BucketId, on, Today, info, at));
                    if (borrow is not null)
                    {
                        loans.Add(borrow);
                    }

                    entry = borrow;
                    break;
                case 13 when loans.Count > 0:
                    var loan = loans[op.B % loans.Count];
                    var payer = op.Flag ? OwnerBuckets.FirstOrDefault(other => other.Currency == loan.Principal.Currency) : null;
                    entry = Ok(Repayment.Create(id, Owner, loan.LoanId, Money.From(amount, loan.Principal.Currency), payer?.BucketId, on, Today, info, at));
                    break;
                case 14 when loans.Count > 0:
                    var scheduled = loans[op.B % loans.Count];
                    entry = Ok(RepaymentPlanChanged.Create(id, Owner, scheduled.LoanId, Money.From(amount, scheduled.Principal.Currency), CurrentMonth.AddMonths(-(op.A % 8)), on, Today, info, at));
                    break;
                case >= 15 and <= 17:
                    var validFrom = CurrentMonth.AddMonths(-(op.A % 8));
                    var created = Ok(PlanCreated.Create(id, Owner, bucket.BucketId, Money.From(amount, bucket.Currency), validFrom, op.Flag ? validFrom.AddMonths(op.B % 10) : null, on, Today, info, at));
                    if (created is not null)
                    {
                        plans.Add(created);
                    }

                    entry = created;
                    break;
                case 18 when plans.Count > 0:
                    var changed = plans[op.B % plans.Count];
                    entry = Ok(PlanAmountChanged.Create(id, Owner, changed.PlanId, Money.From(amount, changed.Amount.Currency), CurrentMonth.AddMonths(-(op.A % 8)), on, Today, info, at));
                    break;
                case 19 when plans.Count > 0:
                    var ended = plans[op.B % plans.Count];
                    entry = Ok(PlanEndChanged.Create(id, Owner, ended.PlanId, op.Flag ? ended.ValidFrom.AddMonths(op.A % 12) : null, on, Today, info, at));
                    break;
                case >= 20 and <= 21 when plans.Count > 0:
                    // A plan's pauses never overlap (B10): each takes the next slot of three months, only the last may be open.
                    var paused = plans[op.B % plans.Count];
                    var newSlot = slotsUsed.GetValueOrDefault(paused.PlanId);
                    if (newSlot >= PauseSlots)
                    {
                        break;
                    }

                    var pauseFrom = SlotStart(newSlot).AddMonths(op.A % 2);
                    var pause = Ok(PlanPaused.Create(id, Owner, paused.PlanId, pauseFrom, newSlot == PauseSlots - 1 && op.Flag ? null : pauseFrom.AddMonths(op.B % 2), op.B % 2 == 0 ? PauseMode.Skip : PauseMode.Shift, on, Today, info, at));
                    if (pause is not null)
                    {
                        pauses.Add(pause);
                        slotsUsed[paused.PlanId] = newSlot + 1;
                        slotOf[pause.PauseId] = newSlot;
                    }

                    entry = pause;
                    break;
                case 22 when pauses.Count > 0:
                    var moved = pauses[op.B % pauses.Count];
                    var movedSlot = slotOf[moved.PauseId];
                    var movedFrom = SlotStart(movedSlot).AddMonths(op.A % 2);
                    entry = Ok(PlanPauseChanged.Create(id, Owner, moved.PauseId, movedFrom, movedSlot == PauseSlots - 1 && op.Flag ? null : movedFrom.AddMonths(op.B % 2), op.A % 2 == 0 ? PauseMode.Skip : PauseMode.Shift, on, Today, info, at));
                    break;
                case >= 23 and <= 24 when plans.Count > 0:
                    var waived = plans[op.B % plans.Count];
                    entry = Ok(ShortfallWaived.Create(id, Owner, waived.PlanId, Money.From(amount, waived.Amount.Currency), on, Today, note, at));
                    break;
                case 25:
                    entry = Ok(LimitChanged.Create(id, Owner, bucket.BucketId, op.B % 5 == 0 ? null : Money.From(Math.Round(op.Units / 20m, 2), bucket.Currency), on, Today, info, at));
                    break;
                case 26:
                    var account = Accounts[op.A % Accounts.Length];
                    entry = Ok(BalanceObserved.Create(id, Owner, account, Money.From(amount, account.Currency), on, Today, info, at));
                    break;
                case >= 27 when reversible.Count > 0:
                    var reversed = reversible[op.A % reversible.Count];
                    entry = Ok(Reversal.Create(id, Owner, reversed.EntryId, on, Today, info, at));
                    if (entry is not null)
                    {
                        reversible.Remove(reversed);
                    }

                    break;
            }

            if (entry is null)
            {
                continue;
            }

            entries.Add(entry);
            if (entry is not Reversal)
            {
                reversible.Add(entry);
            }
        }

        return entries;
    }

    private static T? Ok<T>(Result<T> result)
        where T : class =>
        result.IsSuccess ? result.Value : null;
}
