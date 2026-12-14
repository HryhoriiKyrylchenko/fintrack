using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using BorrowEntry = FinTrack.Budget.Domain.Journal.Borrow;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// Builds loans, repayments and repayment plans for the repayment-plan tests (plan 1b B13), each recorded a little later than the one
/// before so the replay order of one date is the order they are built in. Cushion lends; Holiday receives and repays. Both are PLN
/// savings buckets; Cushion holds a large deposit from long ago, so every loan fits. Invented numbers only.
/// </summary>
internal sealed class LoanJournal(DateOnly today)
{
    public static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));

    private int recorded;
    private Deposit? funding;

    public DateOnly Today { get; } = today;

    public YearMonth CurrentMonth => YearMonth.FromDate(Today);

    public Bucket Cushion { get; } = Bucket.Create(BucketId.From(Guid.CreateVersion7()), Owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value;

    public Bucket Holiday { get; } = Bucket.Create(BucketId.From(Guid.CreateVersion7()), Owner, "Holiday", Currency.Pln, BucketKind.Savings, null, []).Value;

    public static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    public static YearMonth Month(int year, int month) => new(year, month);

    // The funding deposit comes first, so every replay can lend.
    public BudgetState Replay(params JournalEntry[] journal) => BudgetState.Replay([Cushion, Holiday], [Funding, .. journal], Today);

    public Deposit Funding => funding ??= Deposit.Create(NewId(), Owner, Cushion.BucketId, Pln(1_000_000m), new DateOnly(2000, 1, 1), Today, EntryInfo.None, FakeClock.DefaultStart).Value;

    public BorrowEntry Borrow(decimal principal, DateOnly on) =>
        BorrowEntry.Create(NewId(), Owner, Cushion.BucketId, Pln(principal), Holiday.BucketId, on, Today, EntryInfo.None, NextRecordedAt()).Value;

    public Repayment Repay(BorrowEntry borrow, decimal amount, DateOnly on) =>
        Repayment.Create(NewId(), Owner, borrow.LoanId, Pln(amount), null, on, Today, EntryInfo.None, NextRecordedAt()).Value;

    public RepaymentPlanChanged Schedule(BorrowEntry borrow, decimal amount, YearMonth from, DateOnly? on = null) =>
        RepaymentPlanChanged.Create(NewId(), Owner, borrow.LoanId, Pln(amount), from, on ?? Today, Today, EntryInfo.None, NextRecordedAt()).Value;

    public Reversal Reverse(JournalEntry entry) =>
        Reversal.Create(NewId(), Owner, entry.EntryId, Today, Today, EntryInfo.None, NextRecordedAt()).Value;

    private static JournalEntryId NewId() => JournalEntryId.From(Guid.CreateVersion7());

    private DateTimeOffset NextRecordedAt() => FakeClock.DefaultStart.AddSeconds(++recorded);
}
