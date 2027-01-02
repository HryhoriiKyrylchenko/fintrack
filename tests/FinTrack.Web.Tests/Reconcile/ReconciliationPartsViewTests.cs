using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Forms;
using FinTrack.Web.Reconcile;
using MudBlazor;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Reconcile;

/// <summary>
/// The reconciliation page with home accounts (plan 2 C24, step 22): unbudgeted money, the blocks of the groups and of the rest, the
/// spending accounts no bucket names, and which actions are the currency's and which a part's.
/// </summary>
public class ReconciliationPartsViewTests
{
    private static readonly AccountDto Main = Account("Main", Currency.Pln);
    private static readonly AccountDto Cash = Account("Cash", Currency.Pln, AccountKind.Cash);
    private static readonly AccountDto Spare = Account("Spare", Currency.Pln);

    private static readonly BucketDto Cushion = Bucket("Cushion", Currency.Pln);
    private static readonly BucketDto Car = Bucket("Car", Currency.Pln);
    private static readonly BucketDto Unallocated = Bucket(null, Currency.Pln) with { SystemRole = BucketSystemRole.Unallocated };

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static ReconciliationAccountDto Line(AccountDto account, decimal? balance) =>
        new(account.Id, balance is { } value ? Pln(value) : null, balance is null ? null : new DateOnly(2026, 11, 20));

    private static ReconciliationGroupDto Group(
        BucketDto[] buckets,
        ReconciliationAccountDto[] accounts,
        decimal available,
        decimal? difference,
        decimal unbudgeted = 0m,
        string? reason = null,
        bool proposal = false) =>
        new([.. buckets.Select(bucket => bucket.Id)], accounts, Pln(available), difference is { } value ? Pln(value) : null, Pln(unbudgeted), reason,
            proposal ? new ProposedAdjustmentDto(null, Pln(Math.Abs(difference!.Value)), AdjustmentDirection.Decrease) : null);

    private static ReconciliationRestDto Rest(
        BucketDto[]? buckets = null, ReconciliationAccountDto[]? accounts = null, decimal available = 0m, decimal? difference = 0m, string? reason = null) =>
        new([.. (buckets ?? []).Select(bucket => bucket.Id)], accounts ?? [], Pln(available), difference is { } value ? Pln(value) : null, reason);

    private static ReconciliationRow Row(
        ReconciliationAccountDto[] accounts,
        ReconciliationRestDto rest,
        ReconciliationGroupDto[]? groups = null,
        decimal? difference = 0m,
        string? reason = null,
        decimal unbudgeted = 0m,
        ProposedAdjustmentDto? proposal = null) =>
        ReconciliationView.Rows(
            [
                new ReconciliationDto(Currency.Pln, Pln(14580m), accounts, difference is { } value ? Pln(value) : null, reason, false, proposal)
                {
                    Unbudgeted = Pln(unbudgeted),
                    Groups = groups ?? [],
                    Rest = rest,
                },
            ],
            [Main, Cash, Spare],
            [Cushion, Car, Unallocated],
            Today).ShouldHaveSingleItem();

    [Fact]
    public void WithoutGroups_ThereAreNoBlocks_AndTheCurrencyKeepsItsResolve()
    {
        var proposal = new ProposedAdjustmentDto(Currency.Pln, Pln(5m), AdjustmentDirection.Increase);
        var row = Row([Line(Main, 14585m)], Rest([Cushion], [Line(Main, 14585m)], 14580m, 5m), difference: 5m, proposal: proposal);

        row.Parts(L, English).ShouldBeEmpty();
        row.CanResolve.ShouldBeTrue();
        row.HasUnbudgeted.ShouldBeFalse();
        row.Notes(L, English).ShouldBeEmpty();
    }

    [Fact]
    public void ASpendingAccountNoBucketNames_IsNamedAsUnbudgeted_AlsoWithoutGroups()
    {
        var row = Row([Line(Main, 14580m), Line(Cash, 1000m)], Rest([Cushion], [Line(Main, 14580m)], 14580m), unbudgeted: 1000m);

        row.HasUnbudgeted.ShouldBeTrue();
        row.Unbudgeted.ShouldBe(Pln(1000m));
        row.UnbudgetedIsPartial.ShouldBeFalse();
        var note = row.Notes(L, English).ShouldHaveSingleItem();
        note.Severity.ShouldBe(Severity.Info);
        note.Text.ShouldBe("Cash is a spending account that is no bucket's home account, so everything on it is unbudgeted money.");
    }

    [Fact]
    public void WithAnUnlinkedSpendingBalanceMissing_TheUnbudgetedFigureIsMarkedPartial()
    {
        var group = Group([Cushion], [Line(Main, 15m)], 10m, 0m, unbudgeted: 5m);
        var row = Row(
            [Line(Main, 15m), Line(Cash, null)], Rest(), [group],
            difference: null, reason: "reconciliation.balance_missing", unbudgeted: 5m);

        row.UnbudgetedIsPartial.ShouldBeTrue();
        row.CanRecordBalances.ShouldBeTrue();
    }

