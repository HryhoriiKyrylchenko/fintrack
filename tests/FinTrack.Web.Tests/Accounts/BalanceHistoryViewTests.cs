using FinTrack.Accounts.Contracts.V1;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Accounts;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Accounts;

/// <summary>
/// An account's balance history (plan 2 step 19, C22): the rows in the Api's order, a reversed balance marked, a reversal offered only on
/// an effective balance of an active account, and the reversal dialog's title and form.
/// </summary>
public class BalanceHistoryViewTests
{
    private static readonly DateTimeOffset Recorded = new(2026, 11, 15, 9, 30, 0, TimeSpan.Zero);
    private static readonly AccountDto Main = Account("Main account");
    private static readonly AccountDto Closed = Account("Closed account", status: AccountStatus.Archived);

    private static BalanceObservationDto Observed(decimal balance = 1234.50m, Guid? reversedBy = null, Guid? group = null, string? note = null) =>
        new(Guid.CreateVersion7(), new DateOnly(2026, 11, 15), Money.From(balance, Currency.Pln), Recorded, note, [], group, "Manual", null, reversedBy);

    private static BalanceHistoryRow Row(AccountDto account, BalanceObservationDto observation) => new(account, observation);

    [Fact]
    public void TheRows_KeepTheApisOrder()
    {
        var newest = Observed(300m);
        var older = Observed(200m);
        var oldest = Observed(100m);

        var view = BalanceHistoryView.From(Main, [newest, older, oldest]);

        view.Rows.Select(row => row.Observation).ShouldBe([newest, older, oldest]);
        view.Account.ShouldBe(Main);
        view.IsEmpty.ShouldBeFalse();
    }

    [Fact]
    public void AnAccountWithoutBalances_HasAnEmptyHistory() =>
        BalanceHistoryView.From(Main, []).IsEmpty.ShouldBeTrue();

    [Fact]
    public void ABalanceCanBeReversedOnlyWhileItCountsAndItsAccountIsActive()
    {
        Row(Main, Observed()).CanReverse.ShouldBeTrue();
        Row(Closed, Observed()).CanReverse.ShouldBeFalse();
        Row(Main, Observed(reversedBy: Guid.CreateVersion7())).CanReverse.ShouldBeFalse();
        Row(Closed, Observed(reversedBy: Guid.CreateVersion7())).CanReverse.ShouldBeFalse();
    }

    [Fact]
    public void AReversedBalance_IsMarked_AndAnEffectiveOneIsNot()
    {
        Row(Main, Observed(reversedBy: Guid.CreateVersion7())).IsReversed.ShouldBeTrue();
        Row(Main, Observed()).IsReversed.ShouldBeFalse();
    }

    [Fact]
    public void ABalanceRecordedInASitting_HasAGroup_AndOneRecordedAloneDoesNot()
    {
        Row(Main, Observed(group: Guid.CreateVersion7())).HasGroup.ShouldBeTrue();
        Row(Main, Observed()).HasGroup.ShouldBeFalse();
    }

    [Fact]
    public void ANote_IsShownOnlyWhenThereIsOne()
    {
        Row(Main, Observed(note: "Statement")).Note.ShouldBe("Statement");
        Row(Main, Observed(note: "")).Note.ShouldBeNull();
        Row(Main, Observed()).Note.ShouldBeNull();
    }

    [Fact]
    public void TheDayAndTheBalance_AreFormattedByTheCulture()
    {
        var row = Row(Main, Observed());

        row.DateText(English).ShouldBe("11/15/2026");
        row.DateText(Polish).ShouldBe("15.11.2026");
        row.BalanceText(English).ShouldBe("PLN\u00A01,234.50");
        Row(Main, Observed(12.5m)).BalanceText(Polish).ShouldBe("12,50\u00A0PLN");
    }

    [Fact]
    public void TheReversalTitle_NamesTheDayTheAccountAndTheBalance()
    {
        Row(Main, Observed()).ReversalTitle(L, English)
            .ShouldBe("Reverse the balance of 11/15/2026 recorded for Main account: PLN\u00A01,234.50?");
    }

    [Fact]
    public void TheReverseButton_NamesTheBalanceItCancels()
    {
        Row(Main, Observed()).ReverseLabel(L, English).ShouldBe("Reverse the balance of 11/15/2026: PLN\u00A01,234.50");
    }

    [Fact]
    public void TheReversalDialog_SaysNoMoneyMoves_WithoutThePastMonthSentence_AndWritesThroughTheAccountsRequest()
    {
        var observation = Observed();
        var form = Row(Main, observation).NewReversalForm(Today);

        form.IsBalance.ShouldBeTrue();
        form.IsDefinition.ShouldBeFalse();
        form.TextKey.ShouldBe("Journal.ReverseBalanceText");
        L[form.TextKey].Value.ShouldContain("No money moves");
        L[form.TextKey].Value.ShouldNotContain("month");

        form.Note = "Typed the wrong day";
        form.ToBalanceRequest().ShouldBe(new ReverseBalanceObservationRequest(form.Id, observation.Id, Today, "Typed the wrong day"));
    }

    [Fact]
    public void EveryRefusalOfTheReversal_HasItsText()
    {
        foreach (var code in new[] { "account.archived", "entry.already_reversed", "entry.not_found", "account.not_found" })
        {
            L["Error." + code].ResourceNotFound.ShouldBeFalse(code);
        }
    }
}
