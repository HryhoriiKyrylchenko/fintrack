using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using AdjustmentDirection = FinTrack.Budget.Contracts.V1.Journal.AdjustmentDirection;

namespace FinTrack.Budget.Application.Tests.Reports;

/// <summary>
/// <c>GetMonthlyReport</c> through the real command handlers (plan 2 step 8): the figures of scenario rows 4, 5 and 11, written here by hand
/// from the plan's table and never computed by the code under test, then the rules around them (a plan-linked transfer is never income,
/// reversals as known today, archived and investment buckets, the plan rows, the conversion). Today is 8 December 2026 (M), the owner is in
/// Warsaw and reports in PLN; M-1 is November and M-2 October.
/// </summary>
public class GetMonthlyReportHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly YearMonth M = new(2026, 12);
    private static readonly YearMonth M1 = new(2026, 11);
    private static readonly YearMonth M2 = new(2026, 10);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    private static readonly string[] LineNames =
    [
        "Income", "OpeningBalances", "Spends", "TransfersIn", "TransfersOut", "AdjustmentsUp", "AdjustmentsDown",
        "LoansOpened", "LoansOpenedToOutside", "LoansRepaid", "LoansRepaidFromOutside", "Waived",
    ];

    // Rows 1 to 7 and 10 of the scenario, through the real handlers (row 6 by PausePlan once per plan, row 7 by AllocatePayment with two repayment lines).
    internal sealed record Scenario(ReportBudget Budget, Guid Cushion, Guid Car, Guid Holiday, Guid CarPlan, Guid HolidayPlan);

    internal static Scenario BuildScenario()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var cushion = budget.Bucket("Cushion", Currency.Pln);
        var car = budget.Bucket("Car", Currency.Pln);
        var holiday = budget.Bucket("Holiday", Currency.Eur);

        budget.Opening(cushion, 10_000m, Day(2026, 10, 1));
        budget.Opening(car, 2_000m, Day(2026, 10, 1));
        budget.Opening(holiday, 500m, Day(2026, 10, 1));

        budget.Deposit(cushion, 3_000m, Day(2026, 10, 10));
        budget.Spend(cushion, 1_200m, Day(2026, 10, 20));
        var carPlan = budget.Plan(car, 500m, M2, Today);
        var holidayPlan = budget.Plan(holiday, 100m, M2, Today);
        budget.Deposit(car, 500m, Day(2026, 10, 15), carPlan);
        budget.Deposit(car, 300m, Day(2026, 11, 15), carPlan);

        var loanM1 = budget.Borrow(cushion, 1_500m, Day(2026, 11, 10));
        budget.Pause(carPlan, M, M, PauseMode.Skip, Today);
        budget.Pause(holidayPlan, M, M, PauseMode.Skip, Today);
        var loanM = budget.Borrow(cushion, 500m, Day(2026, 12, 3));
        budget.PayLoansFromOutside(Currency.Pln, Today, (loanM1, 750m), (loanM, 250m));

        budget.Adjust(cushion, 20m, AdjustmentDirection.Decrease, Today);
        budget.AdjustUnallocated(Currency.Eur, 5m, AdjustmentDirection.Increase, Today);
        return new Scenario(budget, cushion, car, holiday, carPlan, holidayPlan);
    }

    // Every line of the section equals the expected figure, or zero when it is not named; every amount is in the section's currency.
    private static void ShouldHaveFigures(MonthlyCurrencySectionDto section, decimal start, decimal end, params (string Line, decimal Amount)[] expected)
    {
        var actual = new Dictionary<string, Money>
        {
            ["Income"] = section.Income,
            ["OpeningBalances"] = section.OpeningBalances,
            ["Spends"] = section.Spends,
            ["TransfersIn"] = section.TransfersIn,
            ["TransfersOut"] = section.TransfersOut,
            ["AdjustmentsUp"] = section.AdjustmentsUp,
            ["AdjustmentsDown"] = section.AdjustmentsDown,
            ["LoansOpened"] = section.LoansOpened,
            ["LoansOpenedToOutside"] = section.LoansOpenedToOutside,
            ["LoansRepaid"] = section.LoansRepaid,
            ["LoansRepaidFromOutside"] = section.LoansRepaidFromOutside,
            ["Waived"] = section.Waived,
        };
        var wanted = LineNames.ToDictionary(name => name, _ => 0m);
        foreach (var (line, amount) in expected)
        {
            wanted.ContainsKey(line).ShouldBeTrue($"{line} is not a line");
            wanted[line] = amount;
        }

        foreach (var name in LineNames)
        {
            actual[name].Amount.ShouldBe(wanted[name], $"{section.Currency.Code} {name}");
            actual[name].Currency.ShouldBe(section.Currency, $"{section.Currency.Code} {name}");
        }

        section.NetWorthStart.ShouldBe(Money.From(start, section.Currency), $"{section.Currency.Code} start");
        section.NetWorthEnd.ShouldBe(Money.From(end, section.Currency), $"{section.Currency.Code} end");
        section.NetWorthChange.ShouldBe(Money.From(end - start, section.Currency), $"{section.Currency.Code} change");
    }

    private static void ShouldHavePlans(MonthlyCurrencySectionDto section, params (string Bucket, decimal Accrued, decimal Contributed, decimal Waived, decimal Carried, PauseMode? Paused)[] expected) =>
        section.Plans
            .Select(plan => (plan.BucketName, plan.Accrued.Amount, plan.Contributed.Amount, plan.Waived.Amount, plan.ShortfallCarried.Amount, plan.Paused))
            .ShouldBe(expected.Select(plan => (plan.Bucket, plan.Accrued, plan.Contributed, plan.Waived, plan.Carried, plan.Paused)));

    private static async Task<MonthlyReportDto> Read(ReportBudget budget, YearMonth? month = null, FakeFxRateProvider? rates = null)
    {
        var result = await budget.ReportAsync(month, rates);
        result.IsSuccess.ShouldBeTrue(string.Join(", ", result.Errors.Select(error => error.Message)));
        return result.Value;
    }

    [Fact]
    public async Task Row4_TheReportOfM2()
    {
        var report = await Read(BuildScenario().Budget, M2);

        report.Month.ShouldBe(M2);
        report.StartDay.ShouldBe(Day(2026, 9, 30));
        report.EndDay.ShouldBe(Day(2026, 10, 31));
        report.KnownOn.ShouldBe(Today);
        report.ReportingCurrency.ShouldBe(Currency.Pln);
        report.Currencies.Select(section => section.Currency).ShouldBe([Currency.Pln, Currency.Eur]);

        var pln = report.Currencies[0];
        ShouldHaveFigures(pln, 0m, 14_300m, ("Income", 3_500m), ("OpeningBalances", 12_000m), ("Spends", 1_200m));
        ShouldHavePlans(pln, ("Car", 500m, 500m, 0m, 0m, null));

        var eur = report.Currencies[1];
        ShouldHaveFigures(eur, 0m, 500m, ("OpeningBalances", 500m));
        ShouldHavePlans(eur, ("Holiday", 100m, 0m, 0m, 100m, null));
    }

    [Fact]
    public async Task Row5_TheReportOfM1()
    {
        var report = await Read(BuildScenario().Budget, M1);

        report.StartDay.ShouldBe(Day(2026, 10, 31));
        report.EndDay.ShouldBe(Day(2026, 11, 30));
        report.Currencies.Select(section => section.Currency).ShouldBe([Currency.Pln, Currency.Eur]);

        var pln = report.Currencies[0];
        ShouldHaveFigures(pln, 14_300m, 13_100m, ("Income", 300m), ("LoansOpened", 1_500m), ("LoansOpenedToOutside", 1_500m));
        pln.NetWorthChange.ShouldBe(Pln(-1_200m));
        ShouldHavePlans(pln, ("Car", 500m, 300m, 0m, 200m, null));

        var eur = report.Currencies[1];
        ShouldHaveFigures(eur, 500m, 500m);
        ShouldHavePlans(eur, ("Holiday", 100m, 0m, 0m, 200m, null));
    }

    [Fact]
    public async Task Row11_TheReportOfM_TheCurrentMonth_EndsToday()
    {
        var scenario = BuildScenario();

        var report = await Read(scenario.Budget, M);

        report.Month.ShouldBe(M);
        report.StartDay.ShouldBe(Day(2026, 11, 30));
        report.EndDay.ShouldBe(Today);
        report.Currencies.Select(section => section.Currency).ShouldBe([Currency.Pln, Currency.Eur]);

        var pln = report.Currencies[0];
        ShouldHaveFigures(
            pln, 13_100m, 13_580m,
            ("AdjustmentsDown", 20m), ("LoansOpened", 500m), ("LoansOpenedToOutside", 500m), ("LoansRepaid", 1_000m), ("LoansRepaidFromOutside", 1_000m));
        pln.NetWorthChange.ShouldBe(Pln(480m));
        ShouldHavePlans(pln, ("Car", 0m, 0m, 0m, 200m, PauseMode.Skip));

        var eur = report.Currencies[1];
        ShouldHaveFigures(eur, 500m, 505m, ("AdjustmentsUp", 5m));
        ShouldHavePlans(eur, ("Holiday", 0m, 0m, 0m, 200m, PauseMode.Skip));

        // The default month is the current one.
        (await Read(scenario.Budget)).Currencies[0].NetWorthEnd.ShouldBe(Pln(13_580m));
    }

    [Fact]
    public async Task APlanRow_NamesItsPlanAndBucket_ByTheirIds()
    {
        var scenario = BuildScenario();

        var row = (await Read(scenario.Budget, M2)).Currencies[0].Plans.ShouldHaveSingleItem();

        row.PlanId.ShouldBe(scenario.CarPlan);
        row.BucketId.ShouldBe(scenario.Car);
        row.BucketName.ShouldBe("Car");
    }

    [Fact]
    public async Task APlanLinkedTransfer_CountsAsAContributionAndATransfer_NeverAsIncome()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var main = budget.Bucket("Main", Currency.Pln);
        var car = budget.Bucket("Car", Currency.Pln);
        budget.Opening(main, 1_000m, Day(2026, 12, 1));
        var plan = budget.Plan(car, 500m, M, Today);
        budget.Transfer(main, car, 300m, Day(2026, 12, 5), plan: plan);

        var pln = (await Read(budget, M)).Currencies.ShouldHaveSingleItem();

        ShouldHaveFigures(pln, 0m, 1_000m, ("OpeningBalances", 1_000m), ("TransfersIn", 300m), ("TransfersOut", 300m));
        pln.Income.ShouldBe(Pln(0m));
        ShouldHavePlans(pln, ("Car", 500m, 300m, 0m, 200m, null));
    }

    [Fact]
    public async Task ATransferBetweenCurrencies_ShowsWhatLeftAndWhatArrived_EachInItsOwnCurrency()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var main = budget.Bucket("Main", Currency.Pln);
        var euro = budget.Bucket("Euro", Currency.Eur);
        budget.Opening(main, 1_000m, Day(2026, 12, 1));
        budget.Transfer(main, euro, 430m, Day(2026, 12, 5), received: 100m, fee: 5m);

        var report = await Read(budget, M);

        ShouldHaveFigures(report.Currencies[0], 0m, 570m, ("OpeningBalances", 1_000m), ("TransfersOut", 430m));
        ShouldHaveFigures(report.Currencies[1], 0m, 100m, ("TransfersIn", 100m));
    }

    [Fact]
    public async Task AWaiver_IsALineAndAPlanFigure_AndASectionCanExistOnPlanFiguresAlone()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var car = budget.Bucket("Car", Currency.Pln);
        var plan = budget.Plan(car, 500m, M2, Today);
        budget.Waive(plan, 300m, Currency.Pln, Day(2026, 12, 3));

        var inM = (await Read(budget, M)).Currencies.ShouldHaveSingleItem();
        var inM1 = (await Read(budget, M1)).Currencies.ShouldHaveSingleItem();

        ShouldHaveFigures(inM, 0m, 0m, ("Waived", 300m));
        ShouldHavePlans(inM, ("Car", 500m, 0m, 300m, 1_200m, null));
        ShouldHaveFigures(inM1, 0m, 0m);
        ShouldHavePlans(inM1, ("Car", 500m, 0m, 0m, 1_000m, null));
    }

    [Fact]
    public async Task PlanRows_AreThePlansThatCoverTheMonth_OrCarryAFigure()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var owing = budget.Bucket("Owing", Currency.Pln);
        var settled = budget.Bucket("Settled", Currency.Pln);
        var later = budget.Bucket("Later", Currency.Pln);
        var covering = budget.Bucket("Covering", Currency.Pln);
        budget.Plan(owing, 100m, new YearMonth(2026, 9), Today, to: M2);
        var settledPlan = budget.Plan(settled, 100m, new YearMonth(2026, 9), Today, to: M2);
        budget.Deposit(settled, 200m, Day(2026, 10, 20), settledPlan);
        budget.Plan(later, 100m, new YearMonth(2027, 3), Today);
        budget.Plan(covering, 100m, M, Today);

        var pln = (await Read(budget, M)).Currencies.ShouldHaveSingleItem();

        // Ended with a shortfall of 200.00 still carried: listed. Ended and settled, not yet started: not listed. Covering the month: listed.
        ShouldHavePlans(pln, ("Owing", 0m, 0m, 0m, 200m, null), ("Covering", 100m, 0m, 0m, 100m, null));
    }

    [Fact]
    public async Task APlanPausedForTheMonth_IsListedWithItsMode_AndAShiftPauseToo()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var skipped = budget.Bucket("Skipped", Currency.Pln);
        var shifted = budget.Bucket("Shifted", Currency.Pln);
        budget.Opening(skipped, 10m, Day(2026, 12, 2));
        var skipPlan = budget.Plan(skipped, 100m, M, Today);
        var shiftPlan = budget.Plan(shifted, 100m, M, Today, to: new YearMonth(2027, 2));
        budget.Pause(skipPlan, M, M, PauseMode.Skip, Today);
        budget.Pause(shiftPlan, M, M, PauseMode.Shift, Today);

        var pln = (await Read(budget, M)).Currencies.ShouldHaveSingleItem();

        ShouldHavePlans(pln, ("Skipped", 0m, 0m, 0m, 0m, PauseMode.Skip), ("Shifted", 0m, 0m, 0m, 0m, PauseMode.Shift));

        // An empty bucket with a covering plan and no figure at all gives no section.
        var empty = new ReportBudget(Now).WithSettings(Currency.Pln);
        var idle = empty.Bucket("Idle", Currency.Pln);
        empty.Pause(empty.Plan(idle, 100m, M, Today), M, M, PauseMode.Skip, Today);

        (await Read(empty, M)).Currencies.ShouldBeEmpty();
    }

    [Fact]
    public async Task AReversalDatedInTheMonth_RemovesTheEntryFromItsOwnMonth_AndIsNeverALine()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var main = budget.Bucket("Main", Currency.Pln);
        budget.Opening(main, 100m, Day(2026, 10, 1));
        var deposit = budget.Deposit(main, 1_000m, Day(2026, 10, 10));
        budget.Reverse(deposit, Today);

        var inM2 = (await Read(budget, M2)).Currencies.ShouldHaveSingleItem();
        var inM = (await Read(budget, M)).Currencies.ShouldHaveSingleItem();

        // As known today: the deposit never happened, in October's income and in its net worth.
        ShouldHaveFigures(inM2, 0m, 100m, ("OpeningBalances", 100m));
        ShouldHaveFigures(inM, 100m, 100m);
    }

    [Fact]
    public async Task AnArchivedBucket_ThatHeldMoneyInAPastMonth_CountsInThatMonthsNetWorth()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var old = budget.Bucket("Old", Currency.Pln);
        budget.Opening(old, 200m, Day(2026, 10, 1));
        budget.Spend(old, 200m, Day(2026, 11, 15));
        budget.Archive(old);

        var inM2 = (await Read(budget, M2)).Currencies.ShouldHaveSingleItem();
        var inM1 = (await Read(budget, M1)).Currencies.ShouldHaveSingleItem();
        var inM = await Read(budget, M);

        ShouldHaveFigures(inM2, 0m, 200m, ("OpeningBalances", 200m));
        ShouldHaveFigures(inM1, 200m, 0m, ("Spends", 200m));
        inM.Currencies.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnInvestmentBucket_CountsAtNetInvested_AndIsConverted()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var coins = budget.Bucket("Coins", Currency.Usd, BucketKind.Investment, InvestmentProfile.Crypto);
        budget.Deposit(coins, 900m, Day(2026, 12, 2));
        var rates = new FakeFxRateProvider()
            .WithRatesOn(Day(2026, 11, 30), Day(2026, 11, 30), (Currency.Eur, 1m), (Currency.Usd, 1.25m), (Currency.Pln, 5m))
            .WithRatesOn(Today, Today, (Currency.Eur, 1m), (Currency.Usd, 1.25m), (Currency.Pln, 5m));

        var report = await Read(budget, M, rates);

        var usd = report.Currencies.ShouldHaveSingleItem();
        ShouldHaveFigures(usd, 0m, 900m, ("Income", 900m));

        // 5 PLN per EUR and 1.25 USD per EUR make 4 PLN per USD.
        usd.EndConversion.ShouldBe(new ConversionDto(Pln(3_600m), 4m, Today));
        report.Reporting.End.ShouldBe(new ConvertedTotalDto(Pln(3_600m), Today, null));
    }

    [Fact]
    public async Task Sections_AreOrdered_TheReportingCurrencyFirst_ThenByCode()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Eur);
        foreach (var currency in new[] { Currency.Usd, Currency.Pln, Currency.Eur })
        {
            budget.Opening(budget.Bucket("Bucket " + currency.Code, currency), 10m, Day(2026, 12, 2));
        }

        var report = await Read(budget, M);

        report.Currencies.Select(section => section.Currency).ShouldBe([Currency.Eur, Currency.Pln, Currency.Usd]);
    }

    [Fact]
    public async Task AMonthBeforeTheFirstEntry_IsAnOrdinaryAnswer_WithoutSectionsAndWithoutAnyRateLookup()
    {
        var scenario = BuildScenario();
        var rates = new FakeFxRateProvider();

        var report = await Read(scenario.Budget, new YearMonth(2026, 5), rates);

        report.Currencies.ShouldBeEmpty();
        report.StartDay.ShouldBe(Day(2026, 4, 30));
        report.EndDay.ShouldBe(Day(2026, 5, 31));
        report.Reporting.ShouldBe(new MonthlyReportingSummaryDto(new ConvertedTotalDto(Pln(0m), null, null), new ConvertedTotalDto(Pln(0m), null, null), Pln(0m)));
        rates.RatesOnCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task OnlyTheReportingCurrency_AsksForNoRate_AndShowsItsOwnFigures()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var main = budget.Bucket("Main", Currency.Pln);
        budget.Opening(main, 250m, Day(2026, 12, 2));
        var rates = new FakeFxRateProvider();

        var report = await Read(budget, M, rates);

        rates.RatesOnCalls.ShouldBeEmpty();
        rates.Requests.ShouldBeEmpty();
        report.Currencies.ShouldHaveSingleItem().StartConversion.ShouldBeNull();
        report.Currencies[0].EndConversion.ShouldBeNull();
        report.Reporting.ShouldBe(new MonthlyReportingSummaryDto(new ConvertedTotalDto(Pln(0m), null, null), new ConvertedTotalDto(Pln(250m), null, null), Pln(250m)));
    }

    [Fact]
    public async Task APastMonth_AsksOnceForTheMonthEndThatNeedsARate()
    {
        var scenario = BuildScenario();
        var rates = new FakeFxRateProvider()
            .WithRatesOn(Day(2026, 9, 30), Day(2026, 9, 30), (Currency.Eur, 1m), (Currency.Pln, 4m))
            .WithRatesOn(Day(2026, 10, 31), Day(2026, 10, 30), (Currency.Eur, 1m), (Currency.Pln, 4.25m));

        var report = await Read(scenario.Budget, M2, rates);

        var call = rates.RatesOnCalls.ShouldHaveSingleItem();
        call.Dates.ShouldBe([Day(2026, 10, 31)]);
        call.Currencies.ShouldBe([Currency.Pln, Currency.Eur], ignoreOrder: true);
        rates.Requests.ShouldBeEmpty();

        var pln = report.Currencies[0];
        var eur = report.Currencies[1];
        pln.StartConversion.ShouldBeNull();
        pln.EndConversion.ShouldBeNull();
        eur.StartConversion.ShouldBeNull();

        // 500.00 EUR at 4.25 (published for Friday 30 October, the month end being a Saturday) is 2 125.00 PLN.
        eur.EndConversion.ShouldBe(new ConversionDto(Pln(2_125m), 4.25m, Day(2026, 10, 30)));
        report.Reporting.Start.ShouldBe(new ConvertedTotalDto(Pln(0m), null, null));
        report.Reporting.End.ShouldBe(new ConvertedTotalDto(Pln(16_425m), Day(2026, 10, 30), null));
        report.Reporting.Change.ShouldBe(Pln(16_425m));
    }

    [Fact]
    public async Task TheCurrentMonth_AsksForToday_NeverForItsLastDay()
    {
        var scenario = BuildScenario();
        var rates = new FakeFxRateProvider()
            .WithRatesOn(Day(2026, 11, 30), Day(2026, 11, 30), (Currency.Eur, 1m), (Currency.Pln, 4.2m))
            .WithRatesOn(Today, Today, (Currency.Eur, 1m), (Currency.Pln, 4.5m));

        var report = await Read(scenario.Budget, M, rates);

        var call = rates.RatesOnCalls.ShouldHaveSingleItem();
        call.Dates.ShouldBe([Day(2026, 11, 30), Today], ignoreOrder: true);
        call.Dates.ShouldNotContain(Day(2026, 12, 31));

        // 500.00 EUR at 4.2 is 2 100.00 and 505.00 EUR at 4.5 is 2 272.50: 13 100.00 + 2 100.00 and 13 580.00 + 2 272.50.
        report.Reporting.Start.ShouldBe(new ConvertedTotalDto(Pln(15_200m), Day(2026, 11, 30), null));
        report.Reporting.End.ShouldBe(new ConvertedTotalDto(Pln(15_852.50m), Today, null));

        // The change includes the movement of the rate: 652.50, while the lines alone explain 480.00 in PLN and 5.00 in EUR.
        report.Reporting.Change.ShouldBe(Pln(652.50m));
    }

    [Fact]
    public async Task AGapAtTheEndOnly_KeepsTheStart_GivesTheReasonAtTheEnd_AndNoChange()
    {
        var scenario = BuildScenario();
        var rates = new FakeFxRateProvider()
            .WithRatesOn(Day(2026, 10, 31), Day(2026, 10, 30), (Currency.Eur, 1m), (Currency.Pln, 4.25m));

        var report = await Read(scenario.Budget, M1, rates);

        rates.RatesOnCalls.ShouldHaveSingleItem();

        // 14 300.00 + 500.00 EUR at 4.25 (2 125.00).
        report.Reporting.Start.ShouldBe(new ConvertedTotalDto(Pln(16_425m), Day(2026, 10, 30), null));
        report.Reporting.End.ShouldBe(new ConvertedTotalDto(null, null, "fx.rate_unavailable"));
        report.Reporting.Change.ShouldBeNull();

        // The sections are intact; only the end point has no conversion.
        report.Currencies.Select(section => section.Currency).ShouldBe([Currency.Pln, Currency.Eur]);
        report.Currencies[1].StartConversion.ShouldBe(new ConversionDto(Pln(2_125m), 4.25m, Day(2026, 10, 30)));
        report.Currencies[1].EndConversion.ShouldBeNull();
        ShouldHaveFigures(report.Currencies[0], 14_300m, 13_100m, ("Income", 300m), ("LoansOpened", 1_500m), ("LoansOpenedToOutside", 1_500m));
    }

    [Fact]
    public async Task AGapAtBothEnds_GivesTheReasonAtBoth_WhenBothPointsNeedARate()
    {
        var report = await Read(BuildScenario().Budget, M1);

        report.Reporting.ShouldBe(new MonthlyReportingSummaryDto(new ConvertedTotalDto(null, null, "fx.rate_unavailable"), new ConvertedTotalDto(null, null, "fx.rate_unavailable"), null));
    }

    [Fact]
    public async Task AForeignCurrencyWithZeroNetWorthAtTheStart_NeedsNoRateThere_AndTheDayIsNotAsked()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Opening(budget.Bucket("Euro", Currency.Eur), 100m, Day(2026, 12, 2));

        // The start day (30 November) is a gap in the fake; it is not asked, so the start total is exact.
        var rates = new FakeFxRateProvider().WithRatesOn(Today, Today, (Currency.Eur, 1m), (Currency.Pln, 4.5m));

        var report = await Read(budget, M, rates);

        var call = rates.RatesOnCalls.ShouldHaveSingleItem();
        call.Dates.ShouldBe([Today]);
        call.Currencies.ShouldBe([Currency.Pln, Currency.Eur], ignoreOrder: true);
        var eur = report.Currencies.ShouldHaveSingleItem();
        eur.StartConversion.ShouldBeNull();
        eur.EndConversion.ShouldBe(new ConversionDto(Pln(450m), 4.5m, Today));
        report.Reporting.Start.ShouldBe(new ConvertedTotalDto(Pln(0m), null, null));
        report.Reporting.End.ShouldBe(new ConvertedTotalDto(Pln(450m), Today, null));
        report.Reporting.Change.ShouldBe(Pln(450m));
    }

    [Fact]
    public async Task AGapAtTheEnd_WithAZeroStart_KeepsTheExactStart()
    {
        var report = await Read(BuildScenario().Budget, M2);

        report.Reporting.ShouldBe(new MonthlyReportingSummaryDto(new ConvertedTotalDto(Pln(0m), null, null), new ConvertedTotalDto(null, null, "fx.rate_unavailable"), null));
    }

    [Fact]
    public async Task EachCurrency_IsConvertedOnce_NotTheirSum()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Opening(budget.Bucket("Euro", Currency.Eur), 0.10m, Day(2026, 12, 2));
        budget.Opening(budget.Bucket("Dollars", Currency.Usd), 0.10m, Day(2026, 12, 2));
        var rates = new FakeFxRateProvider()
            .WithRatesOn(Day(2026, 11, 30), Day(2026, 11, 30), (Currency.Eur, 1m), (Currency.Usd, 2m), (Currency.Pln, 4.25m))
            .WithRatesOn(Today, Today, (Currency.Eur, 1m), (Currency.Usd, 2m), (Currency.Pln, 4.25m));

        var report = await Read(budget, M, rates);

        // 0.10 EUR at 4.25 is 0.425, banker's rounding makes 0.42; 0.10 USD at 2.125 is 0.2125, which makes 0.21: together 0.63, where
        // rounding the unrounded sum (0.6375) would give 0.64.
        report.Currencies[0].EndConversion.ShouldBe(new ConversionDto(Pln(0.42m), 4.25m, Today));
        report.Currencies[1].EndConversion.ShouldBe(new ConversionDto(Pln(0.21m), 2.125m, Today));
        report.Reporting.End.Amount.ShouldBe(Pln(0.63m));
    }

    [Fact]
    public async Task BeforeTheFirstRun_IsSettingsNotFound()
    {
        (await new ReportBudget(Now).ReportAsync()).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task AMonthAfterTheCurrentOne_IsRefused_AndNeverClamped()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);

        (await budget.ReportAsync(new YearMonth(2027, 1))).ShouldFailWith(BudgetErrorCodes.ReportMonthInFuture, ErrorKind.BusinessRule);
        (await budget.ReportAsync(M)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task TheCurrentMonth_IsInTheOwnersTimeZone()
    {
        // 23:30 UTC on 31 December is already 1 January in Warsaw.
        var budget = new ReportBudget(new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.Zero)).WithSettings(Currency.Pln);

        var january = await Read(budget, new YearMonth(2027, 1));

        january.KnownOn.ShouldBe(Day(2027, 1, 1));
        january.EndDay.ShouldBe(Day(2027, 1, 1));
        (await budget.ReportAsync(new YearMonth(2027, 2))).ShouldFailWith(BudgetErrorCodes.ReportMonthInFuture, ErrorKind.BusinessRule);
        (await Read(budget)).Month.ShouldBe(new YearMonth(2027, 1));
    }

    [Fact]
    public async Task TheWaivers_OfSeveralPlansInOneCurrency_AreAdded()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var firstPlan = budget.Plan(budget.Bucket("Car", Currency.Pln), 500m, M2, Today);
        var secondPlan = budget.Plan(budget.Bucket("Roof", Currency.Pln), 400m, M2, Today);
        budget.Waive(firstPlan, 300m, Currency.Pln, Day(2026, 12, 3));
        budget.Waive(secondPlan, 200m, Currency.Pln, Day(2026, 12, 4));

        var section = (await Read(budget, M)).Currencies.ShouldHaveSingleItem();

        section.Waived.ShouldBe(Pln(500m));
    }

    [Fact]
    public async Task AnEndedPlan_IsListedWhenOnlyALatePaymentOrOnlyAWaiverFallsInTheMonth()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var paidLate = budget.Bucket("PaidLate", Currency.Pln);
        var waived = budget.Bucket("Waived", Currency.Pln);
        var paidLatePlan = budget.Plan(paidLate, 100m, new YearMonth(2026, 9), Today, to: M2);
        var waivedPlan = budget.Plan(waived, 100m, new YearMonth(2026, 9), Today, to: M2);
        budget.Deposit(paidLate, 200m, Day(2026, 12, 3), paidLatePlan);
        budget.Waive(waivedPlan, 200m, Currency.Pln, Day(2026, 12, 3));

        var section = (await Read(budget, M)).Currencies.ShouldHaveSingleItem();

        ShouldHavePlans(section, ("PaidLate", 0m, 200m, 0m, 0m, null), ("Waived", 0m, 0m, 200m, 0m, null));
    }

    [Fact]
    public async Task AMonthWhoseIncomeAndSpendingCancelOut_StillHasItsSection()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var cushion = budget.Bucket("Cushion", Currency.Pln);
        budget.Deposit(cushion, 100m, Day(2026, 11, 3));
        budget.Spend(cushion, 100m, Day(2026, 11, 4));

        var section = (await Read(budget, M1)).Currencies.ShouldHaveSingleItem();

        ShouldHaveFigures(section, 0m, 0m, ("Income", 100m), ("Spends", 100m));
    }
}