    [Fact]
    public void WithABalanceMissingInAGroupWithASpendingAccount_TheUnbudgetedFigureIsMarkedPartial()
    {
        var spending = Line(Cash, 30m) with { Purpose = ReconciliationAccountPurpose.Spending };
        var group = Group([Cushion], [Line(Spare, null), spending], 10m, null, reason: "reconciliation.balance_missing");
        var row = Row(
            [Line(Spare, null), spending, Line(Main, 5m)], Rest(), [group],
            difference: null, reason: "reconciliation.balance_missing", unbudgeted: 5m);

        row.UnbudgetedIsPartial.ShouldBeTrue();
    }

    [Fact]
    public void AMissingSavingsBalance_LeavesTheUnbudgetedFigureComplete()
    {
        // Neither a savings account of the rest nor a group without a spending account can hold unbudgeted money.
        var group = Group([Car], [Line(Spare, null)], 10m, null, reason: "reconciliation.balance_missing");
        var row = Row(
            [Line(Main, null), Line(Spare, null), Line(Cash, 1000m)],
            Rest([Cushion], [Line(Main, null)], 14580m, null, "reconciliation.balance_missing"), [group],
            difference: null, reason: "reconciliation.balance_missing", unbudgeted: 1000m);

        row.UnbudgetedIsPartial.ShouldBeFalse();
    }

    [Fact]
    public void WithoutGroups_TheAdjustmentIsOffered_AlsoWhileTheTotalIsHidden()
    {
        var proposal = new ProposedAdjustmentDto(Currency.Pln, Pln(5m), AdjustmentDirection.Increase);
        var row = Row(
            [Line(Main, 14585m), Line(Cash, null)], Rest([Cushion], [Line(Main, 14585m)], 14580m, 5m),
            difference: null, reason: "reconciliation.balance_missing", proposal: proposal);

        row.AccountsTotal.ShouldBeNull();
        row.CanResolve.ShouldBeTrue();
    }

    [Fact]
    public void BesideGroups_TheCardStillNotesABalanceMissingInAGroup_AndMixedDays()
    {
        var group = Group([Cushion], [Line(Spare, null)], 10m, null, reason: "reconciliation.balance_missing");
        var row = ReconciliationView.Rows(
            [
                new ReconciliationDto(Currency.Pln, Pln(10m), [Line(Spare, null)], null, "reconciliation.balance_missing", true, null)
                {
                    Unbudgeted = Pln(0m),
                    Groups = [group],
                    Rest = Rest(),
                },
            ],
            [Spare], [Cushion], Today).ShouldHaveSingleItem();

        row.Notes(L, English).Select(note => (note.Severity, note.Text)).ShouldBe(
        [
            (Severity.Warning, "Spare has no balance recorded on or before 11/29/2026. Record its balance, or archive it if it is closed."),
            (Severity.Info, "The balances are from different days."),
        ]);
    }

    [Fact]
    public void ARestWithABalanceMissing_SaysSoInItsBlock_AndOffersToRecordIt()
    {
        var group = Group([Cushion], [Line(Main, 10m)], 10m, 0m);
        var row = Row(
            [Line(Main, 10m), Line(Spare, null)], Rest([Car], [Line(Spare, null)], 5m, null, "reconciliation.balance_missing"), [group],
            difference: null, reason: "reconciliation.balance_missing");

        var rest = row.Parts(L, English)[1];

        rest.IsRest.ShouldBeTrue();
        rest.AccountsTotal.ShouldBeNull();
        rest.CanRecordBalances.ShouldBeTrue();
        rest.ReasonText.ShouldBe("Spare has no balance recorded on or before 11/29/2026. Record its balance, or archive it if it is closed.");
        row.CanRecordBalances.ShouldBeFalse();
    }

    [Fact]
    public void AGroupIsNamedByItsBucketsAndAccounts_WithItsSides_AndItsOwnResolve()
    {
        var group = Group([Cushion, Car], [Line(Main, 13580m)], 14580m, -1000m, proposal: true);
        var row = Row([Line(Main, 13580m), Line(Cash, 1000m)], Rest(), [group], difference: -1000m, unbudgeted: 1000m);

        var part = row.Parts(L, English).ShouldHaveSingleItem();

        part.IsRest.ShouldBeFalse();
        part.Name.ShouldBe("Cushion, Car / Main");
        part.BucketsAvailable.ShouldBe(Pln(14580m));
        part.AccountsTotal.ShouldBe(Pln(13580m));
        part.Difference.ShouldBe(Pln(-1000m));
        part.ComparisonKey.ShouldBe("Reconcile.Difference.AccountsHoldLess");
        part.HasUnbudgeted.ShouldBeFalse();
        part.ReasonText.ShouldBeNull();
        part.CanRecordBalances.ShouldBeFalse();
        part.ResolveHref.ShouldBe(new FormLink($"entries/new?kind=adjust&reconcile=2026-11-29&currency=PLN&group={Cushion.Id:D}"));
        row.CanResolve.ShouldBeFalse();
    }

