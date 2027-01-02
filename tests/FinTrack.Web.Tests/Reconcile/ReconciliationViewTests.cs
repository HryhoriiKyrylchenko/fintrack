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
/// The reconciliation page's view model (plan 2 step 5): what is shown (a currency with no account and nothing in its buckets is not),
/// the totals, the label of the difference, the notes in whole sentences, and where the buttons lead.
/// </summary>
public class ReconciliationViewTests
{
    private static readonly AccountDto Main = Account("Main", Currency.Pln, balance: 1000m);
    private static readonly AccountDto Spare = Account("Spare", Currency.Pln);
    private static readonly AccountDto Wallet = Account("Wallet", Currency.Pln, AccountKind.Cash);
    private static readonly IReadOnlyList<AccountDto> Accounts = [Main, Spare, Wallet];

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static ReconciliationAccountDto Line(AccountDto account, decimal? balance, DateOnly? on = null) =>
        new(account.Id, balance is { } value ? Pln(value) : null, balance is null ? null : on ?? new DateOnly(2026, 11, 20));

    private static ReconciliationDto Dto(
        decimal buckets = 900m,
        decimal? difference = 100m,
        string? reason = null,
        bool mixedDates = false,
        ProposedAdjustmentDto? proposal = null,
        ReconciliationAccountDto[]? accounts = null) =>
        new(Currency.Pln, Pln(buckets), accounts ?? [], difference is { } value ? Pln(value) : null, reason, mixedDates, proposal)
        {
            Unbudgeted = Pln(0m),
            Rest = new([], accounts ?? [], Pln(buckets), difference is { } rest ? Pln(rest) : null, reason),
        };

    private static ReconciliationRow Row(ReconciliationDto dto) => new(dto, Accounts.ToDictionary(account => account.Id), new Dictionary<Guid, BucketDto>(), Today);

    [Fact]
    public void ARowWithNoAccountAndNothingInItsBuckets_IsNotShown_AndAnyOtherRowIs()
    {
        var hidden = Dto(buckets: 0m, difference: null, reason: "reconciliation.no_accounts");
        var withMoney = Dto(buckets: 50m, difference: null, reason: "reconciliation.no_accounts");
        var missingWithNoMoney = Dto(buckets: 0m, difference: null, reason: "reconciliation.balance_missing", accounts: [Line(Main, null)]);
        var settledAtZero = Dto(buckets: 0m, difference: 0m, accounts: [Line(Main, 0m)]);

        Row(hidden).IsVisible.ShouldBeFalse();
        Row(withMoney).IsVisible.ShouldBeTrue();
        Row(missingWithNoMoney).IsVisible.ShouldBeTrue();
        Row(settledAtZero).IsVisible.ShouldBeTrue();
        ReconciliationView.Rows([hidden, withMoney, settledAtZero], Accounts, [], Today).Count.ShouldBe(2);
    }

    [Fact]
    public void WhenEveryRowIsHidden_TheViewIsEmpty()
    {
        var hidden = Dto(buckets: 0m, difference: null, reason: "reconciliation.no_accounts");

        ReconciliationView.Rows([hidden, hidden], Accounts, [], Today).ShouldBeEmpty();
        ReconciliationView.Rows([], Accounts, [], Today).ShouldBeEmpty();
    }

    [Fact]
    public void TheRowsKeepTheApisOrder()
    {
        var eur = new ReconciliationDto(Currency.Eur, Money.From(5m, Currency.Eur), [], null, "reconciliation.no_accounts", false, null)
        {
            Unbudgeted = Money.Zero(Currency.Eur),
            Rest = new([], [], Money.From(5m, Currency.Eur), null, "reconciliation.no_accounts"),
        };

        ReconciliationView.Rows([eur, Dto()], Accounts, [], Today).Select(row => row.Currency.Code).ShouldBe(["EUR", "PLN"]);
    }

    [Theory]
    [InlineData(100, ReconcileDifference.AccountsHoldMore, "Reconcile.Difference.AccountsHoldMore")]
    [InlineData(-0.01, ReconcileDifference.AccountsHoldLess, "Reconcile.Difference.AccountsHoldLess")]
    [InlineData(0, ReconcileDifference.Settled, "Reconcile.Difference.Settled")]
    public void TheDifferenceIsLabelled(double difference, ReconcileDifference comparison, string key)
    {
        var row = Row(Dto(difference: (decimal)difference));

        row.Comparison.ShouldBe(comparison);
        row.ComparisonKey.ShouldBe(key);
        L[key].ResourceNotFound.ShouldBeFalse();
    }

    [Fact]
    public void WithoutADifference_ThereIsNoLabel()
    {
        var row = Row(Dto(difference: null, reason: "reconciliation.balance_missing"));

        row.Comparison.ShouldBe(ReconcileDifference.None);
        row.ComparisonKey.ShouldBeNull();
        row.Difference.ShouldBeNull();
    }

