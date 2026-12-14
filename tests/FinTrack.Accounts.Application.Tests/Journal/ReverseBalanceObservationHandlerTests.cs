using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Application.Tests.Histories;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Accounts.Application.Tests.Journal;

/// <summary>
/// Reversing a recorded balance in Accounts (plan 2 C22, step 16): the checks of Budget's <c>ReverseEntry</c> in its order
/// (<c>entry.not_found</c>; after a repeat, <c>entry.not_reversible</c>, <c>entry.already_reversed</c>, <c>account.archived</c>; then the
/// reversal's own date rule), repeats (invariant 13) and one commit.
/// </summary>
public class ReverseBalanceObservationHandlerTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);

    private readonly InMemoryAccounts accounts = new();
    private readonly FakeOwnerSettingsSender settings = new();
    private readonly FakeClock clock = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AReversal_IsWrittenInOneCommit_UnderTheVersionReadFirst()
    {
        var log = new CallLog();
        var ledger = new FakeLedger(log) { Version = 4 };
        var store = new FakeAccountsStore(log);
        var account = StoredAccounts.Of(Guid.CreateVersion7(), "Main bank", Currency.Pln);
        store.Accounts.Add(account);
        var observed = Observation(account.Id, 80m, Today.AddDays(-2));
        store.Journal.Add(observed);
        var id = Guid.CreateVersion7();
        var writer = new AccountsJournalWriter(new AccountsStateLoader(ledger, store), ledger, new FakeOwnerContext(), clock, new FakeOwnerSettingsSender(log));

        var result = await new ReverseBalanceObservationHandler(writer)
            .Handle(new ReverseBalanceObservation(id, observed.Id, Today, "Typo", ["fix"]), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(["version", "accounts", "journal", "version", "settings", "commit"]);
        var commit = ledger.Commits.ShouldHaveSingleItem();
        (commit.Ledger, commit.ExpectedVersion).ShouldBe((AccountsLedger.Name, 4L));
        commit.Saves.ShouldBeEmpty();
        var reversal = commit.Appends.ShouldHaveSingleItem().ShouldBeOfType<Reversal>();
        (reversal.Id, reversal.OwnerId, reversal.ReversedEntryId.Value, reversal.OccurredOn, reversal.Note, reversal.GroupId, reversal.Source, reversal.RecordedAt)
            .ShouldBe((id, FakeOwnerContext.Owner, observed.Id, Today, "Typo", (Guid?)null, EntrySource.Manual, clock.UtcNow));
        reversal.Tags.ShouldBe(["fix"]);
    }

    [Fact]
    public async Task AnIdThatIsNotVersion7_IsRefused_BeforeAnythingIsRead()
    {
        var log = new CallLog();
        var ledger = new FakeLedger(log);
        var writer = new AccountsJournalWriter(new AccountsStateLoader(ledger, new FakeAccountsStore(log)), ledger, new FakeOwnerContext(), clock, new FakeOwnerSettingsSender(log));

        var result = await new ReverseBalanceObservationHandler(writer)
            .Handle(new ReverseBalanceObservation(Guid.NewGuid(), Guid.CreateVersion7(), Today, null, []), Cancellation);

        result.ShouldFailWith(ErrorCodes.IdInvalid, ErrorKind.Validation);
        log.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task WithoutSettings_ItIsSettingsNotFound_BeforeTheEntryIsLookedFor()
    {
        settings.Settings = null;

        (await Reverse(Guid.CreateVersion7())).ShouldFailWith(AccountsErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task AnUnknownEntry_IsNotFound_EvenWithADateInTheFuture()
    {
        (await Reverse(Guid.CreateVersion7(), Today.AddDays(1))).ShouldFailWith(AccountsErrorCodes.EntryNotFound, ErrorKind.NotFound);
        accounts.Version.ShouldBe(0);
    }

    [Fact]
    public async Task AReversal_CannotBeReversed()
    {
        var bank = await Account();
        var observed = await Record(bank, 10m);
        var reversal = Guid.CreateVersion7();
        (await Reverse(observed, id: reversal)).IsSuccess.ShouldBeTrue();

        (await Reverse(reversal)).ShouldFailWith(AccountsErrorCodes.EntryNotReversible, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task AReversedEntry_CannotBeReversedAgain_AndNothingIsWritten()
    {
        var bank = await Account();
        var observed = await Record(bank, 10m);
        (await Reverse(observed)).IsSuccess.ShouldBeTrue();
        var version = accounts.Version;

        (await Reverse(observed)).ShouldFailWith(AccountsErrorCodes.EntryAlreadyReversed, ErrorKind.BusinessRule);
        accounts.Version.ShouldBe(version);
    }

    [Fact]
    public async Task AnObservationOfAnArchivedAccount_CannotBeReversed_UntilItIsUnarchived()
    {
        var bank = await Account();
        var zero = await Record(bank, 0m);
        (await Send(new ArchiveAccount(bank))).IsSuccess.ShouldBeTrue();

        (await Reverse(zero)).ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);

        (await Send(new UnarchiveAccount(bank))).IsSuccess.ShouldBeTrue();
        (await Reverse(zero)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ADayInTheFuture_IsRefused_AndToday_IsNot()
    {
        var bank = await Account();
        var observed = await Record(bank, 10m);

        (await Reverse(observed, Today.AddDays(1))).ShouldFailWith(AccountsErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);
        (await Reverse(observed, Today)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ADayBeforeTheObservation_IsAllowed_AsInBudget()
    {
        var bank = await Account();
        var observed = await Record(bank, 10m, Today.AddDays(-1));

        (await Reverse(observed, Today.AddDays(-30))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task TheRulesOfTheTarget_AreReportedBeforeTheReversalsOwnDate()
    {
        var bank = await Account();
        var observed = await Record(bank, 10m);
        (await Reverse(observed)).IsSuccess.ShouldBeTrue();

        (await Reverse(observed, Today.AddDays(1))).ShouldFailWith(AccountsErrorCodes.EntryAlreadyReversed, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task ARepeat_WithTheSameContent_WritesNothing_EvenAfterTheAccountWasArchived()
    {
        var bank = await Account();
        var observed = await Record(bank, 10m, Today.AddDays(-2));
        await Record(bank, 0m, Today.AddDays(-1));
        var command = new ReverseBalanceObservation(Guid.CreateVersion7(), observed, Today, "Typo", ["fix"]);
        (await Send(command)).IsSuccess.ShouldBeTrue();
        (await Send(new ArchiveAccount(bank))).IsSuccess.ShouldBeTrue();
        var version = accounts.Version;

        (await Send(command)).IsSuccess.ShouldBeTrue();

        accounts.Version.ShouldBe(version);
        accounts.Journal.OfType<Reversal>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ARepeat_WithOtherContent_IsIdReused()
    {
        var bank = await Account();
        var observed = await Record(bank, 10m);
        var other = await Record(bank, 20m);
        var command = new ReverseBalanceObservation(Guid.CreateVersion7(), observed, Today, null, []);
        (await Send(command)).IsSuccess.ShouldBeTrue();

        (await Send(command with { ReversedEntryId = other })).ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { Note = "Typo" })).ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { OccurredOn = Today.AddDays(-1) })).ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);
    }

    [Fact]
    public async Task TheIdOfAnObservation_IsReused_WhenGivenToAReversal()
    {
        var bank = await Account();
        var observed = await Record(bank, 10m);
        var other = await Record(bank, 20m);

        (await Reverse(observed, id: other)).ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);
    }

    [Fact]
    public async Task AfterTheReversal_TheEarlierBalanceIsTheLatestAgain()
    {
        var bank = await Account();
        await Record(bank, 300m, Today.AddDays(-3));
        var later = await Record(bank, 200m, Today.AddDays(-1));

        (await Reverse(later)).IsSuccess.ShouldBeTrue();

        var on = (await new GetAccountBalancesOnHandler(new AccountsStateLoader(accounts, accounts)).Handle(new GetAccountBalancesOn(Today), Cancellation)).Value;
        (on.ShouldHaveSingleItem().Balance, on[0].ObservedOn).ShouldBe((Money.From(300m, Currency.Pln), Today.AddDays(-3)));
    }

    private static BalanceObserved Observation(Guid account, decimal balance, DateOnly on) =>
        BalanceObserved.Create(
                JournalEntryId.From(Guid.CreateVersion7()),
                FakeOwnerContext.Owner,
                StoredAccounts.Of(account, "Main bank", Currency.Pln),
                Money.From(balance, Currency.Pln),
                on,
                Today,
                new EntryInfo(null, [], EntrySource.Manual),
                FakeClock.DefaultStart)
            .Value;

    private async Task<Guid> Account()
    {
        var id = Guid.CreateVersion7();
        (await Send(new CreateAccount(id, "Main bank", Currency.Pln, AccountKind.Bank))).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task<Guid> Record(Guid account, decimal balance, DateOnly? on = null)
    {
        var id = Guid.CreateVersion7();
        (await Send(new RecordAccountBalances(null, on ?? Today, null, [], [new AccountBalanceLine(id, account, Money.From(balance, Currency.Pln))])))
            .IsSuccess.ShouldBeTrue();
        clock.Advance(TimeSpan.FromSeconds(1));
        return id;
    }

    private Task<Result> Reverse(Guid entry, DateOnly? on = null, Guid? id = null) =>
        Send(new ReverseBalanceObservation(id ?? Guid.CreateVersion7(), entry, on ?? Today, null, []));

    private async Task<Result> Send(object command)
    {
        var loader = new AccountsStateLoader(accounts, accounts);
        var owner = new FakeOwnerContext();
        var writer = new AccountsJournalWriter(loader, accounts, owner, clock, settings);
        return command switch
        {
            CreateAccount create => await new CreateAccountHandler(loader, accounts, owner).Handle(create, Cancellation),
            ArchiveAccount archive => await new ArchiveAccountHandler(loader, accounts, settings, clock).Handle(archive, Cancellation),
            UnarchiveAccount unarchive => await new UnarchiveAccountHandler(loader, accounts).Handle(unarchive, Cancellation),
            RecordAccountBalances balances => await new RecordAccountBalancesHandler(writer).Handle(balances, Cancellation),
            ReverseBalanceObservation reverse => await new ReverseBalanceObservationHandler(writer).Handle(reverse, Cancellation),
            _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
        };
    }
}