    [Fact]
    public void AGroupsUnbudgetedMoneyIsShown_AndUnallocatedIsNamedWithItsCurrency()
    {
        var group = Group([Unallocated], [Line(Main, 120m), Line(Cash, 30m)], 100m, 0m, unbudgeted: 50m);
        var row = Row([Line(Main, 120m), Line(Cash, 30m)], Rest(), [group], unbudgeted: 50m);

        var part = row.Parts(L, English).ShouldHaveSingleItem();

        part.Name.ShouldBe("Unallocated (PLN) / Main, Cash");
        part.Unbudgeted.ShouldBe(Pln(50m));
        part.HasUnbudgeted.ShouldBeTrue();
        part.AccountsTotal.ShouldBe(Pln(150m));
        part.ResolveHref.ShouldBeNull();
    }

    [Fact]
    public void AGroupWithAMissingBalance_SaysWhichAccount_AndOffersToRecordIt_InsteadOfTheCurrency()
    {
        var group = Group([Cushion], [Line(Main, 5m), Line(Spare, null)], 10m, null, reason: "reconciliation.balance_missing");
        var row = Row([Line(Main, 5m), Line(Spare, null)], Rest(), [group], difference: null, reason: "reconciliation.balance_missing");

        var part = row.Parts(L, English).ShouldHaveSingleItem();

        part.AccountsTotal.ShouldBeNull();
        part.ComparisonKey.ShouldBeNull();
        part.CanRecordBalances.ShouldBeTrue();
        part.ReasonText.ShouldBe("Spare has no balance recorded on or before 11/29/2026. Record its balance, or archive it if it is closed.");
        row.CanRecordBalances.ShouldBeFalse();
    }

    [Fact]
    public void AMissingBalanceOfAnUnlinkedSpendingAccount_KeepsTheCurrencysRecordBalances()
    {
        var group = Group([Cushion], [Line(Main, 10m)], 10m, 0m);
        var row = Row([Line(Main, 10m), Line(Cash, null)], Rest(), [group], difference: null, reason: "reconciliation.balance_missing");

        row.CanRecordBalances.ShouldBeTrue();
        row.Parts(L, English).ShouldHaveSingleItem().CanRecordBalances.ShouldBeFalse();
    }

    [Fact]
    public void TheRestIsTheLastBlock_WithTheCurrencysProposalAsItsResolve()
    {
        var group = Group([Cushion], [Line(Main, 10m)], 10m, 0m);
        var proposal = new ProposedAdjustmentDto(Currency.Pln, Pln(7m), AdjustmentDirection.Increase);
        var row = Row([Line(Main, 10m), Line(Spare, 7m)], Rest(accounts: [Line(Spare, 7m)], difference: 7m), [group], difference: 7m, proposal: proposal);

        var parts = row.Parts(L, English);

        parts.Select(part => part.IsRest).ShouldBe([false, true]);
        parts[1].Name.ShouldBe("no bucket / Spare");
        parts[1].AccountsTotal.ShouldBe(Pln(7m));
        parts[1].ResolveHref.ShouldBe(new FormLink("entries/new?kind=adjust&reconcile=2026-11-29&currency=PLN"));
        row.CanResolve.ShouldBeFalse();
    }

    [Fact]
    public void ARestWithNoAccountAndNothingInItsBuckets_IsNotShown_AndOneWithMoneyOrAnAccountIs()
    {
        var group = Group([Cushion], [Line(Main, 10m)], 10m, 0m);

        Row([Line(Main, 10m)], Rest([Car]), [group]).Parts(L, English).Count.ShouldBe(1);
        Row([Line(Main, 10m), Line(Spare, 0m)], Rest(accounts: [Line(Spare, 0m)]), [group]).Parts(L, English).Count.ShouldBe(2);
        Row([Line(Main, 10m)], Rest([Car], available: 1m, difference: null, reason: "reconciliation.no_accounts"), [group],
            difference: null, reason: "reconciliation.no_accounts").Parts(L, English).Count.ShouldBe(2);
    }

    [Fact]
    public void BucketsWithoutAnAccount_AreToldToSetHomeAccounts_OnceInTheRestsBlock()
    {
        var group = Group([Cushion], [Line(Main, 15m)], 10m, 5m);
        var row = Row(
            [Line(Main, 15m)], Rest([Car], available: 5m, difference: null, reason: "reconciliation.no_accounts"), [group],
            difference: null, reason: "reconciliation.no_accounts");

        var rest = row.Parts(L, English)[1];

        rest.Name.ShouldBe("Car / no account");
        rest.ReasonText.ShouldBe("Some buckets with money in PLN have no account to compare with on this day. Check their home accounts on the Buckets page.");
        rest.CanRecordBalances.ShouldBeFalse();
        row.Notes(L, English).ShouldBeEmpty();
    }

    [Fact]
    public void WithoutGroups_AnAccountThatIsOnlySpending_StillAsksForHomeAccounts()
    {
        var row = Row(
            [Line(Cash, 5m)], Rest([Car], available: 5m, difference: null, reason: "reconciliation.no_accounts"),
            difference: null, reason: "reconciliation.no_accounts", unbudgeted: 5m);

        row.Notes(L, English)[0].Text.ShouldBe("Some buckets with money in PLN have no account to compare with on this day. Check their home accounts on the Buckets page.");
    }
}
