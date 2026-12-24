using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using BalanceObserved = FinTrack.Accounts.Domain.Journal.BalanceObserved;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;

namespace FinTrack.Budget.Application.Tests;

/// <summary>
/// An in-memory journal for the read-query tests: settings for the owner, buckets and entries written straight into the fake store
/// (as stored entries, without the write path's rules), accounts and recorded balances written the same way into the Accounts side
/// (<see cref="AccountsSide"/>, plan 2 C22), with today fixed at 15 January 2026 (the clock's default). Entries are
/// recorded one second apart in the order they are added, so a replay never depends on random ID bits.
/// </summary>
internal sealed class ReadScenario
{
    public static readonly DateOnly Today = new(2026, 1, 15);

    private int recorded;

    public ReadScenario()
    {
        Ledger = new FakeLedger(Log);
        Store = new FakeBudgetStore(Log) { Settings = StoredSettings.Of(Currency.Pln, "Europe/Warsaw", "pl-PL") };
        Accounts = new AccountsSide(Log);
    }

    public CallLog Log { get; } = new();

    /// <summary>The Accounts context: its accounts and recorded balances, and the sender that answers <c>GetAccountBalancesOn</c>.</summary>
    public AccountsSide Accounts { get; }

    public FakeLedger Ledger { get; }

    public FakeBudgetStore Store { get; }

    public FakeClock Clock { get; } = new();

    public BudgetStateLoader Loader => new(Ledger, Store);

    public BudgetState State => BudgetState.Replay(Store.Buckets, Store.Journal, Today);

    public Bucket Savings(string name, Currency? currency = null, BucketStatus status = BucketStatus.Active)
    {
        var bucket = StoredBuckets.Of(Guid.CreateVersion7(), name, currency ?? Currency.Pln, 1, FakeClock.DefaultStart, status);
        Store.Buckets.Add(bucket);
        return bucket;
    }

    public Bucket Investment(string name, Currency? currency = null)
    {
        var bucket = StoredBuckets.Of(Guid.CreateVersion7(), name, currency ?? Currency.Usd, FakeClock.DefaultStart, BucketStatus.Active, BucketKind.Investment, InvestmentProfile.Crypto, BucketSystemRole.None);
        Store.Buckets.Add(bucket);
        return bucket;
    }

    public Bucket Unallocated(Currency currency)
    {
        var bucket = StoredBuckets.Of(Guid.CreateVersion7(), null, currency, FakeClock.DefaultStart, BucketStatus.Active, BucketKind.Savings, null, BucketSystemRole.Unallocated);
        Store.Buckets.Add(bucket);
        return bucket;
    }

    /// <summary>An account of the Accounts context (plan 2 C22), stored on <see cref="Accounts"/>.</summary>
    public Account Account(string name, Currency? currency = null, AccountStatus status = AccountStatus.Active, AccountPurpose purpose = AccountPurpose.Savings) =>
        Accounts.Store(StoredAccounts.Of(Guid.CreateVersion7(), name, currency ?? Currency.Pln, status: status, purpose: purpose));

    /// <summary>Gives a stored bucket its home accounts (plan 2 C24), as they are today.</summary>
    public void Home(Bucket bucket, params Account[] accounts)
    {
        var position = Store.Buckets.FindIndex(stored => stored.Id == bucket.Id);
        Store.Buckets[position] = Store.Buckets[position].WithHomeAccounts(accounts.Select(account => account.Id));
    }

    /// <summary>Gives a stored bucket a priority, as the database returns it: unchecked, so also one outside the command's 1 to 99.</summary>
    public void Prioritise(Bucket bucket, int? priority)
    {
        var position = Store.Buckets.FindIndex(stored => stored.Id == bucket.Id);
        var stored = Store.Buckets[position];
        Store.Buckets[position] = StoredBuckets.Of(
            stored.Id, stored.Name, stored.Currency, stored.CreatedAt, stored.Status, stored.Kind, stored.Profile, stored.SystemRole, stored.Version, stored.HomeAccountIds, stored.TargetMonth, priority);
    }

    /// <summary>Stores the settings with this remainder policy (plan 2 C14).</summary>
    public void Policy(RemainderPolicy policy) =>
        Store.Settings = StoredSettings.Of(Currency.Pln, "Europe/Warsaw", "pl-PL", remainderPolicy: policy);

