using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using MongoDB.Bson;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// Entries of one owner for the journal page tests, stored without the write path's rules. They are recorded a second apart in the order
/// they are made, unless a time is given; today is 15 January 2026.
/// </summary>
internal sealed class JournalScenario(BudgetFixture fixture, OwnerId owner)
{
    public static readonly DateOnly Today = new(2026, 1, 15);

    private static readonly YearMonth Month = new(2026, 1);

    private int recorded;

    public OwnerId Owner => owner;

    public List<JournalEntry> Entries { get; } = [];

    public BucketId Cushion { get; } = BucketId.From(Guid.CreateVersion7());

    public BucketId Holiday { get; } = BucketId.From(Guid.CreateVersion7());

    public Deposit Deposit(BucketId bucket, int daysAgo, DateTimeOffset? at = null, PlanId? plan = null) =>
        Add(Domain.Journal.Deposit.Create(NewId(), owner, bucket, Pln(1m), Today.AddDays(-daysAgo), Today, EntryInfo.None, at ?? Next(), plan).Value);

    public Reversal Reverse(JournalEntry entry, int daysAgo = 0) => Reverse(entry.EntryId, daysAgo);

    public Reversal Reverse(JournalEntryId entry, int daysAgo = 0) =>
        Add(Reversal.Create(NewId(), owner, entry, Today.AddDays(-daysAgo), Today, EntryInfo.None, Next()).Value);

    public Borrow Borrow(BucketId lender, int daysAgo, BucketId? to = null) =>
        Add(Domain.Journal.Borrow.Create(NewId(), owner, lender, Pln(100m), to, Today.AddDays(-daysAgo), Today, EntryInfo.None, Next()).Value);

    public PlanCreated Plan(BucketId bucket, int daysAgo) =>
        Add(PlanCreated.Create(NewId(), owner, bucket, Pln(10m), Month, null, Today.AddDays(-daysAgo), Today, EntryInfo.None, Next()).Value);

    /// <summary>One entry of every type but the reversal, each touching <paramref name="bucket"/>; a transfer and a borrow also <paramref name="other"/>.</summary>
    public IReadOnlyList<JournalEntry> OneOfEachType(BucketId bucket, BucketId other)
    {
        var day = Today.AddDays(-5);
        var note = new EntryInfo("Agreed", [], EntrySource.Manual);
        var borrow = Borrow(bucket, daysAgo: 6, other);
        var plan = Plan(bucket, daysAgo: 6);
        var pause = Add(PlanPaused.Create(NewId(), owner, plan.PlanId, Month, null, PauseMode.Skip, day, Today, EntryInfo.None, Next()).Value);
        return
        [
            borrow,
            plan,
            pause,
            Add(PlanPauseChanged.Create(NewId(), owner, pause.PauseId, Month, Month, PauseMode.Shift, day, Today, EntryInfo.None, Next()).Value),
            Add(PlanAmountChanged.Create(NewId(), owner, plan.PlanId, Pln(12m), Month, day, Today, EntryInfo.None, Next()).Value),
            Add(PlanEndChanged.Create(NewId(), owner, plan.PlanId, Month, day, Today, EntryInfo.None, Next()).Value),
            Add(ShortfallWaived.Create(NewId(), owner, plan.PlanId, Pln(1m), day, Today, note, Next()).Value),
            Add(RepaymentPlanChanged.Create(NewId(), owner, borrow.LoanId, Pln(5m), Month, day, Today, EntryInfo.None, Next()).Value),
            Add(Repayment.Create(NewId(), owner, borrow.LoanId, Pln(5m), null, day, Today, EntryInfo.None, Next()).Value),
            Add(LimitChanged.Create(NewId(), owner, bucket, Pln(500m), day, Today, EntryInfo.None, Next()).Value),
            Add(OpeningBalance.Create(NewId(), owner, bucket, Pln(200m), day, Today, EntryInfo.None, Next()).Value),
            Deposit(bucket, daysAgo: 5),
            Add(Spend.Create(NewId(), owner, bucket, Pln(3m), day, Today, EntryInfo.None, Next()).Value),
            Add(Adjustment.Create(NewId(), owner, bucket, Pln(2m), AdjustmentDirection.Increase, day, Today, note, Next()).Value),
            Add(Transfer.Create(NewId(), owner, other, bucket, Pln(4m), Pln(4m), null, day, Today, EntryInfo.None, Next()).Value),
        ];
    }

    /// <summary>Stores the entries made since the last call.</summary>
    public async Task StoreAsync(CancellationToken cancellationToken)
    {
        var added = Entries.Skip(stored).ToList();
        stored = Entries.Count;
        await fixture.Raw(BudgetCollections.Journal).InsertManyAsync(added.Select(entry => entry.ToBsonDocument<JournalEntry>()), cancellationToken: cancellationToken);
    }

    private int stored;

    private T Add<T>(T entry)
        where T : JournalEntry
    {
        Entries.Add(entry);
        return entry;
    }

    private DateTimeOffset Next() => FakeClock.DefaultStart.AddDays(-10).AddSeconds(++recorded);

    private static JournalEntryId NewId() => JournalEntryId.From(Guid.CreateVersion7());

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
