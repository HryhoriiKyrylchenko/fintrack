using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using BorrowEntry = FinTrack.Budget.Domain.Journal.Borrow;
using DepositEntry = FinTrack.Budget.Domain.Journal.Deposit;
using SpendEntry = FinTrack.Budget.Domain.Journal.Spend;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// Builds limits, money entries and plans for the limit tests (plan 1b B12), each recorded a little later than the one before so the
/// replay order of one date is the order they are built in. Cushion and Holiday are PLN savings buckets, Shares a PLN investment
/// bucket, Euro a EUR savings bucket. Invented numbers only.
/// </summary>
internal sealed class LimitJournal(DateOnly today)
{
    public static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));

    private int recorded;

    public DateOnly Today { get; } = today;

    public Bucket Cushion { get; } = Bucket.Create(BucketId.From(Guid.CreateVersion7()), Owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value;

    public Bucket Holiday { get; } = Bucket.Create(BucketId.From(Guid.CreateVersion7()), Owner, "Holiday", Currency.Pln, BucketKind.Savings, null, []).Value;

    public Bucket Shares { get; } = Bucket.Create(BucketId.From(Guid.CreateVersion7()), Owner, "Shares", Currency.Pln, BucketKind.Investment, InvestmentProfile.RealValueAssets, []).Value;

    public Bucket Euro { get; } = Bucket.Create(BucketId.From(Guid.CreateVersion7()), Owner, "Euro", Currency.Eur, BucketKind.Savings, null, []).Value;

    public static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    public static Money Eur(decimal amount) => Money.From(amount, Currency.Eur);

    public static YearMonth Month(int year, int month) => new(year, month);

    public BudgetState Replay(params JournalEntry[] journal) => BudgetState.Replay([Cushion, Holiday, Shares, Euro], journal, Today);

    public LimitChanged Limit(Bucket bucket, decimal? limit, DateOnly on) =>
        LimitChanged.Create(NewId(), Owner, bucket.BucketId, limit is { } value ? Money.From(value, bucket.Currency) : null, on, Today, EntryInfo.None, NextRecordedAt()).Value;

    public DepositEntry Deposit(Bucket bucket, decimal amount, DateOnly on, PlanCreated? plan = null) =>
        DepositEntry.Create(NewId(), Owner, bucket.BucketId, Money.From(amount, bucket.Currency), on, Today, EntryInfo.None, NextRecordedAt(), plan?.PlanId).Value;

    public OpeningBalance Opening(Bucket bucket, decimal amount, DateOnly on) =>
        OpeningBalance.Create(NewId(), Owner, bucket.BucketId, Money.From(amount, bucket.Currency), on, Today, EntryInfo.None, NextRecordedAt()).Value;

    public SpendEntry Spend(Bucket bucket, decimal amount, DateOnly on) =>
        SpendEntry.Create(NewId(), Owner, bucket.BucketId, Money.From(amount, bucket.Currency), on, Today, EntryInfo.None, NextRecordedAt()).Value;

    public Adjustment Adjust(Bucket bucket, decimal amount, AdjustmentDirection direction, DateOnly on) =>
        Adjustment.Create(NewId(), Owner, bucket.BucketId, Money.From(amount, bucket.Currency), direction, on, Today, new EntryInfo("Counted", [], EntrySource.Manual), NextRecordedAt()).Value;

    public Transfer Move(Bucket from, Bucket to, decimal fromAmount, decimal toAmount, DateOnly on) =>
        Transfer.Create(NewId(), Owner, from.BucketId, to.BucketId, Money.From(fromAmount, from.Currency), Money.From(toAmount, to.Currency), null, on, Today, EntryInfo.None, NextRecordedAt()).Value;

    public BorrowEntry Borrow(Bucket lender, decimal principal, Bucket? into, DateOnly on) =>
        BorrowEntry.Create(NewId(), Owner, lender.BucketId, Money.From(principal, lender.Currency), into?.BucketId, on, Today, EntryInfo.None, NextRecordedAt()).Value;

    public Repayment Repay(BorrowEntry borrow, decimal amount, Bucket? from, DateOnly on) =>
        Repayment.Create(NewId(), Owner, borrow.LoanId, Money.From(amount, borrow.Principal.Currency), from?.BucketId, on, Today, EntryInfo.None, NextRecordedAt()).Value;

    public PlanCreated Plan(Bucket bucket, decimal amount, YearMonth from, YearMonth? to = null, DateOnly? on = null) =>
        PlanCreated.Create(NewId(), Owner, bucket.BucketId, Money.From(amount, bucket.Currency), from, to, on ?? Today, Today, EntryInfo.None, NextRecordedAt()).Value;

    public PlanPaused Pause(PlanCreated plan, YearMonth from, YearMonth? to, PauseMode mode) =>
        PlanPaused.Create(NewId(), Owner, plan.PlanId, from, to, mode, Today, Today, EntryInfo.None, NextRecordedAt()).Value;

    public PlanAmountChanged Change(PlanCreated plan, decimal amount, YearMonth from) =>
        PlanAmountChanged.Create(NewId(), Owner, plan.PlanId, Pln(amount), from, Today, Today, EntryInfo.None, NextRecordedAt()).Value;

    public PlanEndChanged End(PlanCreated plan, YearMonth? to) =>
        PlanEndChanged.Create(NewId(), Owner, plan.PlanId, to, Today, Today, EntryInfo.None, NextRecordedAt()).Value;

    public ShortfallWaived Waive(PlanCreated plan, decimal amount, DateOnly? on = null) =>
        ShortfallWaived.Create(NewId(), Owner, plan.PlanId, Pln(amount), on ?? Today, Today, new EntryInfo("Agreed", [], EntrySource.Manual), NextRecordedAt()).Value;

    // A payment of a plan on a later day, as made on that day (the replayed oracle of a goal's forecast moves today forward).
    public DepositEntry Pay(Bucket bucket, Money amount, DateOnly on, PlanId plan) =>
        DepositEntry.Create(NewId(), Owner, bucket.BucketId, amount, on, on, EntryInfo.None, NextRecordedAt(), plan).Value;

    public Reversal Reverse(JournalEntry entry) =>
        Reversal.Create(NewId(), Owner, entry.EntryId, Today, Today, EntryInfo.None, NextRecordedAt()).Value;

    private static JournalEntryId NewId() => JournalEntryId.From(Guid.CreateVersion7());

    private DateTimeOffset NextRecordedAt() => FakeClock.DefaultStart.AddSeconds(++recorded);
}
