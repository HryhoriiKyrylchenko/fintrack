using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;

namespace FinTrack.Budget.Application.Tests;

/// <summary>
/// The loader returns documents from one point in time. A commit that lands between its reads (the
/// journal could then mention a bucket the bucket list does not have) is detected by the version, which
/// every commit raises: the loader reads again, and reports a conflict when the state keeps changing.
/// </summary>
public class BudgetStateLoaderTests
{
    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeBudgetStore store;

    public BudgetStateLoaderTests()
    {
        ledger = new FakeLedger(log) { Version = 4 };
        store = new FakeBudgetStore(log);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UnchangedVersion_GivesTheSnapshot_FromOneRead()
    {
        var snapshot = (await new BudgetStateLoader(ledger, store).LoadAsync(Cancellation)).Value;

        snapshot.Version.ShouldBe(4);
        log.Calls.ShouldBe(["version", "settings", "buckets", "journal", "version"]);
    }

    [Fact]
    public async Task CommitBetweenTheReads_IsDetected_AndTheStateIsReadAgain()
    {
        var bucket = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
        var deposit = Deposit.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, bucket.BucketId, Money.From(1m, Currency.Pln),
            new DateOnly(2026, 1, 15), new DateOnly(2026, 1, 15), EntryInfo.None, FakeClock.DefaultStart).Value;

        // The first time, another request commits the bucket and its deposit after the buckets were read:
        // this read's journal mentions a bucket its bucket list lacks.
        var landed = false;
        store.AfterJournalRead = () =>
        {
            if (!landed)
            {
                landed = true;
                store.Buckets.Add(bucket);
                store.Journal.Add(deposit);
                ledger.Version++;
            }
        };
        store.Journal.Add(deposit);

        var snapshot = (await new BudgetStateLoader(ledger, store).LoadAsync(Cancellation)).Value;

        snapshot.Version.ShouldBe(5);
        snapshot.Buckets.ShouldContain(bucket);
        snapshot.StateAsOf(new DateOnly(2026, 1, 15)).BalanceOf(bucket.BucketId).Available.ShouldBe(Money.From(2m, Currency.Pln));
        log.Calls.Count(call => call == "journal").ShouldBe(2);
    }

    [Fact]
    public async Task StateThatKeepsChanging_IsAConflict_AfterTheLastAttempt()
    {
        store.AfterJournalRead = () => ledger.Version++;

        var result = await new BudgetStateLoader(ledger, store).LoadAsync(Cancellation);

        result.ShouldFailWith(ErrorCodes.ConcurrencyConflict, ErrorKind.Conflict);
        log.Calls.Count(call => call == "journal").ShouldBe(BudgetStateLoader.MaxAttempts);
    }

