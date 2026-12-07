using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Journal;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Journal;

/// <summary>
/// A recorded balance in the Journal (plan 2 step 5): an entry that moves no money, with the account and the balance in its line, no
/// amount, a struck line when reversed, and a reversal offered only while its account is active.
/// </summary>
public sealed class JournalBalanceRowTests
{
    private static readonly DateTimeOffset Recorded = new(2026, 11, 15, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Date = new(2026, 11, 15);

    private static readonly AccountDto Main = Account("Main account", AccountStatus.Active);
    private static readonly AccountDto Closed = Account("Closed account", AccountStatus.Archived);
    private static readonly Dictionary<Guid, AccountDto> Accounts = new() { [Main.Id] = Main, [Closed.Id] = Closed };
    private static readonly Dictionary<Guid, BucketDto> Buckets = new() { [Holiday.Id] = Holiday };

    private static AccountDto Account(string name, AccountStatus status) =>
        new(Guid.CreateVersion7(), name, Currency.Pln, AccountKind.Bank, status, null, null);

    private static JournalEntryDto Observed(AccountDto? account, decimal balance = 1234.50m) =>
        new(Guid.CreateVersion7(), JournalEntryType.BalanceObserved, Date, Recorded, null, [], null, "Manual", null,
            null, Money.From(balance, Currency.Pln), null, null, null, null, null, null, null, null, AccountId: account?.Id ?? Guid.CreateVersion7());

    private static JournalEntryDto Deposit() =>
        new(Guid.CreateVersion7(), JournalEntryType.Deposit, Date, Recorded, null, [], null, "Manual", null,
            Holiday.Id, Money.From(5m, Currency.Pln), null, null, null, null, null, null, null, null);

    private static JournalEntryDto ReversalOf(JournalEntryDto entry) =>
        new(Guid.CreateVersion7(), JournalEntryType.Reversal, Date, Recorded, null, [], null, "Manual", null,
            null, null, null, null, null, null, null, null, entry.Id, null);

    private static JournalRow Row(JournalEntryDto entry, params JournalEntryDto[] others) =>
        new(entry, Buckets, new[] { entry }.Concat(others).DistinctBy(item => item.Id).ToDictionary(item => item.Id), Accounts);

    [Fact]
    public void TheLine_NamesTheAccountAndTheBalance()
    {
        Row(Observed(Main)).Describe(L, English).ShouldBe("Main account: balance PLN\u00A01,234.50");
        Row(Observed(Main, 0m)).Describe(L, Polish).ShouldBe("Main account: balance 0,00\u00A0PLN");
    }

    [Fact]
    public void AnAccountThatIsNotKnown_IsNamedUnknown()
    {
        Row(Observed(null)).Describe(L, English).ShouldStartWith("Unknown account: balance");
    }

    [Fact]
    public void ItMovesNoMoney_ButIsNotADefinition_AndHasNoAmount()
    {
        var row = Row(Observed(Main));

        row.MovesNoMoney.ShouldBeTrue();
        row.IsBalance.ShouldBeTrue();
        row.IsDefinition.ShouldBeFalse();
        row.SignedAmount.ShouldBeNull();
        row.MovedAmount.ShouldBeNull();
        row.FromAmount.ShouldBeNull();
        row.ToAmount.ShouldBeNull();
        Row(Deposit()).MovesNoMoney.ShouldBeFalse();
        Row(Deposit()).IsBalance.ShouldBeFalse();
    }

    [Fact]
    public void AReversedBalance_HasItsLineStruck_AndAnOrdinaryReversedEntryDoesNot()
    {
        var reversed = Observed(Main) with { ReversedBy = Guid.CreateVersion7() };

        Row(reversed).IsLineStruck.ShouldBeTrue();
        Row(Observed(Main)).IsLineStruck.ShouldBeFalse();
        Row(Deposit() with { ReversedBy = Guid.CreateVersion7() }).IsLineStruck.ShouldBeFalse();
    }

    [Fact]
    public void TheSwitch_HidesBalancesWithTheDefinitions_AndTheirLoadedReversals()
    {
        var balance = Observed(Main);
        var deposit = Deposit();
        var ofBalance = ReversalOf(balance);
        var ofDeposit = ReversalOf(deposit);
        var all = new[] { balance, deposit, ofBalance, ofDeposit };
        var rows = all.Select(entry => Row(entry, all)).ToList();

        rows[2].CancelsLoadedNoMoneyEntry.ShouldBeTrue();
        rows[3].CancelsLoadedNoMoneyEntry.ShouldBeFalse();
        JournalRow.Visible(rows, showDefinitions: false).ShouldBe([rows[1], rows[3]]);
        JournalRow.Visible(rows, showDefinitions: true).Count.ShouldBe(4);
    }

    [Fact]
    public void WhenOnlyBalancesAreLoaded_AndTheSwitchIsOff_EverythingIsHidden()
    {
        var rows = new[] { Row(Observed(Main)) };

        JournalRow.AllHidden(rows, showDefinitions: false).ShouldBeTrue();
        JournalRow.AllHidden(rows, showDefinitions: true).ShouldBeFalse();
    }

    [Fact]
    public void ABalanceCanBeReversedOnlyWhileItsAccountIsActive()
    {
        Row(Observed(Main)).CanReverse.ShouldBeTrue();
        Row(Observed(Closed)).CanReverse.ShouldBeFalse();
        Row(Observed(null)).CanReverse.ShouldBeFalse();
        Row(Observed(Main) with { ReversedBy = Guid.CreateVersion7() }).CanReverse.ShouldBeFalse();
    }

    [Fact]
    public void TheReversalTitle_NamesTheDayTheAccountAndTheBalance()
    {
        var title = Row(Observed(Main)).ReversalTitle(L, English);

        title.ShouldBe("Reverse the balance of 11/15/2026 recorded for Main account: PLN\u00A01,234.50?");
    }

    [Fact]
    public void TheReversalDialog_SaysNoMoneyMoves_WithoutThePastMonthSentence()
    {
        var entry = Observed(Main);
        var form = Row(entry).NewReversalForm(Today);

        form.IsBalance.ShouldBeTrue();
        form.IsDefinition.ShouldBeFalse();
        form.TextKey.ShouldBe("Journal.ReverseBalanceText");
        L[form.TextKey].Value.ShouldContain("No money moves");
        L[form.TextKey].Value.ShouldNotContain("month");
        Row(Deposit()).NewReversalForm(Today).TextKey.ShouldBe("Journal.ReverseText");
        form.ToRequest().ReversedEntryId.ShouldBe(entry.Id);
    }

    [Fact]
    public void AReversalOfABalance_SaysWhichBalanceItCancels()
    {
        var balance = Observed(Main);
        var reversal = ReversalOf(balance);

        Row(reversal, balance).Describe(L, English).ShouldBe("Cancels the recorded balance of 11/15/2026 for Main account");
    }

    [Fact]
    public void TheSwitchLabel_NamesEveryEntryThatMovesNoMoney() =>
        L["Journal.Filter.ShowDefinitions"].Value.ShouldBe("Show entries that move no money");
}