    [Fact]
    public void TheAccountsTotal_AddsTheBalancesThereAre_AndTheBucketsTotalIsTheApis()
    {
        var row = Row(Dto(buckets: 900m, accounts: [Line(Main, 1000m), Line(Spare, null), Line(Wallet, 25.50m)]));

        row.AccountsTotal.ShouldBe(Pln(1025.50m));
        row.BucketsAvailable.ShouldBe(Pln(900m));
    }

    [Theory]
    [InlineData("reconciliation.balance_missing")]
    [InlineData("reconciliation.no_accounts")]
    public void WithoutADifference_ThereIsNoAccountsTotal_NotAPartialOneAndNotZero(string reason)
    {
        var row = Row(Dto(difference: null, reason: reason, accounts: [Line(Main, 1000m), Line(Spare, null)]));

        row.AccountsTotal.ShouldBeNull();
    }

    [Fact]
    public void TheAccountLines_NameTheAccounts_MarkTheOnesWithoutABalance_AndKeepTheirDays()
    {
        var unknown = new ReconciliationAccountDto(Guid.CreateVersion7(), null, null);
        var row = Row(Dto(accounts: [Line(Main, 1000m, new DateOnly(2026, 11, 20)), Line(Spare, null), unknown]));

        var lines = row.AccountLines(L);

        lines.Select(line => (line.Name, line.HasBalance)).ShouldBe([("Main", true), ("Spare", false), ("Unknown account", false)]);
        lines[0].ObservedOn.ShouldBe(new DateOnly(2026, 11, 20));
        lines[0].Balance.ShouldBe(Pln(1000m));
    }

    [Fact]
    public void OneMissingBalance_IsAWarningNamingTheAccount_InAWholeSentence()
    {
        var row = Row(Dto(difference: null, reason: "reconciliation.balance_missing", accounts: [Line(Main, 1000m), Line(Spare, null)]));

        var note = row.Notes(L, English).ShouldHaveSingleItem();

        note.Severity.ShouldBe(Severity.Warning);
        note.Text.ShouldBe("Spare has no balance recorded on or before 11/29/2026. Record its balance, or archive it if it is closed.");
        row.CanRecordBalances.ShouldBeTrue();
    }

    [Fact]
    public void SeveralMissingBalances_AreCounted_NeverJoinedIntoASentence()
    {
        var row = Row(Dto(difference: null, reason: "reconciliation.balance_missing", accounts: [Line(Spare, null), Line(Wallet, null), Line(Main, 5m)]));

        var note = row.Notes(L, Polish).ShouldHaveSingleItem();

        note.Severity.ShouldBe(Severity.Warning);
        note.Text.ShouldBe("2 accounts have no balance recorded on or before 29.11.2026. Record their balances, or archive the ones that are closed.");
        note.Text.ShouldNotContain("Spare");
    }

    [Fact]
    public void NoAccount_IsAnInfoNamingTheCurrency_AndOffersNothingToRecord()
    {
        var row = Row(Dto(buckets: 40m, difference: null, reason: "reconciliation.no_accounts"));

        var note = row.Notes(L, English).ShouldHaveSingleItem();

        note.Severity.ShouldBe(Severity.Info);
        note.Text.ShouldBe("There is no account in PLN to compare with.");
        row.CanRecordBalances.ShouldBeFalse();
    }

    [Fact]
    public void BalancesFromDifferentDays_AreAnInfo_AlsoWithTheDifferenceGiven()
    {
        var row = Row(Dto(mixedDates: true, accounts: [Line(Main, 1000m, new DateOnly(2026, 11, 20)), Line(Wallet, 5m, new DateOnly(2026, 11, 25))]));

        var note = row.Notes(L, English).ShouldHaveSingleItem();

        note.Severity.ShouldBe(Severity.Info);
        note.Text.ShouldBe("The balances are from different days.");
    }

    [Fact]
    public void TheNotes_ComeReasonFirst_ThenMixedDays_AndNoneWhenAllIsWell()
    {
        var both = Row(Dto(difference: null, reason: "reconciliation.balance_missing", mixedDates: true, accounts: [Line(Spare, null), Line(Main, 5m)]));

        both.Notes(L, English).Select(note => note.Severity).ShouldBe([Severity.Warning, Severity.Info]);
        Row(Dto(accounts: [Line(Main, 1000m)])).Notes(L, English).ShouldBeEmpty();
    }

    [Fact]
    public void TheAdjustmentIsOffered_OnlyWhenTheApiProposesOne()
    {
        var proposal = new ProposedAdjustmentDto(Currency.Pln, Pln(100m), AdjustmentDirection.Increase);

        Row(Dto(proposal: proposal)).CanResolve.ShouldBeTrue();
        Row(Dto(difference: 0m, proposal: null)).CanResolve.ShouldBeFalse();
    }

    [Fact]
    public void TheResolveLink_CarriesOnlyTheDayAndTheCurrency_NeverTheAmount()
    {
        var proposal = new ProposedAdjustmentDto(Currency.Pln, Pln(100m), AdjustmentDirection.Increase);

        Row(Dto(proposal: proposal)).ResolveHref.ShouldBe(new FormLink("entries/new?kind=adjust&reconcile=2026-11-29&currency=PLN"));
        ReconcileLinks.Resolve(new DateOnly(2026, 1, 5), Currency.Eur).ShouldBe(new FormLink("entries/new?kind=adjust&reconcile=2026-01-05&currency=EUR"));
    }

