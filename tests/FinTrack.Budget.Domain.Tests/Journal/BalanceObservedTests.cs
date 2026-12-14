using FinTrack.Budget.Domain.Accounts;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Domain.Tests.Journal;

/// <summary>
/// <c>BalanceObserved</c> (ARCHITECTURE 4.2, 4.8, plan 2 C2): the balance an account held on a day. It records a state, not a movement,
/// so zero is a valid balance (the one exception to "every amount is above zero"); never below zero, always in the account's currency,
/// never in the future. Moves no money and is not a definition entry.
/// </summary>
public class BalanceObservedTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));
    private static readonly JournalEntryId EntryId = JournalEntryId.From(Guid.Parse("01900000-0000-7000-8000-0000000000aa"));
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly EntryInfo Info = new("Statement", ["bank"], EntrySource.Manual);
    private static readonly Account Bank = Account.Create(AccountId.From(Guid.Parse("01900000-0000-7000-8000-000000000001")), Owner, "Main bank", Currency.Pln, AccountKind.Bank, []).Value;

    [Fact]
    public void AnObservation_HoldsTheValues_AndIsNotADefinitionEntry()
    {
        var observed = Create(Pln(1250.40m), Today.AddDays(-2), Info).Value;

        observed.Id.ShouldBe(EntryId.Value);
        observed.OwnerId.ShouldBe(Owner);
        observed.AccountId.ShouldBe(Bank.AccountId);
        observed.Balance.ShouldBe(Pln(1250.40m));
        observed.OccurredOn.ShouldBe(Today.AddDays(-2));
        observed.RecordedAt.ShouldBe(FakeClock.DefaultStart);
        observed.Note.ShouldBe("Statement");
        observed.Tags.ShouldBe(["bank"]);
        observed.GroupId.ShouldBeNull();
        observed.Source.ShouldBe(EntrySource.Manual);
        observed.ExternalId.ShouldBeNull();
        observed.SchemaVersion.ShouldBe(BalanceObserved.CurrentSchemaVersion);
        observed.ShouldNotBeAssignableTo<IDefinitionEntry>();
    }

    [Fact]
    public void ABalanceOfZero_IsAccepted_AndMayBeDatedToday() =>
        Create(Money.Zero(Currency.Pln), Today, Info).Value.Balance.Amount.ShouldBe(0m);

    [Fact]
    public void ItCarriesTheGroupOfItsInfo()
    {
        var group = Guid.CreateVersion7();

        Create(Pln(1m), Today, new EntryInfo(null, [], EntrySource.Manual, group)).Value.GroupId.ShouldBe(group);
    }

    [Fact]
    public void ANegativeBalance_IsRefused_AtTheBalance()
    {
        var error = Create(Pln(-0.01m), Today, Info).ShouldFailWith(ErrorCodes.ValidationFailed, ErrorKind.Validation);

        error.Parameters["field"].ShouldBe("balance");
        error.Parameters["rule"].ShouldBe(BalanceObserved.NotNegative);
    }

    [Fact]
    public void ABalanceInAnotherCurrencyThanTheAccounts_IsCurrencyMismatch() =>
        Create(Money.From(10m, Currency.Eur), Today, Info).ShouldFailWith(BudgetErrorCodes.AccountCurrencyMismatch, ErrorKind.BusinessRule);

    [Fact]
    public void ADayAfterToday_IsDateInFuture() =>
        Create(Pln(10m), Today.AddDays(1), Info).ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);

    [Fact]
    public void EveryBrokenRule_IsReported()
    {
        var result = Create(Money.From(-1m, Currency.Eur), Today.AddDays(1), Info);

        result.Errors.Cast<AppError>().Select(error => error.Code).ShouldBe(
            [ErrorCodes.ValidationFailed, BudgetErrorCodes.AccountCurrencyMismatch, BudgetErrorCodes.EntryDateInFuture]);
    }

    [Fact]
    public void SameContent_IgnoresOnlyTheRecordedTime()
    {
        var observed = Create(Pln(10m), Today, Info).Value;

        observed.HasSameContent(BalanceObserved.Create(EntryId, Owner, Bank, Pln(10m), Today, Today, Info, FakeClock.DefaultStart.AddHours(1)).Value).ShouldBeTrue();
        observed.HasSameContent(Create(Pln(10.01m), Today, Info).Value).ShouldBeFalse();
        observed.HasSameContent(Create(Pln(10m), Today.AddDays(-1), Info).Value).ShouldBeFalse();
        observed.HasSameContent(Create(Pln(10m), Today, EntryInfo.None).Value).ShouldBeFalse();

        var other = Account.Create(AccountId.From(Guid.CreateVersion7()), Owner, "Cash box", Currency.Pln, AccountKind.Cash, []).Value;
        observed.HasSameContent(BalanceObserved.Create(EntryId, Owner, other, Pln(10m), Today, Today, Info, FakeClock.DefaultStart).Value).ShouldBeFalse();
    }

    private static Result<BalanceObserved> Create(Money balance, DateOnly occurredOn, EntryInfo info) =>
        BalanceObserved.Create(EntryId, Owner, Bank, balance, occurredOn, Today, info, FakeClock.DefaultStart);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
