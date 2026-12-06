using FinTrack.Budget.Application.Accounts;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Application.Tests.Histories;
using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;
using BucketKind = FinTrack.Budget.Contracts.V1.Buckets.BucketKind;
using GetJournal = FinTrack.Budget.Contracts.V1.Journal.GetJournal;
using JournalEntryType = FinTrack.Budget.Contracts.V1.Journal.JournalEntryType;

namespace FinTrack.Budget.Application.Tests.Accounts;

/// <summary>
/// Recording accounts' balances (plan 2 C3, step 3) through <see cref="JournalWriter"/>: one <c>BalanceObserved</c> per line in one commit,
/// the failures in their order, repeats (invariant 13), reversals and archived accounts, and the journal's view of an observation.
/// </summary>
public class RecordAccountBalancesHandlerTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);

    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeBudgetStore store;
    private readonly InMemoryBudget budget = new();
    private readonly FakeClock clock = new();

    public RecordAccountBalancesHandlerTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeBudgetStore(log) { Settings = StoredSettings.Of(Currency.Pln, "Europe/Warsaw", "pl-PL") };
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OneLine_WritesOneObservation_UnderTheVersionReadFirst()
    {
        ledger.Version = 3;
        var account = Guid.CreateVersion7();
        store.Accounts.Add(StoredAccounts.Of(account, "Main bank", Currency.Pln));
        var id = Guid.CreateVersion7();

        var result = await new RecordAccountBalancesHandler(new JournalWriter(new BudgetStateLoader(ledger, store), ledger, new FakeOwnerContext(), clock))
            .Handle(new RecordAccountBalances(null, Today.AddDays(-1), "Statement", ["bank"], [new AccountBalanceLine(id, account, Pln(1250.4m))]), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(["version", "settings", "buckets", "accounts", "journal", "version", "commit"]);
        var commit = ledger.Commits.ShouldHaveSingleItem();
        commit.ExpectedVersion.ShouldBe(3);
        commit.Saves.ShouldBeEmpty();
        var observed = commit.Appends.ShouldHaveSingleItem().ShouldBeOfType<BalanceObserved>();
        (observed.Id, observed.AccountId.Value, observed.Balance, observed.OccurredOn, observed.Note, observed.GroupId, observed.RecordedAt)
            .ShouldBe((id, account, Pln(1250.40m), Today.AddDays(-1), "Statement", (Guid?)null, clock.UtcNow));
        observed.Tags.ShouldBe(["bank"]);
    }

    [Fact]
    public async Task SeveralLines_WriteOneObservationEach_InOrder_UnderTheGroup()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var wallet = await Account("Wallet", Currency.Eur);
        var group = Guid.CreateVersion7();
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();

        (await Send(new RecordAccountBalances(group, Today, null, [], [new(first, wallet, Money.From(40m, Currency.Eur)), new(second, bank, Pln(0m))])))
            .IsSuccess.ShouldBeTrue();

        budget.Journal.Select(entry => entry.Id).ShouldBe([first, second]);
        budget.Journal.ShouldAllBe(entry => entry.GroupId == group && entry.OccurredOn == Today);
        budget.Journal.OfType<BalanceObserved>().Select(observed => (observed.AccountId.Value, observed.Balance))
            .ShouldBe([(wallet, Money.From(40m, Currency.Eur)), (bank, Pln(0m))]);
    }

    [Fact]
    public async Task ABalance_MovesNoMoney()
    {
        await Settings();
        var bucket = Guid.CreateVersion7();
        (await Send(new CreateBucket(bucket, "Cushion", Currency.Pln, BucketKind.Savings, null))).IsSuccess.ShouldBeTrue();
        var bank = await Account("Main bank", Currency.Pln);

        await Record(bank, 500m);

        var state = Domain.State.BudgetState.Replay(budget.Buckets, budget.Journal, Today);
        state.Balances.ShouldAllBe(balance => balance.Available.Amount == 0m && balance.NetContributed.Amount == 0m);
    }

    [Fact]
    public async Task AnUnknownAccount_IsNotFound_AndNothingIsWritten()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var version = budget.Version;

        var result = await Send(new RecordAccountBalances(Guid.CreateVersion7(), Today, null, [],
            [new(Guid.CreateVersion7(), bank, Pln(1m)), new(Guid.CreateVersion7(), Guid.CreateVersion7(), Pln(1m))]));

        result.ShouldFailWith(BudgetErrorCodes.AccountNotFound, ErrorKind.NotFound);
        budget.Version.ShouldBe(version);
    }

    [Fact]
    public async Task WithoutSettings_ItIsSettingsNotFound()
    {
        var bank = await Account("Main bank", Currency.Pln);

        (await Send(Line(bank, Pln(1m)))).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task AnArchivedAccount_TakesNoBalance()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);
        (await Send(new ArchiveAccount(bank))).IsSuccess.ShouldBeTrue();

        (await Send(Line(bank, Pln(0m)))).ShouldFailWith(BudgetErrorCodes.AccountArchived, ErrorKind.BusinessRule);
        budget.Journal.ShouldBeEmpty();
    }

    [Fact]
    public async Task ABalanceInAnotherCurrency_IsRefused()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);

        (await Send(Line(bank, Money.From(10m, Currency.Eur)))).ShouldFailWith(BudgetErrorCodes.AccountCurrencyMismatch, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task ABalanceOfTomorrow_IsRefused_AndOneOfToday_IsNot()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);

        (await Send(Line(bank, Pln(10m), Today.AddDays(1)))).ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);
        (await Send(Line(bank, Pln(10m), Today))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task AnArchivedAccount_IsReportedBeforeTheEntriesOwnRules_AndTheFirstFailingLineCounts()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var wallet = await Account("Wallet", Currency.Pln);
        (await Send(new ArchiveAccount(wallet))).IsSuccess.ShouldBeTrue();

        var result = await Send(new RecordAccountBalances(Guid.CreateVersion7(), Today.AddDays(1), null, [],
            [new(Guid.CreateVersion7(), bank, Money.From(1m, Currency.Eur)), new(Guid.CreateVersion7(), wallet, Pln(0m))]));

        result.Errors.Select(error => ((AppError)error).Code).ShouldBe([BudgetErrorCodes.AccountArchived]);
    }

    [Fact]
    public async Task ARepeat_WithTheSameContent_WritesNothing_EvenAfterTheAccountWasArchived()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var command = Line(bank, Pln(0m));
        (await Send(command)).IsSuccess.ShouldBeTrue();
        (await Send(new ArchiveAccount(bank))).IsSuccess.ShouldBeTrue();
        var version = budget.Version;

        (await Send(command)).IsSuccess.ShouldBeTrue();

        budget.Version.ShouldBe(version);
        budget.Journal.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ARepeat_WithOtherContent_IsIdReused()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var command = Line(bank, Pln(10m));
        await Send(command);

        (await Send(command with { Lines = [command.Lines[0] with { Balance = Pln(11m) }] }))
            .ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { OccurredOn = Today.AddDays(-1) })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
    }

    [Fact]
    public async Task AnObservation_CanBeReversed_AndThenCountsAsNeverRecorded()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);
        await Record(bank, 300m, Today.AddDays(-3));
        var later = await Record(bank, 200m, Today.AddDays(-1));

        (await Reverse(later)).IsSuccess.ShouldBeTrue();

        var listed = (await new GetAccountsHandler(new BudgetStateLoader(budget, budget), clock).Handle(new GetAccounts(), Cancellation)).Value;
        listed.ShouldHaveSingleItem().LatestBalance.ShouldBe(Pln(300m));
        listed[0].LatestBalanceOn.ShouldBe(Today.AddDays(-3));
    }

    [Fact]
    public async Task AnObservationOfAnArchivedAccount_CannotBeReversed()
    {
        await Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var zero = await Record(bank, 0m);
        (await Send(new ArchiveAccount(bank))).IsSuccess.ShouldBeTrue();

        (await Reverse(zero)).ShouldFailWith(BudgetErrorCodes.AccountArchived, ErrorKind.BusinessRule);

        // Unarchived again, it can.
        (await Send(new UnarchiveAccount(bank))).IsSuccess.ShouldBeTrue();
        (await Reverse(zero)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task TheJournal_ShowsTheBalanceAndTheAccount_AndNoBucketsJournalShowsIt()
    {
        await Settings();
        var bucket = Guid.CreateVersion7();
        (await Send(new CreateBucket(bucket, "Cushion", Currency.Pln, BucketKind.Savings, null))).IsSuccess.ShouldBeTrue();
        var bank = await Account("Main bank", Currency.Pln);
        var observed = await Record(bank, 0m);
        var reversal = Guid.CreateVersion7();
        (await Send(new ReverseEntry(reversal, observed, Today, null, []))).IsSuccess.ShouldBeTrue();

        var handler = new GetJournalHandler(new BudgetStateLoader(budget, budget));
        var page = (await handler.Handle(new GetJournal(), Cancellation)).Value;
        var dto = page.Entries.Single(entry => entry.Id == observed);
        (dto.Type, dto.Amount, dto.AccountId, dto.BucketId, dto.ReversedBy).ShouldBe((JournalEntryType.BalanceObserved, (Money?)Pln(0m), (Guid?)bank, (Guid?)null, (Guid?)reversal));
        page.Entries.Single(entry => entry.Id == reversal).AccountId.ShouldBeNull();

        (await handler.Handle(new GetJournal(BucketId: bucket), Cancellation)).Value.Entries.ShouldBeEmpty();
    }

    private async Task Settings() =>
        (await Send(new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL"))).IsSuccess.ShouldBeTrue();

    private async Task<Guid> Account(string name, Currency currency)
    {
        var id = Guid.CreateVersion7();
        (await Send(new CreateAccount(id, name, currency, AccountKind.Bank))).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task<Guid> Record(Guid account, decimal balance, DateOnly? on = null)
    {
        var command = Line(account, Pln(balance), on);
        (await Send(command)).IsSuccess.ShouldBeTrue();
        clock.Advance(TimeSpan.FromSeconds(1));
        return command.Lines[0].Id;
    }

    private Task<Result> Reverse(Guid entry) => Send(new ReverseEntry(Guid.CreateVersion7(), entry, Today, null, []));

    private static RecordAccountBalances Line(Guid account, Money balance, DateOnly? on = null) =>
        new(null, on ?? Today, null, [], [new AccountBalanceLine(Guid.CreateVersion7(), account, balance)]);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private async Task<Result> Send(object command)
    {
        var loader = new BudgetStateLoader(budget, budget);
        var owner = new FakeOwnerContext();
        return command switch
        {
            SaveOwnerSettings save => await new SaveOwnerSettingsHandler(loader, budget, owner, clock).Handle(save, Cancellation),
            CreateBucket create => await new CreateBucketHandler(loader, budget, owner).Handle(create, Cancellation),
            CreateAccount create => await new CreateAccountHandler(loader, budget, owner).Handle(create, Cancellation),
            ArchiveAccount archive => await new ArchiveAccountHandler(loader, budget, clock).Handle(archive, Cancellation),
            UnarchiveAccount unarchive => await new UnarchiveAccountHandler(loader, budget).Handle(unarchive, Cancellation),
            RecordAccountBalances balances => await new RecordAccountBalancesHandler(new JournalWriter(loader, budget, owner, clock)).Handle(balances, Cancellation),
            ReverseEntry reverse => await new ReverseEntryHandler(new JournalWriter(loader, budget, owner, clock), new JournalEntryDependencies()).Handle(reverse, Cancellation),
            _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
        };
    }
}
