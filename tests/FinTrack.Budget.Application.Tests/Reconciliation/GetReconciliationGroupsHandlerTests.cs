using FinTrack.Accounts.Application;
using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Budget.Application.Reconciliation;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using ContractPurpose = FinTrack.Accounts.Contracts.V1.AccountPurpose;
using DomainAdjustmentDirection = FinTrack.Budget.Domain.Journal.AdjustmentDirection;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>
/// <c>GetReconciliation</c> with home accounts and spending accounts (plan 2 step 21, C24): scenario rows 19 to 21 in the variant run
/// after row 11 (step 22's file), and what each part's proposal targets. Today is 15 January 2026, so the scenario's month M is January,
/// M-1 December and M-2 November. The split itself is tested in <see cref="ReconciliationPartsTests"/>.
/// </summary>
public class GetReconciliationGroupsHandlerTests
{
    private static readonly DateOnly Today = ReadScenario.Today;

    private readonly ReadScenario scenario = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Row19_TwoBucketsOfOneAccount_AreShort_AndTheSpendingCashIsUnbudgeted()
    {
        var s = AfterRow11();

        var first = await Row(Currency.Pln);
        first.BucketsAvailable.ShouldBe(Pln(13580m));
        first.Difference.ShouldBe(Pln(0m));
        first.Unbudgeted.ShouldBe(Pln(0m));
        first.Groups.ShouldBeEmpty();

        await SetSpendingAsync(s.Cash);
        scenario.Home(s.Cushion, s.Main);
        scenario.Home(s.Car, s.Main);

        var row = await Row(Currency.Pln);
        row.BucketsAvailable.ShouldBe(Pln(13580m));
        row.Difference.ShouldBe(Pln(-1000m));
        row.Unbudgeted.ShouldBe(Pln(1000m));
        row.Reason.ShouldBeNull();
        row.ProposedAdjustment.ShouldBeNull();
        row.Accounts.Single(account => account.AccountId == s.Cash.Id).Purpose.ShouldBe(ReconciliationAccountPurpose.Spending);
        row.Accounts.Single(account => account.AccountId == s.Main.Id).Purpose.ShouldBe(ReconciliationAccountPurpose.Savings);

        var group = row.Groups.ShouldHaveSingleItem();
        group.BucketIds.ShouldBe([s.Cushion.Id, s.Car.Id], ignoreOrder: true);
        group.Accounts.ShouldHaveSingleItem().ShouldBe(new ReconciliationAccountDto(s.Main.Id, Pln(12580m), Today));
        group.BucketsAvailable.ShouldBe(Pln(13580m));
        group.Difference.ShouldBe(Pln(-1000m));
        group.Unbudgeted.ShouldBe(Pln(0m));
        group.Reason.ShouldBeNull();
        group.ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(null, Pln(1000m), AdjustmentDirection.Decrease));
    }

    [Fact]
    public async Task Row20_TheSpendingAccountAsAHomeAccount_MakesOneSettledGroup()
    {
        var s = AfterRow11();
        await SetSpendingAsync(s.Cash);
        scenario.Home(s.Cushion, s.Main);
        scenario.Home(s.Car, s.Main, s.Cash);

        var row = await Row(Currency.Pln);

        row.Difference.ShouldBe(Pln(0m));
        row.Unbudgeted.ShouldBe(Pln(0m));
        var group = row.Groups.ShouldHaveSingleItem();
        group.BucketIds.ShouldBe([s.Cushion.Id, s.Car.Id], ignoreOrder: true);
        group.Accounts.Select(account => account.AccountId).ShouldBe([s.Main.Id, s.Cash.Id], ignoreOrder: true);
        group.BucketsAvailable.ShouldBe(Pln(13580m));
        group.Accounts.Sum(account => account.Balance!.Amount).ShouldBe(13580m);
        group.Difference.ShouldBe(Pln(0m));
        group.Unbudgeted.ShouldBe(Pln(0m));
        group.ProposedAdjustment.ShouldBeNull();
    }

    [Fact]
    public async Task Row21_TheEuroGroup_ThenWithUnallocated_ThenOnThePreviousMonthsLastDay()
    {
        var s = AfterRow11();
        await SetSpendingAsync(s.Cash);
        scenario.Home(s.Cushion, s.Main);
        scenario.Home(s.Car, s.Main, s.Cash);
        scenario.Home(s.Holiday, s.Euro);

        var apart = await Row(Currency.Eur);
        apart.Difference.ShouldBeNull();
        apart.Reason.ShouldBe(BudgetErrorCodes.ReconciliationNoAccounts);
        apart.ProposedAdjustment.ShouldBeNull();
        apart.BucketsAvailable.ShouldBe(Eur(505m));
        var alone = apart.Groups.ShouldHaveSingleItem();
        alone.BucketIds.ShouldBe([s.Holiday.Id]);
        alone.Difference.ShouldBe(Eur(5m));
        alone.ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(null, Eur(5m), AdjustmentDirection.Increase, s.Holiday.Id));

        scenario.Home(s.Spare, s.Euro);

        var together = await Row(Currency.Eur);
        together.Difference.ShouldBe(Eur(0m));
        together.Reason.ShouldBeNull();
        var group = together.Groups.ShouldHaveSingleItem();
        group.BucketIds.ShouldBe([s.Holiday.Id, s.Spare.Id], ignoreOrder: true);
        group.BucketsAvailable.ShouldBe(Eur(505m));
        group.Difference.ShouldBe(Eur(0m));
        group.ProposedAdjustment.ShouldBeNull();

        // 31 December: today's home accounts apply; no balance was recorded by then, and Unallocated held nothing yet.
        var past = await Reconcile(Today.AddDays(-15));
        var pln = past.Single(row => row.Currency == Currency.Pln);
        pln.BucketsAvailable.ShouldBe(Pln(13100m));
        pln.Reason.ShouldBe(BudgetErrorCodes.ReconciliationBalanceMissing);
        pln.Groups.ShouldHaveSingleItem().BucketIds.ShouldBe([s.Cushion.Id, s.Car.Id], ignoreOrder: true);
        var eur = past.Single(row => row.Currency == Currency.Eur);
        eur.BucketsAvailable.ShouldBe(Eur(500m));
        eur.Groups.ShouldHaveSingleItem().BucketIds.ShouldBe([s.Holiday.Id, s.Spare.Id], ignoreOrder: true);
        eur.Groups[0].Reason.ShouldBe(BudgetErrorCodes.ReconciliationBalanceMissing);
    }

    [Theory]
    [InlineData(130, 20, AdjustmentDirection.Increase, true)]
    [InlineData(105, 5, AdjustmentDirection.Decrease, true)]
    [InlineData(50, 60, AdjustmentDirection.Decrease, false)]
    public async Task AGroupWithUnallocated_ProposesOnIt_ADecreaseOnlyWhenItFits(int balance, int amount, AdjustmentDirection direction, bool preselected)
    {
        var spare = scenario.Unallocated(Currency.Pln);
        var main = scenario.Savings("Main");
        var bank = scenario.Account("Bank");
        scenario.Adjust(spare, 10m, DomainAdjustmentDirection.Increase, daysAgo: 20);
        scenario.Opening(main, 100m, daysAgo: 20);
        scenario.Observe(bank, balance);
        scenario.Home(spare, bank);
        scenario.Home(main, bank);

        var row = await Row(Currency.Pln);

        row.Groups.ShouldHaveSingleItem().ProposedAdjustment
            .ShouldBe(new ProposedAdjustmentDto(preselected ? Currency.Pln : null, Pln(amount), direction));
        row.ProposedAdjustment.ShouldBeNull();
    }

    [Theory]
    [InlineData(130, AdjustmentDirection.Increase)]
    [InlineData(70, AdjustmentDirection.Decrease)]
    public async Task AGroupsOnlyBucket_IsProposed(int balance, AdjustmentDirection direction)
    {
        var main = scenario.Savings("Main");
        var bank = scenario.Account("Bank");
        scenario.Opening(main, 100m, daysAgo: 20);
        scenario.Observe(bank, balance);
        scenario.Home(main, bank);

        (await Row(Currency.Pln)).Groups.ShouldHaveSingleItem().ProposedAdjustment
            .ShouldBe(new ProposedAdjustmentDto(null, Pln(30m), direction, main.Id));
    }

    [Fact]
    public async Task AGroupsOnlyBucket_IsNotPreselected_WhenTheDecreaseDoesNotFit()
    {
        var main = scenario.Savings("Main");
        var bank = scenario.Account("Bank");
        scenario.Opening(main, 100m, daysAgo: 30);
        scenario.Observe(bank, 20m, daysAgo: 10);
        scenario.Spend(main, 90m, daysAgo: 1);
        scenario.Home(main, bank);

        var row = (await Reconcile(Today.AddDays(-10))).Single();

        row.Groups.ShouldHaveSingleItem().ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(null, Pln(80m), AdjustmentDirection.Decrease));
    }

    [Theory]
    [InlineData(130, AdjustmentDirection.Increase)]
    [InlineData(70, AdjustmentDirection.Decrease)]
    public async Task AnArchivedOnlyBucket_IsNeverPreselected(int balance, AdjustmentDirection direction)
    {
        var gone = scenario.Savings("Gone", status: BucketStatus.Archived);
        var bank = scenario.Account("Bank");
        scenario.Opening(gone, 100m, daysAgo: 30);
        scenario.Spend(gone, 100m, daysAgo: 5);
        scenario.Observe(bank, balance, daysAgo: 10);
        scenario.Home(gone, bank);

        var row = (await Reconcile(Today.AddDays(-10))).Single();

        row.Groups.ShouldHaveSingleItem().ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(null, Pln(30m), direction));
    }

    [Theory]
    [InlineData(230, AdjustmentDirection.Increase)]
    [InlineData(170, AdjustmentDirection.Decrease)]
    public async Task AGroupOfSeveralBuckets_WithoutUnallocated_NamesNone(int balance, AdjustmentDirection direction)
    {
        var first = scenario.Savings("First");
        var second = scenario.Savings("Second");
        var bank = scenario.Account("Bank");
        scenario.Opening(first, 100m, daysAgo: 20);
        scenario.Opening(second, 100m, daysAgo: 20);
        scenario.Observe(bank, balance);
        scenario.Home(first, bank);
        scenario.Home(second, bank);

        (await Row(Currency.Pln)).Groups.ShouldHaveSingleItem().ProposedAdjustment
            .ShouldBe(new ProposedAdjustmentDto(null, Pln(30m), direction));
    }

    [Theory]
    [InlineData(130, AdjustmentDirection.Increase)]
    [InlineData(70, AdjustmentDirection.Decrease)]
    public async Task TheRest_PreselectsNothing_WhenUnallocatedIsInAGroup(int balance, AdjustmentDirection direction)
    {
        var spare = scenario.Unallocated(Currency.Pln);
        var main = scenario.Savings("Main");
        var bank = scenario.Account("Bank");
        var cash = scenario.Account("Cash");
        scenario.Adjust(spare, 500m, DomainAdjustmentDirection.Increase, daysAgo: 20);
        scenario.Opening(main, 100m, daysAgo: 20);
        scenario.Observe(bank, 500m);
        scenario.Observe(cash, balance);
        scenario.Home(spare, bank);

        var row = await Row(Currency.Pln);

        row.ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(null, Pln(30m), direction));
        row.Groups.ShouldHaveSingleItem().ProposedAdjustment.ShouldBeNull();
    }

    [Fact]
    public async Task TheRestsProposal_IsGiven_WhenAGroupHasNoDifference()
    {
        var linked = scenario.Savings("Linked");
        var other = scenario.Savings("Other");
        var bank = scenario.Account("Bank");
        var cash = scenario.Account("Cash");
        scenario.Opening(other, 100m, daysAgo: 20);
        scenario.Observe(cash, 130m);
        scenario.Home(linked, bank);

        var row = await Row(Currency.Pln);

        row.Difference.ShouldBeNull();
        row.Reason.ShouldBe(BudgetErrorCodes.ReconciliationBalanceMissing);
        row.ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(Currency.Pln, Pln(30m), AdjustmentDirection.Increase));
        var group = row.Groups.ShouldHaveSingleItem();
        group.Difference.ShouldBeNull();
        group.ProposedAdjustment.ShouldBeNull();
    }

    [Fact]
    public async Task TheRestsProposal_IsGiven_WhenThePartsCancelOut()
    {
        var linked = scenario.Savings("Linked");
        var other = scenario.Savings("Other");
        var bank = scenario.Account("Bank");
        var cash = scenario.Account("Cash");
        scenario.Opening(linked, 100m, daysAgo: 20);
        scenario.Opening(other, 100m, daysAgo: 20);
        scenario.Observe(bank, 70m);
        scenario.Observe(cash, 130m);
        scenario.Home(linked, bank);

        var row = await Row(Currency.Pln);

        row.Difference.ShouldBe(Pln(0m));
        row.ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(Currency.Pln, Pln(30m), AdjustmentDirection.Increase));
        row.Groups.ShouldHaveSingleItem().ProposedAdjustment.ShouldBe(new ProposedAdjustmentDto(null, Pln(30m), AdjustmentDirection.Decrease, linked.Id));
    }

    [Fact]
    public async Task WithoutLinks_TheRestIsEverything_AndEqualsTheRow()
    {
        var s = AfterRow11();

        var row = await Row(Currency.Pln);

        row.Groups.ShouldBeEmpty();
        row.Rest.BucketIds.ShouldBe(new[] { s.Cushion.Id, s.Car.Id }.Order());
        row.Rest.Accounts.ShouldBe(row.Accounts);
        row.Rest.BucketsAvailable.ShouldBe(row.BucketsAvailable);
        row.Rest.Difference.ShouldBe(row.Difference);
        row.Rest.Reason.ShouldBe(row.Reason);
    }

    [Fact]
    public async Task TheRest_BesideAGroup_HasItsOwnSidesAndDifference()
    {
        var linked = scenario.Savings("Linked");
        var other = scenario.Savings("Other");
        var bank = scenario.Account("Bank");
        var cash = scenario.Account("Cash");
        scenario.Opening(linked, 100m, daysAgo: 20);
        scenario.Opening(other, 100m, daysAgo: 20);
        scenario.Observe(bank, 70m);
        scenario.Observe(cash, 130m);
        scenario.Home(linked, bank);

        var row = await Row(Currency.Pln);

        row.Rest.BucketIds.ShouldBe([other.Id]);
        row.Rest.Accounts.ShouldHaveSingleItem().ShouldBe(new ReconciliationAccountDto(cash.Id, Pln(130m), Today));
        row.Rest.BucketsAvailable.ShouldBe(Pln(100m));
        row.Rest.Difference.ShouldBe(Pln(30m));
        row.Rest.Reason.ShouldBeNull();
    }

    [Fact]
    public async Task TheRest_WithAFilledUnallocatedAndNoAccount_HasNoDifference()
    {
        var holiday = scenario.Savings("Holiday", Currency.Eur);
        var euro = scenario.Account("Euro", Currency.Eur);
        var spare = scenario.Unallocated(Currency.Eur);
        scenario.Opening(holiday, 500m, daysAgo: 20);
        scenario.Adjust(spare, 5m, DomainAdjustmentDirection.Increase, daysAgo: 1);
        scenario.Observe(euro, 505m);
        scenario.Home(holiday, euro);

        var rest = (await Row(Currency.Eur)).Rest;

        rest.BucketIds.ShouldBe([spare.Id]);
        rest.Accounts.ShouldBeEmpty();
        rest.BucketsAvailable.ShouldBe(Eur(5m));
        rest.Difference.ShouldBeNull();
        rest.Reason.ShouldBe(BudgetErrorCodes.ReconciliationNoAccounts);
    }

    [Fact]
    public async Task AnUnlinkedSpendingAccount_IsNotInTheRest()
    {
        var main = scenario.Savings("Main");
        var bank = scenario.Account("Bank");
        var cash = scenario.Account("Cash");
        scenario.Opening(main, 100m, daysAgo: 20);
        scenario.Observe(bank, 100m);
        scenario.Observe(cash, 40m);
        await SetSpendingAsync(cash);

        var row = await Row(Currency.Pln);

        row.Accounts.Count.ShouldBe(2);
        row.Rest.Accounts.ShouldHaveSingleItem().AccountId.ShouldBe(bank.Id);
        row.Rest.Difference.ShouldBe(Pln(0m));
        row.Unbudgeted.ShouldBe(Pln(40m));
    }

    // Where scenario row 11 leaves the owner, in the variant of step 22: rows 2 to 10 as entries, rows 8 to 10's balances recorded today.
    private Scenario AfterRow11()
    {
        var cushion = scenario.Savings("Cushion");
        var car = scenario.Savings("Car");
        var holiday = scenario.Savings("Holiday", Currency.Eur);
        var main = scenario.Account("Main");
        var cash = scenario.Account("Cash");
        var euro = scenario.Account("Euro", Currency.Eur);
        scenario.Account("Spare", status: FinTrack.Accounts.Domain.Accounts.AccountStatus.Archived);

        // M-2: 1 November is 75 days ago.
        scenario.Opening(cushion, 10000m, daysAgo: 75);
        scenario.Opening(car, 2000m, daysAgo: 75);
        scenario.Opening(holiday, 500m, daysAgo: 75);
        scenario.Deposit(cushion, 3000m, daysAgo: 66);
        scenario.Deposit(car, 500m, daysAgo: 61);
        scenario.Spend(cushion, 1200m, daysAgo: 56);

        // M-1.
        var first = scenario.Borrow(cushion, 1500m, daysAgo: 36);
        scenario.Deposit(car, 300m, daysAgo: 31);

        // M.
        var second = scenario.Borrow(cushion, 500m, daysAgo: 5);
        scenario.Repay(first, 750m, daysAgo: 4);
        scenario.Repay(second, 250m, daysAgo: 4);
        scenario.Adjust(cushion, 20m, DomainAdjustmentDirection.Decrease, daysAgo: 1);
        var spare = scenario.Unallocated(Currency.Eur);
        scenario.Adjust(spare, 5m, DomainAdjustmentDirection.Increase, daysAgo: 1);

        scenario.Observe(main, 12580m);
        scenario.Observe(cash, 1000m);
        scenario.Observe(euro, 505m);

        return new Scenario(cushion, car, holiday, spare, main, cash, euro);
    }

    private sealed record Scenario(Bucket Cushion, Bucket Car, Bucket Holiday, Bucket Spare, Account Main, Account Cash, Account Euro);

    private async Task SetSpendingAsync(Account account)
    {
        var loader = new AccountsStateLoader(scenario.Accounts, scenario.Accounts);
        var set = await new SetAccountPurposeHandler(loader, scenario.Accounts).Handle(new SetAccountPurpose(account.Id, ContractPurpose.Spending), Cancellation);
        set.IsSuccess.ShouldBeTrue();
    }

    private async Task<IReadOnlyList<ReconciliationDto>> Reconcile(DateOnly? asOf = null) =>
        (await new GetReconciliationHandler(scenario.Loader, scenario.Clock, scenario.Accounts).Handle(new GetReconciliation(asOf), Cancellation)).Value;

    private async Task<ReconciliationDto> Row(Currency currency) => (await Reconcile()).Single(row => row.Currency == currency);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static Money Eur(decimal amount) => Money.From(amount, Currency.Eur);
}
