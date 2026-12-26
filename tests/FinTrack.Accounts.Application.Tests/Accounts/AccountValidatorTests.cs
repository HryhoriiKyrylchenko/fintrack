using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FluentValidation.Results;

namespace FinTrack.Accounts.Application.Tests.Accounts;

/// <summary>
/// The shape checks of the account commands (plan 2 step 3): a name by the bucket-name rules, a currency and a known kind; for recorded
/// balances at least one line, every ID different, each account once, a group with several lines, and balances not below zero.
/// </summary>
public class AccountValidatorTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);

    [Fact]
    public void AnAccount_NeedsAValidName_ACurrency_AndAKnownKind()
    {
        Failures(new CreateAccount(Guid.CreateVersion7(), "Main bank", Currency.Pln, AccountKind.Bank)).ShouldBeEmpty();
        Failures(new CreateAccount(Guid.CreateVersion7(), "", Currency.Pln, AccountKind.Bank)).ShouldBe([("Name", "NotEmptyValidator")]);
        Failures(new CreateAccount(Guid.CreateVersion7(), " Bank", Currency.Pln, AccountKind.Bank)).ShouldBe([("Name", AccountNameRules.NoSurroundingWhiteSpace)]);
        Failures(new CreateAccount(Guid.CreateVersion7(), new string('a', 61), Currency.Pln, AccountKind.Bank)).ShouldBe([("Name", "MaximumLengthValidator")]);
        Failures(new CreateAccount(Guid.CreateVersion7(), new string('a', 60), Currency.Pln, AccountKind.Bank)).ShouldBeEmpty();
        Failures(new CreateAccount(Guid.CreateVersion7(), "Bank", null!, AccountKind.Bank)).ShouldBe([("Currency", "NotNullValidator")]);
        Failures(new CreateAccount(Guid.CreateVersion7(), "Bank", Currency.Pln, (AccountKind)7)).ShouldBe([("Kind", "EnumValidator")]);
    }

    [Fact]
    public void APurpose_MustBeKnown_WhenCreating_AndWhenSetting()
    {
        Failures(new CreateAccount(Guid.CreateVersion7(), "Bank", Currency.Pln, AccountKind.Bank, AccountPurpose.Spending)).ShouldBeEmpty();
        Failures(new CreateAccount(Guid.CreateVersion7(), "Bank", Currency.Pln, AccountKind.Bank, (AccountPurpose)7)).ShouldBe([("Purpose", "EnumValidator")]);
        Pairs(new SetAccountPurposeValidator().Validate(new SetAccountPurpose(Guid.CreateVersion7(), AccountPurpose.Spending))).ShouldBeEmpty();
        Pairs(new SetAccountPurposeValidator().Validate(new SetAccountPurpose(Guid.CreateVersion7(), (AccountPurpose)7))).ShouldBe([("Purpose", "EnumValidator")]);
    }

    [Fact]
    public void ARename_NeedsAValidName()
    {
        Pairs(new RenameAccountValidator().Validate(new RenameAccount(Guid.CreateVersion7(), "Wallet"))).ShouldBeEmpty();
        Pairs(new RenameAccountValidator().Validate(new RenameAccount(Guid.CreateVersion7(), "Wal\tlet"))).ShouldBe([("Name", AccountNameRules.NoControlCharacters)]);
    }

    [Fact]
    public void Balances_OneLineWithOrWithoutAGroup_AndSeveralWithOne_AreValid()
    {
        Failures(Balances(null, Line())).ShouldBeEmpty();
        Failures(Balances(Guid.CreateVersion7(), Line())).ShouldBeEmpty();
        Failures(Balances(Guid.CreateVersion7(), Line(), Line(), Line())).ShouldBeEmpty();
    }

    [Fact]
    public void Balances_NeedALine_AndAGroupWithSeveral_ThatIsNotEmpty()
    {
        Failures(Balances(null)).ShouldBe([("Lines", "NotEmptyValidator")]);
        Failures(Balances(null, Line(), Line())).ShouldBe([("GroupId", "NotNullValidator")]);
        Failures(Balances(Guid.Empty, Line())).ShouldBe([("GroupId", "NotEqualValidator")]);
    }

    [Fact]
    public void Balances_HaveDifferentIds_AndEachAccountOnce()
    {
        var id = Guid.CreateVersion7();
        var account = Guid.CreateVersion7();

        Failures(Balances(Guid.CreateVersion7(), Line(id: id), Line(id: id))).ShouldBe([("Lines", RecordAccountBalancesValidator.DistinctIds)]);
        Failures(Balances(id, Line(id: id))).ShouldBe([("Lines", RecordAccountBalancesValidator.DistinctIds)]);
        Failures(Balances(Guid.CreateVersion7(), Line(account: account), Line(account: account))).ShouldBe([("Lines", RecordAccountBalancesValidator.DistinctAccounts)]);
    }

    [Fact]
    public void ALine_NeedsItsIds_AndABalanceNotBelowZero()
    {
        Failures(Balances(null, Line(id: Guid.Empty))).ShouldBe([("Lines[0].Id", "NotEmptyValidator")]);
        Failures(Balances(null, Line(account: Guid.Empty))).ShouldBe([("Lines[0].AccountId", "NotEmptyValidator")]);
        Failures(Balances(null, new AccountBalanceLine(Guid.CreateVersion7(), Guid.CreateVersion7(), null!))).ShouldBe([("Lines[0].Balance", "NotNullValidator")]);
        Failures(Balances(null, Line(balance: -0.01m))).ShouldBe([("Lines[0].Balance", BalanceObserved.NotNegative)]);
        Failures(Balances(null, Line(balance: 0m))).ShouldBeEmpty();
        Failures(Balances(Guid.CreateVersion7(), Line(), null!)).ShouldBe([("Lines[1]", "NotNullValidator")]);
    }

    [Fact]
    public void Balances_HaveTheNoteAndTagRules()
    {
        Failures(Balances(null, Line()) with { Note = " Statement" }).ShouldContain(("Note", "NoSurroundingWhiteSpace"));
        Failures(Balances(null, Line()) with { Tags = ["a", "A"] }).ShouldContain(("Tags", EntryRules.DistinctTags));
        Failures(Balances(null, Line()) with { Tags = [" a"] }).ShouldContain(("Tags[0]", "NoSurroundingWhiteSpace"));
        Failures(Balances(null, Line()) with { Tags = ["a\tb"] }).ShouldContain(("Tags[0]", AccountNameRules.NoControlCharacters));
        Failures(Balances(null, Line()) with { Tags = ["bank"] }).ShouldBeEmpty();
    }

    private static RecordAccountBalances Balances(Guid? group, params AccountBalanceLine[] lines) => new(group, Today, null, [], lines);

    private static AccountBalanceLine Line(Guid? id = null, Guid? account = null, decimal balance = 10m) =>
        new(id ?? Guid.CreateVersion7(), account ?? Guid.CreateVersion7(), Money.From(balance, Currency.Pln));

    private static List<(string, string)> Failures(CreateAccount command) => Pairs(new CreateAccountValidator().Validate(command));

    private static List<(string, string)> Failures(RecordAccountBalances command) => Pairs(new RecordAccountBalancesValidator().Validate(command));

    private static List<(string, string)> Pairs(ValidationResult result) => [.. result.Errors.Select(error => (error.PropertyName, error.ErrorCode))];
}
