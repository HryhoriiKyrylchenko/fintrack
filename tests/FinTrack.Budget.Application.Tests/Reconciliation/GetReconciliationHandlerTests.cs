using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Budget.Application.Reconciliation;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using System.Text.Json;
using FinTrack.Shared.Kernel.Json;
using FluentResults;
using AccountsReversal = FinTrack.Accounts.Domain.Journal.Reversal;
using DomainAdjustmentDirection = FinTrack.Budget.Domain.Journal.AdjustmentDirection;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>
/// <c>GetReconciliation</c> against in-memory fakes (plan 2 step 4): the buckets side (<c>Available</c> of the savings buckets that count)
/// against the accounts side, per currency, the reasons that leave the difference out, and the proposed adjustment with its trial.
/// The accounts side is the Accounts context's answer to <c>GetAccountBalancesOn</c> (plan 2 step 17, C22), given by its real handler on an
/// in-memory Accounts store (<see cref="AccountsSide"/>). Today is 15 January 2026.
/// </summary>
public class GetReconciliationHandlerTests
{
    private static readonly DateOnly Today = ReadScenario.Today;

    private readonly ReadScenario scenario = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BeforeTheFirstRun_IsSettingsNotFound()
    {
        scenario.Store.Settings = null;

        (await Reconcile()).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task ADayAfterToday_IsRefused_AndNeverClamped()
    {
        (await Reconcile(Today.AddDays(1))).ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task Today_IsInTheOwnersTimeZone()
    {
        // 23:30 UTC on 15 January is already 16 January in Warsaw.
        scenario.Clock.Set(new DateTimeOffset(2026, 1, 15, 23, 30, 0, TimeSpan.Zero));

        (await Reconcile(Today.AddDays(1))).IsSuccess.ShouldBeTrue();
        (await Reconcile(Today.AddDays(2))).ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task WithoutAnAsOf_TheAnswerIsForToday()
    {
        var main = scenario.Savings("Main");
        var bank = scenario.Account("Bank");
        scenario.Opening(main, 100m, daysAgo: 20);
        scenario.Observe(bank, 100m, daysAgo: 0);

        Json((await Reconcile()).Value).ShouldBe(Json((await Reconcile(Today)).Value));
    }

    [Fact]
    public async Task WithNothingAtAll_TheAnswerIsEmpty()
    {
        (await Reconcile()).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task Figures_EqualAHandComputation_WithLoansIntoABucketAndToTheOutside_InTwoCurrencies()
    {
        // PLN: Main 1000 + 500 = 1500 contributed. Main lends 400 into Trip (Trip 300 + 400 = 700) and 100 to the outside; 50 of the
        // first loan is repaid from the outside. Main: 1500 - (350 + 100) = 1050 available. Trip spends 200: 500. Together 1550, not 1950.
        var main = scenario.Savings("Main");
        var trip = scenario.Savings("Trip");
        scenario.Opening(main, 1000m, daysAgo: 30);
        scenario.Deposit(main, 500m, daysAgo: 20);
        scenario.Deposit(trip, 300m, daysAgo: 20);
        var intoTrip = scenario.Borrow(main, 400m, daysAgo: 10, destination: trip);
        scenario.Borrow(main, 100m, daysAgo: 8);
        scenario.Repay(intoTrip, 50m, daysAgo: 6);
        scenario.Spend(trip, 200m, daysAgo: 5);

        // EUR: Euro holds 500; Unallocated holds 20 after an adjustment up.
        var euro = scenario.Savings("Euro", Currency.Eur);
        var spare = scenario.Unallocated(Currency.Eur);
        scenario.Opening(euro, 500m, daysAgo: 30);
        scenario.Adjust(spare, 20m, DomainAdjustmentDirection.Increase, daysAgo: 10);

        var bank = scenario.Account("Bank");
        var cash = scenario.Account("Cash");
        var euroAccount = scenario.Account("Euro account", Currency.Eur);
        scenario.Observe(bank, 1200m, daysAgo: 3);
        scenario.Observe(cash, 400m, daysAgo: 1);
        scenario.Observe(euroAccount, 505m, daysAgo: 2);

        var rows = (await Reconcile()).Value;

        rows.Select(row => row.Currency).ShouldBe([Currency.Eur, Currency.Pln]);

        var eur = rows[0];
        eur.BucketsAvailable.ShouldBe(Eur(520m));
        eur.Accounts.ShouldBe([new ReconciliationAccountDto(euroAccount.Id, Eur(505m), Today.AddDays(-2))]);
        eur.Difference.ShouldBe(Eur(-15m));
        eur.Reason.ShouldBeNull();
        eur.MixedDates.ShouldBeFalse();
        eur.ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(Currency.Eur, Eur(15m), AdjustmentDirection.Decrease));

        var pln = rows[1];
        pln.BucketsAvailable.ShouldBe(Pln(1550m));
        pln.Accounts.ShouldBe(
            [new ReconciliationAccountDto(bank.Id, Pln(1200m), Today.AddDays(-3)), new ReconciliationAccountDto(cash.Id, Pln(400m), Today.AddDays(-1))],
            ignoreOrder: true);
        pln.Difference.ShouldBe(Pln(50m));
        pln.Reason.ShouldBeNull();
        pln.MixedDates.ShouldBeTrue();
        pln.ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(Currency.Pln, Pln(50m), AdjustmentDirection.Increase));
    }

    [Fact]
    public async Task AccountsCreatedAtTheSameInstant_AreListedByTheirId()
    {
        var first = scenario.Account("First");
        var second = scenario.Account("Second");
        scenario.Observe(first, 1m);
        scenario.Observe(second, 2m);

        var row = (await Reconcile()).Value.ShouldHaveSingleItem();

        row.Accounts.Select(account => account.AccountId).ShouldBe(new[] { first.Id, second.Id }.OrderBy(id => id));
    }

    [Fact]
    public async Task AnInvestmentBucket_IsLeftOut_AndHasNoRowOfItsOwn()
    {
        var crypto = scenario.Investment("Coins", Currency.Usd);
        scenario.Deposit(crypto, 900m, daysAgo: 5);
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 20);

        var rows = (await Reconcile()).Value;

        rows.Select(row => row.Currency).ShouldBe([Currency.Pln]);
        rows.Single().BucketsAvailable.ShouldBe(Pln(100m));
    }

    [Fact]
    public async Task AnArchivedAccount_IsLeftOutToday_ButCountedOnADayItHeldMoney()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        var old = scenario.Account("Old", status: AccountStatus.Archived);
        var bank = scenario.Account("Bank");
        scenario.Observe(old, 40m, daysAgo: 20);
        scenario.Observe(old, 0m, daysAgo: 5);
        scenario.Observe(bank, 60m, daysAgo: 20);
        scenario.Observe(bank, 100m, daysAgo: 4);

        var today = (await Reconcile()).Value.Single();
        var past = (await Reconcile(Today.AddDays(-10))).Value.Single();

        today.Accounts.Select(account => account.AccountId).ShouldBe([bank.Id]);
        today.Difference.ShouldBe(Pln(0m));
        past.Accounts.Select(account => account.AccountId).ShouldBe(new[] { old.Id, bank.Id }.OrderBy(id => id));
        past.Difference.ShouldBe(Pln(0m));
        past.MixedDates.ShouldBeFalse();
    }

