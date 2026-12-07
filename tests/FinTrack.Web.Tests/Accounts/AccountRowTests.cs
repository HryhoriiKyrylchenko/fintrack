using System.Globalization;
using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Web.Accounts;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Accounts;

/// <summary>The Accounts tab's rows: what the owner may do, the archive refusal known before sending, and the balance text.</summary>
public class AccountRowTests
{
    [Fact]
    public void AnActiveAccount_CanBeRenamedAndArchived_ButNotUnarchived()
    {
        var row = new AccountRow(Account("Main"));

        row.CanRename.ShouldBeTrue();
        row.CanArchive.ShouldBeTrue();
        row.CanUnarchive.ShouldBeFalse();
        row.IsArchived.ShouldBeFalse();
    }

    [Fact]
    public void AnArchivedAccount_CanOnlyBeUnarchived()
    {
        var row = new AccountRow(Account("Old", status: AccountStatus.Archived));

        row.CanRename.ShouldBeFalse();
        row.CanArchive.ShouldBeFalse();
        row.CanUnarchive.ShouldBeTrue();
    }

    [Fact]
    public void AnAccountThatNeverHadABalance_CanBeArchived()
    {
        var row = new AccountRow(Account("Main"));

        row.HasBalance.ShouldBeFalse();
        row.ArchiveBlocked.ShouldBeFalse();
        row.ArchiveBlockedError.ShouldBeNull();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.01, true)]
    [InlineData(1500, true)]
    public void ArchivingIsBlocked_ByAnyLatestBalanceAboveZero_AndByNothingElse(double balance, bool blocked)
    {
        var row = new AccountRow(Account("Main", balance: (decimal)balance));

        row.ArchiveBlocked.ShouldBe(blocked);
        (row.ArchiveBlockedError is not null).ShouldBe(blocked);
        if (blocked)
        {
            row.ArchiveBlockedError!.Code.ShouldBe("account.not_empty");
        }
    }

    [Fact]
    public void TheKindKey_NamesTheKind()
    {
        new AccountRow(Account("Wallet", kind: AccountKind.Cash)).KindKey.ShouldBe("Accounts.Kind.Cash");
        L["Accounts.Kind.Bank"].Value.ShouldBe("Bank account");
    }

    [Fact]
    public void TheBalanceText_GivesTheAmountAndItsDay_OrSaysThereIsNone()
    {
        new AccountRow(Account("Main", balance: 100m, on: new DateOnly(2026, 11, 15))).BalanceText(L, English)
            .ShouldBe("PLN\u00A0100.00 on 11/15/2026");
        new AccountRow(Account("Main", balance: 100m, on: new DateOnly(2026, 11, 15))).BalanceText(L, Polish)
            .ShouldBe("100,00\u00A0PLN on 15.11.2026");
        new AccountRow(Account("Main")).BalanceText(L, English).ShouldBe("No balance yet");
    }

    [Fact]
    public void TheBalanceHint_SaysWhenThereIsNoneYet_WithoutSplicingTheTwoTexts()
    {
        new AccountRow(Account("Main", balance: 100m, on: new DateOnly(2026, 11, 15))).LastRecordedHint(L, English)
            .ShouldStartWith("Last recorded: PLN");
        new AccountRow(Account("Main")).LastRecordedHint(L, English).ShouldBe("No balance recorded yet");
    }

    [Theory]
    [InlineData(false, true, "Accounts.ArchiveText")]
    [InlineData(true, true, "Accounts.UnarchiveText")]
    [InlineData(false, false, "Accounts.ArchiveText.NoBalance")]
    [InlineData(true, false, "Accounts.UnarchiveText.NoBalance")]
    public void TheDialogText_HasOneVariantForAnAccountWithABalanceAndOneWithout(bool unarchive, bool hasBalance, string key)
    {
        var row = new AccountRow(hasBalance ? Account("Main", balance: 100m) : Account("Main"));

        row.DialogTextKey(unarchive).ShouldBe(key);
        var text = row.DialogText(L, English, unarchive);
        text.ShouldContain("Main");
        text.ShouldNotContain("No balance yet");
        text.ShouldNotContain("{");
        (text.Contains("PLN", StringComparison.Ordinal)).ShouldBe(hasBalance);
    }

    [Fact]
    public void RowsKeepTheApisOrder()
    {
        var first = Account("Main");
        var second = Account("Cash", kind: AccountKind.Cash);

        AccountRow.From([first, second]).Select(row => row.Account).ShouldBe([first, second]);
    }

    [Fact]
    public void AnAccountIsNamedByItsName_AndAnUnknownOneAsUnknown()
    {
        var main = Account("Main");
        var byId = new Dictionary<Guid, AccountDto> { [main.Id] = main };

        AccountRow.NameOf(byId, main.Id, L).ShouldBe("Main");
        AccountRow.NameOf(byId, Guid.CreateVersion7(), L).ShouldBe("Unknown account");
        AccountRow.NameOf(byId, null, L).ShouldBe("Unknown account");
    }

    [Fact]
    public void TheArchiveRefusal_IsShownWithItsOwnText()
    {
        var error = new AccountRow(Account("Main", balance: 5m)).ArchiveBlockedError!;

        FinTrack.Web.Resources.SharedResource.ErrorText(L, error, CultureInfo.InvariantCulture).ShouldContain("latest balance is zero");
    }
}