    /// <summary>A recorded balance in the Accounts journal (not Budget's), stored on <see cref="Accounts"/>.</summary>
    public BalanceObserved Observe(Account account, decimal balance, int daysAgo = 0) =>
        Accounts.Store(BalanceObserved.Create(NewId(), FakeOwnerContext.Owner, account, Money.From(balance, account.Currency), Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public OpeningBalance Opening(Bucket bucket, decimal amount, int daysAgo = 30) =>
        Add(OpeningBalance.Create(NewId(), FakeOwnerContext.Owner, bucket.BucketId, Money.From(amount, bucket.Currency), Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public Spend Spend(Bucket bucket, decimal amount, int daysAgo = 1) =>
        Add(Domain.Journal.Spend.Create(NewId(), FakeOwnerContext.Owner, bucket.BucketId, Money.From(amount, bucket.Currency), Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public Adjustment Adjust(Bucket bucket, decimal amount, AdjustmentDirection direction, int daysAgo = 1) =>
        Add(Domain.Journal.Adjustment.Create(NewId(), FakeOwnerContext.Owner, bucket.BucketId, Money.From(amount, bucket.Currency), direction, Today.AddDays(-daysAgo), Today,
            new EntryInfo("Recount", [], EntrySource.Manual), NextRecordedAt()).Value);

    public Deposit Deposit(Bucket bucket, decimal amount, int daysAgo = 1, PlanId? plan = null) =>
        Add(Domain.Journal.Deposit.Create(NewId(), FakeOwnerContext.Owner, bucket.BucketId, Money.From(amount, bucket.Currency), Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt(), plan).Value);

    public Transfer Transfer(Bucket from, Bucket to, decimal amount, int daysAgo = 1, PlanId? plan = null) =>
        Add(Domain.Journal.Transfer.Create(NewId(), FakeOwnerContext.Owner, from.BucketId, to.BucketId, Money.From(amount, from.Currency), Money.From(amount, to.Currency), null,
            Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt(), plan).Value);

    public PlanCreated Plan(Bucket bucket, decimal amount, YearMonth from, YearMonth? to = null, int daysAgo = 90) =>
        Add(PlanCreated.Create(NewId(), FakeOwnerContext.Owner, bucket.BucketId, Money.From(amount, bucket.Currency), from, to, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public PlanAmountChanged ChangeAmount(PlanCreated plan, decimal amount, YearMonth from, int daysAgo = 80) =>
        Add(PlanAmountChanged.Create(NewId(), FakeOwnerContext.Owner, plan.PlanId, Money.From(amount, Currency.Pln), from, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public PlanEndChanged End(PlanCreated plan, YearMonth? to, int daysAgo = 80) =>
        Add(PlanEndChanged.Create(NewId(), FakeOwnerContext.Owner, plan.PlanId, to, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public PlanPaused Pause(PlanCreated plan, YearMonth from, YearMonth? to, PauseMode mode, int daysAgo = 80) =>
        Add(PlanPaused.Create(NewId(), FakeOwnerContext.Owner, plan.PlanId, from, to, mode, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public PlanPauseChanged ChangePause(PlanPaused pause, YearMonth from, YearMonth? to, PauseMode mode, int daysAgo = 70) =>
        Add(PlanPauseChanged.Create(NewId(), FakeOwnerContext.Owner, pause.PauseId, from, to, mode, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public ShortfallWaived Waive(PlanCreated plan, decimal amount, int daysAgo = 1) =>
        Add(ShortfallWaived.Create(NewId(), FakeOwnerContext.Owner, plan.PlanId, Money.From(amount, Currency.Pln), Today.AddDays(-daysAgo), Today, new EntryInfo("Agreed", [], EntrySource.Manual), NextRecordedAt()).Value);

    public LimitChanged Limit(Bucket bucket, decimal? limit, int daysAgo = 85) =>
        Add(LimitChanged.Create(NewId(), FakeOwnerContext.Owner, bucket.BucketId, limit is { } value ? Money.From(value, bucket.Currency) : null, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public Borrow Borrow(Bucket lender, decimal principal, int daysAgo = 90, Bucket? destination = null) =>
        Add(Domain.Journal.Borrow.Create(NewId(), FakeOwnerContext.Owner, lender.BucketId, Money.From(principal, lender.Currency), destination?.BucketId, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public Repayment Repay(Borrow borrow, decimal amount, int daysAgo = 1, Bucket? payer = null) =>
        Add(Domain.Journal.Repayment.Create(NewId(), FakeOwnerContext.Owner, borrow.LoanId, Money.From(amount, borrow.Principal.Currency), payer?.BucketId, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public RepaymentPlanChanged Schedule(Borrow borrow, decimal amount, YearMonth from, int daysAgo = 80) =>
        Add(RepaymentPlanChanged.Create(NewId(), FakeOwnerContext.Owner, borrow.LoanId, Money.From(amount, borrow.Principal.Currency), from, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    public Reversal Reverse(JournalEntry entry, int daysAgo = 0) =>
        Add(Domain.Journal.Reversal.Create(NewId(), FakeOwnerContext.Owner, entry.EntryId, Today.AddDays(-daysAgo), Today, EntryInfo.None, NextRecordedAt()).Value);

    private T Add<T>(T entry)
        where T : JournalEntry
    {
        Store.Journal.Add(entry);
        return entry;
    }

    // Distinct, increasing times, so the order never depends on random ID bits.
    private DateTimeOffset NextRecordedAt() => FakeClock.DefaultStart.AddDays(-100).AddSeconds(++recorded);

    private static JournalEntryId NewId() => JournalEntryId.From(Guid.CreateVersion7());
}
