// Copy of FinTrack.Budget.Application.Tests.BudgetStateLoaderTests (its account and conflict tests); step 17 deletes the Budget original's account parts.
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;

namespace FinTrack.Accounts.Application.Tests;

/// <summary>
/// The loader returns documents from one point in time. A commit that lands between its reads (the journal could then hold an observation
/// of an account the account list does not have) is detected by the version, which every commit raises: the loader reads again, and
/// reports a conflict when the state keeps changing.
/// </summary>
public class AccountsStateLoaderTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);

    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeAccountsStore store;

    public AccountsStateLoaderTests()
    {
        ledger = new FakeLedger(log) { Version = 4 };
        store = new FakeAccountsStore(log);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UnchangedVersion_GivesTheSnapshot_FromOneRead()
    {
        var snapshot = (await new AccountsStateLoader(ledger, store).LoadAsync(Cancellation)).Value;

        snapshot.Version.ShouldBe(4);
        log.Calls.ShouldBe(["version", "accounts", "journal", "version"]);
    }

    [Fact]
    public async Task AnAccountAndItsBalanceCommittedBetweenTheReads_AreDetected_AndTheStateIsReadAgain()
    {
        var account = StoredAccounts.Of(Guid.CreateVersion7(), "Main bank", Currency.Pln);
        var observed = BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, account, Money.From(1m, Currency.Pln),
            Today, Today, EntryInfo.None, FakeClock.DefaultStart).Value;

        // The first time, another request commits the account and its balance after the accounts were read: this read's journal holds an
        // observation of an account its list lacks.
        var landed = false;
        store.AfterJournalRead = () =>
        {
            if (!landed)
            {
                landed = true;
                store.Accounts.Add(account);
                ledger.Version++;
            }
        };
        store.Journal.Add(observed);

        var snapshot = (await new AccountsStateLoader(ledger, store).LoadAsync(Cancellation)).Value;

        snapshot.Version.ShouldBe(5);
        snapshot.Accounts.ShouldBe([account]);
        snapshot.FindAccount(account.Id).ShouldBeSameAs(account);
        snapshot.FindAccount(Guid.CreateVersion7()).ShouldBeNull();
        snapshot.State.AccountBalanceOn(account.AccountId, Today)!.Balance.ShouldBe(Money.From(1m, Currency.Pln));
        log.Calls.ShouldBe(["version", "accounts", "journal", "version", "version", "accounts", "journal", "version"]);
    }

    [Fact]
    public async Task StateThatKeepsChanging_IsAConflict_AfterTheLastAttempt()
    {
        store.AfterJournalRead = () => ledger.Version++;

        var result = await new AccountsStateLoader(ledger, store).LoadAsync(Cancellation);

        result.ShouldFailWith(ErrorCodes.ConcurrencyConflict, ErrorKind.Conflict);
        log.Calls.Count(call => call == "journal").ShouldBe(AccountsStateLoader.MaxAttempts);
    }

    [Fact]
    public async Task TheSnapshot_FindsEntriesAndGroups_AndReplaysOnce()
    {
        var account = StoredAccounts.Of(Guid.CreateVersion7(), "Main bank", Currency.Pln);
        var group = Guid.CreateVersion7();
        var observed = BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, account, Money.From(1m, Currency.Pln),
            Today, Today, new EntryInfo(null, [], EntrySource.Manual, group), FakeClock.DefaultStart).Value;
        store.Accounts.Add(account);
        store.Journal.Add(observed);

        var snapshot = (await new AccountsStateLoader(ledger, store).LoadAsync(Cancellation)).Value;

        snapshot.FindEntry(observed.Id).ShouldBeSameAs(observed);
        snapshot.FindEntry(Guid.CreateVersion7()).ShouldBeNull();
        snapshot.FindGroup(group).ShouldBe([observed]);
        snapshot.FindGroup(Guid.CreateVersion7()).ShouldBeEmpty();
        snapshot.State.ShouldBeSameAs(snapshot.State);
    }
}
