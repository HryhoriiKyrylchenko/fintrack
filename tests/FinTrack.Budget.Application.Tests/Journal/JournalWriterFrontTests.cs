using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Application.Tests.Journal;

/// <summary>
/// What <see cref="JournalWriter"/> itself adds to the shared write path (plan 2c step 10) and no other test shows: one reading of the
/// clock, after loading, for both "today" and <c>RecordedAt</c> (<see cref="FakeClock"/> stands still and cannot show a second one), and
/// the number of <see cref="JournalDraft.EntryParameters"/> lists, checked before a repeat is recognised.
/// </summary>
public class JournalWriterFrontTests
{
    // The last millisecond of 2026-01-15 in Warsaw (UTC+1): one reading later it is the 16th.
    private static readonly DateTimeOffset LastMoment = new(2026, 1, 15, 22, 59, 59, 999, TimeSpan.Zero);

    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeBudgetStore store;
    private readonly Bucket cushion = StoredBuckets.Of(Guid.CreateVersion7(), "Cushion", Currency.Pln, 1, FakeClock.DefaultStart, BucketStatus.Active);

    public JournalWriterFrontTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeBudgetStore(log) { Settings = StoredSettings.Of(Currency.Pln, "Europe/Warsaw", "pl-PL") };
        store.Buckets.Add(cushion);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TodayAndRecordedAt_ComeFromOneReadingOfTheClock_AfterLoading()
    {
        var result = await Writer(new MovingClock(log, LastMoment)).WriteAsync(Guid.CreateVersion7(), context => new JournalDraft(Deposit(context), Result.Ok()), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(["version", "settings", "buckets", "journal", "version", "clock", "commit"]);
        var written = ledger.Commits.ShouldHaveSingleItem().Appends.ShouldHaveSingleItem().ShouldBeOfType<Deposit>();
        written.OccurredOn.ShouldBe(new DateOnly(2026, 1, 15));
        written.RecordedAt.ShouldBe(LastMoment);
    }

    [Fact]
    public async Task AWrongNumberOfEntryParameters_Throws_AlsoWhenTheEntryIsStored()
    {
        var id = Guid.CreateVersion7();
        var writer = Writer(new FakeClock());
        (await writer.WriteAsync(id, context => new JournalDraft(Deposit(context), Result.Ok()), Cancellation)).IsSuccess.ShouldBeTrue();
        store.Journal.AddRange(ledger.Commits[0].Appends.Cast<JournalEntry>());

        await Should.ThrowAsync<InvalidOperationException>(() => writer.WriteAsync(
            id, context => new JournalDraft([Deposit(context)], Result.Ok(), EntryParameters: [null, null]), Cancellation).AsTask());

        ledger.Commits.Count.ShouldBe(1);
    }

    private JournalWriter Writer(IClock clock) => new(new BudgetStateLoader(ledger, store), ledger, new FakeOwnerContext(), clock);

    // A deposit dated "today", so its date shows which day the writer gave the draft.
    private Result<JournalEntry> Deposit(JournalWriteContext context) =>
        Domain.Journal.Deposit.Create(
                context.EntryId, context.Owner, cushion.BucketId, Money.From(100m, Currency.Pln), context.Today, context.Today,
                new EntryInfo(null, [], EntrySource.Manual, context.GroupId), context.Now)
            .Map(entry => (JournalEntry)entry);

    /// <summary>A clock on which a millisecond passes after each reading; each reading is logged as <c>clock</c>.</summary>
    private sealed class MovingClock(CallLog log, DateTimeOffset start) : IClock
    {
        private DateTimeOffset next = start;

        public DateTimeOffset UtcNow
        {
            get
            {
                log.Calls.Add("clock");
                var now = next;
                next += TimeSpan.FromMilliseconds(1);
                return now;
            }
        }
    }
}
