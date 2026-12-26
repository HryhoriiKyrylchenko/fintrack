using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;

namespace FinTrack.Accounts.Domain.Tests.Accounts;

/// <summary>
/// Accounts (ARCHITECTURE 14.2, plan 2 C2 and step 3): where money physically is. Names follow the bucket rules among the owner's
/// active accounts; currency and kind are fixed at creation; an account is archived only when its balance today is zero or it has
/// none, and can be unarchived unless an active account has taken its name.
/// </summary>
public class AccountTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));

    [Fact]
    public void Create_HoldsTheValues_AndIsActive()
    {
        var id = NewId();

        var account = Account.Create(id, Owner, "Main bank", Currency.Pln, AccountKind.Bank, [], AccountPurpose.Savings).Value;

        account.Id.ShouldBe(id.Value);
        account.AccountId.ShouldBe(id);
        account.OwnerId.ShouldBe(Owner);
        account.Name.ShouldBe("Main bank");
        account.Currency.ShouldBe(Currency.Pln);
        account.Kind.ShouldBe(AccountKind.Bank);
        account.Status.ShouldBe(AccountStatus.Active);
        account.Version.ShouldBe(0);
        account.SchemaVersion.ShouldBe(Account.CurrentSchemaVersion);
    }

    [Theory]
    [InlineData("main bank")]
    [InlineData("MAIN BANK")]
    [InlineData("Main bank")]
    public void Create_WithTheNameOfAnActiveAccount_InAnyCase_IsNameTaken(string name)
    {
        var existing = Create("Main bank");

        Account.Create(NewId(), Owner, name, Currency.Eur, AccountKind.Cash, [existing], AccountPurpose.Savings)
            .ShouldFailWith(AccountsErrorCodes.AccountNameTaken, ErrorKind.BusinessRule);
    }

    [Fact]
    public void NameComparison_FoldsPolishLettersAndUnicodeForms()
    {
        // "Lodz cafe" with Polish letters and an accented e, then in lower case with the accent as a combining character.
        var existing = Create("\u0141\u00F3d\u017A caf\u00E9");

        Account.Create(NewId(), Owner, "\u0142\u00F3d\u017A cafe\u0301", Currency.Pln, AccountKind.Bank, [existing], AccountPurpose.Savings)
            .ShouldFailWith(AccountsErrorCodes.AccountNameTaken, ErrorKind.BusinessRule);
    }

    [Fact]
    public void Create_WithTheNameOfAnArchivedAccount_IsAllowed()
    {
        var archived = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Archived);

        Account.Create(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, [archived], AccountPurpose.Savings).IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" Main bank")]
    [InlineData("Main bank ")]
    [InlineData("Main\tbank")]
    [InlineData("Main\nbank")]
    public void Create_WithAnInvalidName_IsABug(string name) =>
        Should.Throw<ArgumentException>(() => Account.Create(NewId(), Owner, name, Currency.Pln, AccountKind.Bank, [], AccountPurpose.Savings));

    [Fact]
    public void Create_WithANameOfSixtyCharacters_IsAllowed_AndSixtyOneIsABug()
    {
        Account.Create(NewId(), Owner, new string('a', 60), Currency.Pln, AccountKind.Other, [], AccountPurpose.Savings).IsSuccess.ShouldBeTrue();
        Should.Throw<ArgumentException>(() => Account.Create(NewId(), Owner, new string('a', 61), Currency.Pln, AccountKind.Other, [], AccountPurpose.Savings));
    }

    [Fact]
    public void Rename_KeepsIdentityAndVersion()
    {
        var account = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Active, version: 4);

        var renamed = account.Rename("Salary account", [account]).Value;

        renamed.Name.ShouldBe("Salary account");
        renamed.Id.ShouldBe(account.Id);
        renamed.Version.ShouldBe(4);
        renamed.Currency.ShouldBe(Currency.Pln);
        renamed.Kind.ShouldBe(AccountKind.Bank);
        account.Name.ShouldBe("Main bank");
    }

    [Fact]
    public void Rename_ToAChangeOfCaseOnly_IsARename()
    {
        var account = Create("Main bank");

        account.Rename("MAIN BANK", [account]).Value.Name.ShouldBe("MAIN BANK");
    }

    [Fact]
    public void Rename_ToTheNameOfAnotherActiveAccount_IsNameTaken()
    {
        var account = Create("Main bank");
        var other = Create("Cash box");

        account.Rename("cash box", [account, other]).ShouldFailWith(AccountsErrorCodes.AccountNameTaken, ErrorKind.BusinessRule);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" Bank")]
    [InlineData("Ban\tk")]
    public void Rename_ToAnInvalidName_Throws(string name)
    {
        var account = Create("Main bank");

        Should.Throw<ArgumentException>(() => account.Rename(name, [account]));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(null, "Bank", false)]
    [InlineData("Bank", null, false)]
    [InlineData("Bank", "BANK", true)]
    [InlineData("Bank", "Cash", false)]
    public void SameName_NeverMatchesAMissingName(string? first, string? second, bool expected) =>
        Account.SameName(first, second).ShouldBe(expected);

    [Fact]
    public void AccountId_OfAnEmptyGuid_Throws() =>
        Should.Throw<ArgumentException>(() => AccountId.From(Guid.Empty)).ParamName.ShouldBe("value");

    [Fact]
    public void Rename_OfAnArchivedAccount_IsArchived()
    {
        var account = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Archived);

        account.Rename("Old bank", [account]).ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);
    }

    [Fact]
    public void Archive_WithoutAnyBalance_IsArchived_KeepingIdentityAndVersion()
    {
        var account = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Active, version: 3);

        var archived = account.Archive(balanceToday: null).Value;

        archived.Status.ShouldBe(AccountStatus.Archived);
        archived.Id.ShouldBe(account.Id);
        archived.Version.ShouldBe(3);
        archived.Name.ShouldBe("Main bank");
    }

    [Fact]
    public void Archive_WithABalanceOfZero_IsArchived() =>
        Create("Main bank").Archive(Money.Zero(Currency.Pln)).Value.Status.ShouldBe(AccountStatus.Archived);

    [Fact]
    public void Archive_WithABalanceAboveZero_IsNotEmpty() =>
        Create("Main bank").Archive(Money.From(0.01m, Currency.Pln)).ShouldFailWith(AccountsErrorCodes.AccountNotEmpty, ErrorKind.BusinessRule);

    [Fact]
    public void Archive_OfAnArchivedAccount_ReturnsItUnchanged()
    {
        var account = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Archived);

        account.Archive(balanceToday: null).Value.ShouldBeSameAs(account);
    }

    [Fact]
    public void Archive_WithABalanceInAnotherCurrency_IsABug() =>
        Should.Throw<ArgumentException>(() => Create("Main bank").Archive(Money.Zero(Currency.Eur)));

    [Fact]
    public void Unarchive_MakesItActiveAgain_KeepingIdentityNameAndVersion()
    {
        var account = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Archived, version: 5);

        var active = account.Unarchive([account]).Value;

        active.Status.ShouldBe(AccountStatus.Active);
        active.Id.ShouldBe(account.Id);
        active.Version.ShouldBe(5);
        active.Name.ShouldBe("Main bank");
        account.Status.ShouldBe(AccountStatus.Archived);
    }

    [Fact]
    public void Unarchive_OfAnActiveAccount_ReturnsItUnchanged()
    {
        var account = Create("Main bank");

        account.Unarchive([account]).Value.ShouldBeSameAs(account);
    }

    [Theory]
    [InlineData("Main bank")]
    [InlineData("MAIN BANK")]
    public void Unarchive_WhileAnActiveAccountHasItsName_IsNameTaken(string otherName)
    {
        var account = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Archived);
        var other = StoredAccounts.Restore(NewId(), Owner, otherName, Currency.Eur, AccountKind.Cash, AccountStatus.Active);

        account.Unarchive([account, other]).ShouldFailWith(AccountsErrorCodes.AccountNameTaken, ErrorKind.BusinessRule);
    }

    [Fact]
    public void Unarchive_WhenOnlyAnotherArchivedAccountHasItsName_IsAllowed()
    {
        var account = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Archived);
        var older = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Archived);

        account.Unarchive([account, older]).Value.Status.ShouldBe(AccountStatus.Active);
    }

    [Theory]
    [InlineData("Main bank", "PLN", AccountKind.Bank, true)]
    [InlineData("main bank", "PLN", AccountKind.Bank, false)]
    [InlineData("Main bank", "EUR", AccountKind.Bank, false)]
    [InlineData("Main bank", "PLN", AccountKind.Cash, false)]
    public void HasDefinition_ComparesTheNameExactly_AndCurrencyAndKind(string name, string currency, AccountKind kind, bool expected) =>
        Create("Main bank").HasDefinition(name, Currency.FromCode(currency).Value, kind, AccountPurpose.Savings).ShouldBe(expected);

    [Fact]
    public void Create_IsForSavings_UnlessItIsToldOtherwise()
    {
        Create("Main bank").Purpose.ShouldBe(AccountPurpose.Savings);
        Account.Create(NewId(), Owner, "Wallet", Currency.Pln, AccountKind.Cash, [], AccountPurpose.Spending).Value.Purpose.ShouldBe(AccountPurpose.Spending);
    }

    [Fact]
    public void SetPurpose_KeepsEverythingElse_AndLeavesTheOriginalAlone()
    {
        var account = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Active, version: 4);

        var changed = account.SetPurpose(AccountPurpose.Spending).Value;

        (changed.Purpose, changed.Id, changed.Version, changed.Name, changed.Currency, changed.Kind, changed.Status)
            .ShouldBe((AccountPurpose.Spending, account.Id, 4L, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Active));
        account.Purpose.ShouldBe(AccountPurpose.Savings);
    }

    [Fact]
    public void SetPurpose_ToTheCurrentOne_ReturnsTheAccountItself()
    {
        var account = Create("Main bank");

        account.SetPurpose(AccountPurpose.Savings).Value.ShouldBeSameAs(account);
    }

    [Theory]
    [InlineData(AccountPurpose.Savings)]
    [InlineData(AccountPurpose.Spending)]
    public void SetPurpose_OfAnArchivedAccount_IsArchived(AccountPurpose purpose)
    {
        var account = StoredAccounts.Restore(NewId(), Owner, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Archived);

        account.SetPurpose(purpose).ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);
    }

    [Fact]
    public void RenameArchiveAndUnarchive_KeepThePurpose()
    {
        var account = Account.Create(NewId(), Owner, "Wallet", Currency.Pln, AccountKind.Cash, [], AccountPurpose.Spending).Value;

        var renamed = account.Rename("Purse", [account]).Value;
        var archived = renamed.Archive(null).Value;
        var active = archived.Unarchive([archived]).Value;

        new[] { renamed, archived, active }.ShouldAllBe(changed => changed.Purpose == AccountPurpose.Spending);
    }

    [Fact]
    public void HasDefinition_ComparesThePurpose()
    {
        var spending = Account.Create(NewId(), Owner, "Wallet", Currency.Pln, AccountKind.Cash, [], AccountPurpose.Spending).Value;

        spending.HasDefinition("Wallet", Currency.Pln, AccountKind.Cash, AccountPurpose.Spending).ShouldBeTrue();
        spending.HasDefinition("Wallet", Currency.Pln, AccountKind.Cash, AccountPurpose.Savings).ShouldBeFalse();
        Create("Main bank").HasDefinition("Main bank", Currency.Pln, AccountKind.Bank, AccountPurpose.Spending).ShouldBeFalse();
    }

    private static Account Create(string name) => Account.Create(NewId(), Owner, name, Currency.Pln, AccountKind.Bank, [], AccountPurpose.Savings).Value;

    private static AccountId NewId() => AccountId.From(Guid.CreateVersion7());
}