    [Fact]
    public void TheOtherLinks_NameTheirDay_InTheSameSpellingWhateverTheCulture()
    {
        ReconcileLinks.Reconcile(new DateOnly(2026, 11, 9)).ShouldBe("reconcile?asOf=2026-11-09");
        ReconcileLinks.RecordBalances(new DateOnly(2026, 11, 9)).ShouldBe(new FormLink("accounts/balances?date=2026-11-09"));
        ReconcileLinks.AccountsTab.ShouldBe("buckets?tab=accounts");
        ReconcileLinks.ReconcileToday.ShouldBe("reconcile");
        ReconcileLinks.RecordBalancesToday.ShouldBe(new FormLink("accounts/balances"));
    }

    public static TheoryData<string> Keys =>
    [
        "Reconcile.PageTitle", "Reconcile.Title", "Reconcile.Description", "Reconcile.Day", "Reconcile.Day.Help", "Reconcile.InvestmentCaption", "Reconcile.InBuckets",
        "Reconcile.InAccounts", "Reconcile.Difference", "Reconcile.Difference.Unavailable", "Reconcile.NoBalance", "Reconcile.OnDate", "Reconcile.RecordBalances",
        "Reconcile.Resolve", "Reconcile.ResolveNamed", "Reconcile.Empty.Title", "Reconcile.Empty.Text", "Reconcile.Empty.Action", "Reconcile.AdjustNote",
        "Saved.Adjust", "Reconcile.Adjust.Title", "Reconcile.Adjust.Description", "Reconcile.Adjust.Fixed", "Reconcile.Adjust.Part", "Reconcile.Adjust.Gone.Title",
        "Reconcile.Adjust.Gone.Text", "Reconcile.Adjust.Back", "Reconcile.ChooseBucket", "Reconcile.ChooseBucket.Increase",
        "Reconcile.HomeAccountsCaption", "Reconcile.Unbudgeted", "Reconcile.Unbudgeted.Partial", "Reconcile.Note.Unlinked", "Reconcile.Note.NoHomeAccounts",
        "Reconcile.Part.Name", "Reconcile.Part.NoBucket", "Reconcile.Part.NoAccount", "Reconcile.Part.UnknownBucket", "Reconcile.Rest.Title",
        "Reconcile.RecordBalancesNamed", "Reconcile.Adjust.NoBucket.Linked", "Reconcile.Adjust.NoBucket.Archived", "Reconcile.Adjust.NoBucket.ArchivedDecrease",
        "Overview.Reconcile", "Buckets.Tab", "Accounts.Tab", "Accounts.Description",
        "Accounts.New", "Accounts.RecordBalances", "Accounts.Reconcile", "Accounts.ShowArchived", "Accounts.Empty.Title", "Accounts.Empty.Text", "Accounts.Empty.Action",
        "Accounts.Column.Name", "Accounts.Column.Currency", "Accounts.Column.Kind", "Accounts.Column.Balance", "Accounts.Column.Actions", "Accounts.Kind.Bank",
        "Accounts.Kind.Cash", "Accounts.Kind.Other", "Accounts.Name.Required", "Accounts.Name.TooLong", "Accounts.Name.Spaces", "Accounts.Name.ControlCharacters",
        "Accounts.ArchiveText", "Accounts.UnarchiveText", "Accounts.ArchiveTitle", "Accounts.UnarchiveTitle", "Accounts.Created", "Accounts.Saved",
        "Accounts.ArchivedDone", "Accounts.UnarchivedDone", "Accounts.CardLine", "Accounts.ArchivedLabel", "Balances.PageTitle", "Balances.Description",
        "Balances.Date", "Balances.Date.Help", "Balances.LineLabel", "Balances.LastHint", "Balances.NoneYet", "Accounts.ArchiveText.NoBalance", "Accounts.UnarchiveText.NoBalance", "Balances.Note", "Balances.Note.Help", "Balances.Review", "Balances.Back",
        "Balances.Confirm", "Balances.SummaryTitle", "Balances.Summary.Day", "Balances.Summary.Balances", "Balances.Summary.Line", "Balances.Summary.Note",
        "Balances.Summary.NotRecorded", "Balances.Summary.NotRecorded.Help", "Balances.NoAccounts.Title", "Balances.NoAccounts.Text", "Balances.NoAccounts.Action",
        "Saved.Balances", "Saved.Balances.One", "Saved.Reconcile", "Journal.ReverseBalanceTitle", "Journal.ReverseBalanceText",
    ];

    [Theory]
    [MemberData(nameof(Keys))]
    public void EveryNewText_Exists(string key)
    {
        L[key].ResourceNotFound.ShouldBeFalse();
        L[key].Value.ShouldNotBeNullOrWhiteSpace();
    }
}
