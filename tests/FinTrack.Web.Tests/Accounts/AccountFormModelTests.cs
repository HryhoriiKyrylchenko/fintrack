using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Accounts;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;

namespace FinTrack.Web.Tests.Accounts;

/// <summary>The account dialog checks the server's name rules before sending, and keeps one ID per form.</summary>
public class AccountFormModelTests
{
    private static AccountFormModel NewForm(string name)
    {
        var form = AccountFormModel.ForCreate(Currency.Pln);
        form.Name = name;
        return form;
    }

    [Theory]
    [InlineData("", AccountFormModel.NameRequired)]
    [InlineData("   ", AccountFormModel.NameRequired)]
    [InlineData(" Main", AccountFormModel.NameSpaces)]
    [InlineData("Main ", AccountFormModel.NameSpaces)]
    [InlineData("Ma\tin", AccountFormModel.NameControlCharacters)]
    public void ABadName_GivesItsReason_AndCannotBeSent(string name, string key)
    {
        var form = NewForm(name);

        form.NameError.ShouldBe(key);
        form.CanSubmit.ShouldBeFalse();
    }

    [Fact]
    public void TheNameLength_IsLimitedToSixtyCharacters()
    {
        NewForm(new string('a', 60)).NameError.ShouldBeNull();
        NewForm(new string('a', 61)).NameError.ShouldBe(AccountFormModel.NameTooLong);
    }

    [Fact]
    public void ANewAccount_StartsAsABankAccountInTheReportingCurrency_AndBecomesItsRequest()
    {
        var form = AccountFormModel.ForCreate(Currency.Eur);
        form.Name = "Savings at the bank";
        form.Kind = AccountKind.Other;
        form.Currency = Currency.Usd;

        var request = form.ToCreateRequest();

        request.Id.ShouldBe(form.Id);
        request.Name.ShouldBe("Savings at the bank");
        request.Currency.ShouldBe(Currency.Usd);
        request.Kind.ShouldBe(AccountKind.Other);
        form.IsRename.ShouldBeFalse();
        AccountFormModel.ForCreate(Currency.Eur).Kind.ShouldBe(AccountKind.Bank);
        AccountFormModel.ForCreate(Currency.Eur).Currency.ShouldBe(Currency.Eur);
    }

    [Fact]
    public void TheClientId_IsTheSameForEveryRequestOfOneForm_AndNewForANewForm()
    {
        var form = NewForm("Main");

        form.ToCreateRequest().Id.ShouldBe(form.ToCreateRequest().Id);
        AccountFormModel.ForCreate(Currency.Pln).Id.ShouldNotBe(form.Id);
        form.Id.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public void ARename_StartsOnTheCurrentName_AndCanBeSentOnlyWhenItChanges()
    {
        var account = Account("Main");
        var form = AccountFormModel.ForRename(account);

        form.IsRename.ShouldBeTrue();
        form.Id.ShouldBe(account.Id);
        form.CanSubmit.ShouldBeFalse();

        form.Name = "Everyday";
        form.CanSubmit.ShouldBeTrue();
        form.ToRenameRequest().Name.ShouldBe("Everyday");

        form.Name = "main";
        form.CanSubmit.ShouldBeTrue();
    }
}
