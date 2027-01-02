using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Accounts.Application.Tests.Journal;

/// <summary>
/// When <see cref="AccountsJournalWriter"/> reads the clock (plan 2c step 10): only after the answer of <c>GetOwnerSettings</c>, which may
/// take a while, so <c>RecordedAt</c> is never earlier than that answer. <see cref="FakeClock"/> stands still and cannot show this.
/// </summary>
public class AccountsJournalWriterClockTests
{
    private readonly CallLog log = new();

    [Fact]
    public async Task RecordedAt_IsReadAfterTheAnswerOfTheOwnersSettings()
    {
        var ledger = new FakeLedger(log);
        var store = new FakeAccountsStore(log);
        var account = StoredAccounts.Of(Guid.CreateVersion7(), "Main bank", Currency.Pln);
        store.Accounts.Add(account);
        var clock = new MovingClock(log, FakeClock.DefaultStart);
        var writer = new AccountsJournalWriter(new AccountsStateLoader(ledger, store), ledger, new FakeOwnerContext(), clock, new FakeOwnerSettingsSender(log));

        var result = await writer.WriteAsync(
            Guid.CreateVersion7(),
            context => new AccountsDraft(
                BalanceObserved.Create(
                        context.EntryId, context.Owner, account, Money.From(100m, Currency.Pln), context.Today, context.Today,
                        new EntryInfo(null, [], EntrySource.Manual, context.GroupId), context.Now)
                    .Map(entry => (AccountsJournalEntry)entry),
                Result.Ok()),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        log.Calls.Where(call => call != "clock").ShouldBe(["version", "accounts", "journal", "version", "settings", "commit"]);
        log.Calls.IndexOf("clock").ShouldBeGreaterThan(log.Calls.IndexOf("settings"));
        ledger.Commits.ShouldHaveSingleItem().Appends.ShouldHaveSingleItem().RecordedAt.ShouldBe(clock.LastReading);
    }

    /// <summary>A clock on which a second passes after each reading; each reading is logged as <c>clock</c>.</summary>
    private sealed class MovingClock(CallLog log, DateTimeOffset start) : IClock
    {
        private DateTimeOffset next = start;

        public DateTimeOffset LastReading { get; private set; }

        public DateTimeOffset UtcNow
        {
            get
            {
                log.Calls.Add("clock");
                LastReading = next;
                next += TimeSpan.FromSeconds(1);
                return LastReading;
            }
        }
    }
}