    [Fact]
    public async Task AnArchivedAccountWithoutABalance_NeverMakesABalanceMissing()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        var bank = scenario.Account("Bank");
        scenario.Account("Never used", status: AccountStatus.Archived);
        scenario.Observe(bank, 100m);

        var row = (await Reconcile()).Value.Single();

        row.Reason.ShouldBeNull();
        row.Accounts.Select(account => account.AccountId).ShouldBe([bank.Id]);
    }

    [Fact]
    public async Task AnArchivedBucket_CountsOnADayItHeldMoney_AndNotToday()
    {
        var gone = scenario.Savings("Gone", status: BucketStatus.Archived);
        var main = scenario.Savings("Main");
        scenario.Opening(gone, 100m, daysAgo: 30);
        scenario.Spend(gone, 100m, daysAgo: 5);
        scenario.Opening(main, 10m, daysAgo: 30);
        var bank = scenario.Account("Bank");
        scenario.Observe(bank, 110m, daysAgo: 20);

        var past = (await Reconcile(Today.AddDays(-10))).Value.Single();
        var today = (await Reconcile()).Value.Single();

        past.BucketsAvailable.ShouldBe(Pln(110m));
        past.Difference.ShouldBe(Pln(0m));
        today.BucketsAvailable.ShouldBe(Pln(10m));
    }

    [Fact]
    public async Task AnArchivedEmptyBucket_GivesNoRowOfItsCurrency()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        scenario.Observe(scenario.Account("Bank"), 100m);
        scenario.Savings("Closed euro", Currency.Eur, BucketStatus.Archived);

        (await Reconcile()).Value.Select(row => row.Currency).ShouldBe([Currency.Pln]);
    }

    [Fact]
    public async Task AnActiveEmptyUnallocated_GivesARowWithNoAccountsAsTheReason()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        scenario.Observe(scenario.Account("Bank"), 100m);
        scenario.Unallocated(Currency.Eur);

        var row = (await Reconcile()).Value.Single(candidate => candidate.Currency == Currency.Eur);

        row.Reason.ShouldBe(BudgetErrorCodes.ReconciliationNoAccounts);
        row.BucketsAvailable.ShouldBe(Eur(0m));
    }

    [Fact]
    public async Task AMissingBalance_LeavesTheDifferenceOut_WithItsReason_AndNamesTheAccountByItsRow()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        var bank = scenario.Account("Bank");
        var spare = scenario.Account("Spare");
        scenario.Observe(bank, 100m, daysAgo: 2);

        var row = (await Reconcile()).Value.Single();

        row.Reason.ShouldBe(BudgetErrorCodes.ReconciliationBalanceMissing);
        row.Difference.ShouldBeNull();
        row.ProposedAdjustment.ShouldBeNull();
        row.BucketsAvailable.ShouldBe(Pln(100m));
        row.Accounts.Single(account => account.AccountId == spare.Id).ShouldBe(new ReconciliationAccountDto(spare.Id, null, null));
        row.Accounts.Single(account => account.AccountId == bank.Id).Balance.ShouldBe(Pln(100m));
    }

    [Fact]
    public async Task ABalanceRecordedAfterTheDay_DoesNotCountOnIt()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        var bank = scenario.Account("Bank");
        scenario.Observe(bank, 100m, daysAgo: 2);

        var row = (await Reconcile(Today.AddDays(-10))).Value.Single();

        row.Reason.ShouldBe(BudgetErrorCodes.ReconciliationBalanceMissing);
        row.Accounts.Single().ShouldBe(new ReconciliationAccountDto(bank.Id, null, null));
    }

    [Fact]
    public async Task BucketsWithoutAnAccount_GiveNoAccountsAsTheReason_AndNoProposal()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);

        var row = (await Reconcile()).Value.Single();

        row.Reason.ShouldBe(BudgetErrorCodes.ReconciliationNoAccounts);
        row.Accounts.ShouldBeEmpty();
        row.Difference.ShouldBeNull();
        row.ProposedAdjustment.ShouldBeNull();
        row.BucketsAvailable.ShouldBe(Pln(100m));
    }

    [Fact]
    public async Task AnAccountWithoutABucket_HasAZeroBucketsSide_AndProposesAnIncreaseOfUnallocated()
    {
        var bank = scenario.Account("Bank", Currency.Eur);
        scenario.Observe(bank, 80m, daysAgo: 3);

        var row = (await Reconcile()).Value.Single();

        row.BucketsAvailable.ShouldBe(Eur(0m));
        row.Difference.ShouldBe(Eur(80m));
        row.ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(Currency.Eur, Eur(80m), AdjustmentDirection.Increase));
    }

    [Fact]
    public async Task Balances_OfDifferentDays_AreFlaggedNotRefused_AndOfOneDayAreNot()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        var bank = scenario.Account("Bank");
        var cash = scenario.Account("Cash");
        scenario.Observe(bank, 60m, daysAgo: 2);
        scenario.Observe(cash, 40m, daysAgo: 1);

        var mixed = (await Reconcile()).Value.Single();
        scenario.Observe(bank, 60m, daysAgo: 1);
        var same = (await Reconcile()).Value.Single();

        mixed.MixedDates.ShouldBeTrue();
        mixed.Difference.ShouldBe(Pln(0m));
        same.MixedDates.ShouldBeFalse();
    }

    [Fact]
    public async Task MixedDates_AreComputedOverTheAccountsThatHaveABalance_AlsoWithAReason()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        var bank = scenario.Account("Bank");
        var cash = scenario.Account("Cash");
        scenario.Account("Spare");
        scenario.Observe(bank, 60m, daysAgo: 2);
        scenario.Observe(cash, 40m, daysAgo: 1);

        var row = (await Reconcile()).Value.Single();

        row.Reason.ShouldBe(BudgetErrorCodes.ReconciliationBalanceMissing);
        row.MixedDates.ShouldBeTrue();
    }

    [Fact]
    public async Task OneAccountWithABalance_IsNeverMixed()
    {
        var bank = scenario.Account("Bank");
        scenario.Account("Spare");
        scenario.Observe(bank, 60m);

        (await Reconcile()).Value.Single().MixedDates.ShouldBeFalse();
    }

    [Fact]
    public async Task ZeroDifference_HasNoProposal()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        scenario.Observe(scenario.Account("Bank"), 100m);

        var row = (await Reconcile()).Value.Single();

        row.Difference.ShouldBe(Pln(0m));
        row.ProposedAdjustment.ShouldBeNull();
    }

    [Fact]
    public async Task AnIncrease_NamesUnallocated_EvenWhenItDoesNotExistYet()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        scenario.Observe(scenario.Account("Bank"), 130m);

        (await Reconcile()).Value.Single().ProposedAdjustment
            .ShouldBe(new ProposedAdjustmentDto(Currency.Pln, Pln(30m), AdjustmentDirection.Increase));
    }

    [Fact]
    public async Task ADecrease_IsPreselected_WhenUnallocatedHoldsEnough()
    {
        var spare = scenario.Unallocated(Currency.Pln);
        scenario.Adjust(spare, 100m, DomainAdjustmentDirection.Increase, daysAgo: 20);
        scenario.Observe(scenario.Account("Bank"), 70m);

        (await Reconcile()).Value.Single().ProposedAdjustment
            .ShouldBe(new ProposedAdjustmentDto(Currency.Pln, Pln(30m), AdjustmentDirection.Decrease));
    }

    [Fact]
    public async Task ADecrease_OfExactlyWhatUnallocatedHolds_IsPreselected()
    {
        var spare = scenario.Unallocated(Currency.Pln);
        scenario.Adjust(spare, 100m, DomainAdjustmentDirection.Increase, daysAgo: 20);
        scenario.Observe(scenario.Account("Bank"), 0m);

        (await Reconcile()).Value.Single().ProposedAdjustment
            .ShouldBe(new ProposedAdjustmentDto(Currency.Pln, Pln(100m), AdjustmentDirection.Decrease));
    }

    [Fact]
    public async Task ADecrease_IsNotPreselected_WhenUnallocatedHoldsLess()
    {
        var spare = scenario.Unallocated(Currency.Pln);
        var main = scenario.Savings("Main");
        scenario.Adjust(spare, 10m, DomainAdjustmentDirection.Increase, daysAgo: 20);
        scenario.Opening(main, 100m, daysAgo: 20);
        scenario.Observe(scenario.Account("Bank"), 70m);

        (await Reconcile()).Value.Single().ProposedAdjustment
            .ShouldBe(new ProposedAdjustmentDto(null, Pln(40m), AdjustmentDirection.Decrease));
    }

    [Fact]
    public async Task ADecrease_IsNotPreselected_WhenUnallocatedDoesNotExist()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 20);
        scenario.Observe(scenario.Account("Bank"), 70m);

        (await Reconcile()).Value.Single().ProposedAdjustment
            .ShouldBe(new ProposedAdjustmentDto(null, Pln(30m), AdjustmentDirection.Decrease));
    }

    [Fact]
    public async Task ADecrease_IsNotPreselected_WhenUnallocatedHoldsEnoughOnTheDayButDipsBelowZeroLater()
    {
        var spare = scenario.Unallocated(Currency.Pln);
        scenario.Adjust(spare, 100m, DomainAdjustmentDirection.Increase, daysAgo: 20);
        scenario.Observe(scenario.Account("Bank"), 50m, daysAgo: 6);
        scenario.Adjust(spare, 80m, DomainAdjustmentDirection.Decrease, daysAgo: 2);

        var onTheDay = (await Reconcile(Today.AddDays(-5))).Value.Single();

        onTheDay.Difference.ShouldBe(Pln(-50m));
        onTheDay.ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(null, Pln(50m), AdjustmentDirection.Decrease));
    }

    [Fact]
    public async Task ADecrease_IsPreselected_WhenLaterEntriesLeaveRoomForIt()
    {
        var spare = scenario.Unallocated(Currency.Pln);
        scenario.Adjust(spare, 100m, DomainAdjustmentDirection.Increase, daysAgo: 20);
        scenario.Observe(scenario.Account("Bank"), 50m, daysAgo: 6);
        scenario.Adjust(spare, 50m, DomainAdjustmentDirection.Decrease, daysAgo: 2);

        (await Reconcile(Today.AddDays(-5))).Value.Single().ProposedAdjustment
            .ShouldBe(new ProposedAdjustmentDto(Currency.Pln, Pln(50m), AdjustmentDirection.Decrease));
    }

    [Fact]
    public async Task AnEntryReversedLater_CountsAsIfItNeverHappened_OnAPastDay()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        var deposit = scenario.Deposit(main, 50m, daysAgo: 20);
        scenario.Reverse(deposit, daysAgo: 1);
        scenario.Observe(scenario.Account("Bank"), 100m, daysAgo: 12);

        (await Reconcile(Today.AddDays(-10))).Value.Single().BucketsAvailable.ShouldBe(Pln(100m));
    }

    [Fact]
    public async Task ADayBeforeTheFirstEntry_IsAnOrdinaryAnswer()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        scenario.Account("Bank");

        var row = (await Reconcile(Today.AddDays(-60))).Value.Single();

        row.BucketsAvailable.ShouldBe(Pln(0m));
        row.Reason.ShouldBe(BudgetErrorCodes.ReconciliationBalanceMissing);
    }

    [Fact]
    public async Task TheAnswerIsTheSameTwice_AndWritesNothing()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        scenario.Observe(scenario.Account("Bank"), 80m);

        var first = (await Reconcile()).Value;
        var second = (await Reconcile()).Value;

        Json(second).ShouldBe(Json(first));
        scenario.Ledger.Commits.ShouldBeEmpty();
        scenario.Accounts.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheAccountsAreAskedForTheDay_OnceBudgetIsRead()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        scenario.Observe(scenario.Account("Bank"), 100m, daysAgo: 12);

        (await Reconcile(Today.AddDays(-10))).IsSuccess.ShouldBeTrue();

        scenario.Accounts.AskedOn.ShouldBe([Today.AddDays(-10)]);
        scenario.Log.Calls.ShouldBe(["version", "settings", "buckets", "journal", "version", "balances"]);
    }

    [Fact]
    public async Task WithoutAnAsOf_TheAccountsAreAskedForTodayInTheOwnersTimeZone()
    {
        // 23:30 UTC on 15 January is already 16 January in Warsaw.
        scenario.Clock.Set(new DateTimeOffset(2026, 1, 15, 23, 30, 0, TimeSpan.Zero));

        (await Reconcile()).IsSuccess.ShouldBeTrue();

        scenario.Accounts.AskedOn.ShouldBe([Today.AddDays(1)]);
    }

    [Fact]
    public async Task WithoutSettings_TheAccountsAreNeverAsked()
    {
        scenario.Store.Settings = null;

        (await Reconcile()).IsFailed.ShouldBeTrue();

        scenario.Accounts.AskedOn.ShouldBeEmpty();
    }

    [Fact]
    public async Task ForADayAfterToday_TheAccountsAreNeverAsked()
    {
        (await Reconcile(Today.AddDays(1))).IsFailed.ShouldBeTrue();

        scenario.Accounts.AskedOn.ShouldBeEmpty();
    }

    [Fact]
    public async Task AFailureOfTheAccountsQuery_IsPassedOnAsItIs()
    {
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        scenario.Accounts.Failure = AppError.Conflict(ErrorCodes.ConcurrencyConflict);

        (await Reconcile()).ShouldFailWith(ErrorCodes.ConcurrencyConflict, ErrorKind.Conflict);
    }

    [Fact]
    public async Task AReversedBalance_DoesNotCount_WhateverTheDateOfItsReversal()
    {
        // Accounts' answer is as known today: a reversal dated after the day still takes the balance out (plan 2 C6, step 4).
        var main = scenario.Savings("Main");
        scenario.Opening(main, 100m, daysAgo: 30);
        var bank = scenario.Account("Bank");
        scenario.Observe(bank, 100m, daysAgo: 20);
        var wrong = scenario.Observe(bank, 130m, daysAgo: 12);
        scenario.Accounts.Store(AccountsReversal.Create(
            JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, wrong.EntryId, Today, Today, EntryInfo.None, FakeClock.DefaultStart).Value);

        var row = (await Reconcile(Today.AddDays(-10))).Value.Single();

        row.Accounts.ShouldBe([new ReconciliationAccountDto(bank.Id, Pln(100m), Today.AddDays(-20))]);
        row.Difference.ShouldBe(Pln(0m));
    }

    private async Task<Result<IReadOnlyList<ReconciliationDto>>> Reconcile(DateOnly? asOf = null) =>
        await new GetReconciliationHandler(scenario.Loader, scenario.Clock, scenario.Accounts).Handle(new GetReconciliation(asOf), Cancellation);

    private static string Json(IReadOnlyList<ReconciliationDto> rows) => JsonSerializer.Serialize(rows, FinTrackJson.Options);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static Money Eur(decimal amount) => Money.From(amount, Currency.Eur);
}