    // Plan 2 C19: a page of the journal is several reads too, so it needs the same check.
    [Fact]
    public async Task ACommitWhileAPageIsRead_IsDetected_AndThePageIsReadAgain()
    {
        var bucket = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
        var day = new DateOnly(2026, 1, 15);
        var deposit = Deposit.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, bucket.BucketId, Money.From(1m, Currency.Pln),
            day, day, EntryInfo.None, FakeClock.DefaultStart).Value;
        var reversal = Reversal.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, deposit.EntryId, day, day, EntryInfo.None, FakeClock.DefaultStart.AddSeconds(1)).Value;
        store.Journal.Add(deposit);

        // The first time, a reversal lands after the page's entries and before their reversals: the page would show the deposit as reversed
        // without the reversal above it.
        var landed = false;
        store.AfterJournalRead = () =>
        {
            if (!landed)
            {
                landed = true;
                store.Journal.Add(reversal);
                ledger.Version++;
            }
        };

        var page = (await new BudgetStateLoader(ledger, store).LoadJournalPageAsync(new JournalFilter(), null, 10, Cancellation)).Value;

        page.Entries.ShouldBe([reversal, deposit]);
        page.ReversedBy[deposit.Id].ShouldBe(reversal.Id);
        log.Calls.Count(call => call == "journal page").ShouldBe(2);
        log.Calls.ShouldNotContain("journal");
    }

    [Fact]
    public async Task APageThatKeepsChanging_IsAConflict_AfterTheLastAttempt()
    {
        store.AfterJournalRead = () => ledger.Version++;

        var result = await new BudgetStateLoader(ledger, store).LoadJournalPageAsync(new JournalFilter(), null, 10, Cancellation);

        result.ShouldFailWith(ErrorCodes.ConcurrencyConflict, ErrorKind.Conflict);
        log.Calls.Count(call => call == "journal page").ShouldBe(BudgetStateLoader.MaxAttempts);
    }

    // Plan 2 step 30: the reads of a page that do not need each other's answer wait together, and the version is read again only after all
    // of them. The fake answers at once unless a read is held, so the loader has started everything it can when the call returns.
    [Theory]
    [InlineData("buckets", "journal page")]
    [InlineData("journal page", "buckets")]
    [InlineData("entries", "reversals")]
    [InlineData("reversals", "entries")]
    public async Task IndependentReadsOfAPage_WaitTogether_AndTheVersionIsReadAgainAfterBoth(string first, string last)
    {
        var filter = StorePauseOutsideItsPlansPage();
        var (firstRead, lastRead) = (Hold(first), Hold(last));

        var load = new BudgetStateLoader(ledger, store).LoadJournalPageAsync(filter, null, 1, Cancellation);

        log.Calls.ShouldContain(first);
        log.Calls.ShouldContain(last);

        firstRead.SetResult();
        load.IsCompleted.ShouldBeFalse();
        log.Calls.Count(call => call == "version").ShouldBe(1);

        lastRead.SetResult();
        var page = (await load.WaitAsync(Patience, Cancellation)).Value;

        page.Entries.ShouldHaveSingleItem().ShouldBeOfType<PlanPaused>();
        page.EntriesById.Count.ShouldBe(2);
        log.Calls.Order().ShouldBe(["buckets", "entries", "journal page", "reversals", "version", "version"]);
        log.Calls[^1].ShouldBe("version");
    }

    // A failed read ends the load, but not while the read beside it is still running.
    [Theory]
    [InlineData("buckets", "journal page")]
    [InlineData("journal page", "buckets")]
    [InlineData("entries", "reversals")]
    [InlineData("reversals", "entries")]
    public async Task AFailedReadOfAPage_IsThrown_OnlyAfterTheReadBesideItHasCompleted(string failing, string other)
    {
        var filter = StorePauseOutsideItsPlansPage();
        var (failingRead, otherRead) = (Hold(failing), Hold(other));

        var load = new BudgetStateLoader(ledger, store).LoadJournalPageAsync(filter, null, 1, Cancellation);
        log.Calls.ShouldContain(failing);
        log.Calls.ShouldContain(other);

        failingRead.SetException(new TimeoutException(failing));
        load.IsCompleted.ShouldBeFalse();

        otherRead.SetResult();
        (await Should.ThrowAsync<TimeoutException>(() => load.WaitAsync(Patience, Cancellation))).Message.ShouldBe(failing);
        log.Calls.Count(call => call == "version").ShouldBe(1);
    }

    // Long enough never to matter when the loader is right; a loader that hangs fails the test instead of the run.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    // Without RunContinuationsAsynchronously, so what follows an answer has run, up to the next held read, when SetResult returns.
    private TaskCompletionSource Hold(string call)
    {
        var read = new TaskCompletionSource();
        store.Held.Add(call, read.Task);
        return read;
    }

    // A page of one entry, filtered by bucket, needs every read: the bucket, the page, the plan that the pause refers to, and the reversals.
    private JournalFilter StorePauseOutsideItsPlansPage()
    {
        var bucket = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
        var day = new DateOnly(2026, 1, 15);
        var plan = PlanCreated.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, bucket.BucketId, Money.From(10m, Currency.Pln),
            new YearMonth(2026, 1), null, day, day, EntryInfo.None, FakeClock.DefaultStart).Value;
        var pause = PlanPaused.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, plan.PlanId,
            new YearMonth(2026, 2), null, PauseMode.Skip, day, day, EntryInfo.None, FakeClock.DefaultStart.AddSeconds(1)).Value;
        store.Buckets.Add(bucket);
        store.Journal.AddRange([plan, pause]);
        return new JournalFilter(BucketId: bucket.Id);
    }

    // B20: the state is for a day; it is replayed once per day asked for, not once per question.
    [Fact]
    public async Task StateAsOf_IsForThatDay_AndReplayedOncePerDay()
    {
        var monday = new DateOnly(2026, 1, 12);
        var snapshot = (await new BudgetStateLoader(ledger, store).LoadAsync(Cancellation)).Value;

        var state = snapshot.StateAsOf(monday);

        state.Today.ShouldBe(monday);
        snapshot.StateAsOf(monday).ShouldBeSameAs(state);
        snapshot.StateAsOf(monday.AddDays(1)).Today.ShouldBe(monday.AddDays(1));
    }
}
