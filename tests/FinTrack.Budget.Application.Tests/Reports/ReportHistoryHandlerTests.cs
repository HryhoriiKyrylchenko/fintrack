using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Application.Tests.Reports;

/// <summary>
/// <c>GetNetWorthHistory</c> and <c>GetBucketHistory</c> through the real command handlers (plan 2 step 23): scenario rows 12 and 14
/// with figures written by hand, on the history of <see cref="GetMonthlyReportHandlerTests.BuildScenario"/>, then the rules of the
/// range, the rates and the movements. Today is 8 December 2026 (M) in Warsaw, the reporting currency PLN.
/// </summary>
public class ReportHistoryHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly YearMonth M = new(2026, 12);
    private static readonly YearMonth M1 = new(2026, 11);
    private static readonly YearMonth M2 = new(2026, 10);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static Money Eur(decimal amount) => Money.From(amount, Currency.Eur);

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    private static T Value<T>(Result<T> result)
    {
        result.IsSuccess.ShouldBeTrue(string.Join(", ", result.Errors.Select(error => error.Message)));
        return result.Value;
    }

    // EUR to PLN at M-2's, M-1's and M's point days (31 October is a Saturday: its rate is Friday's).
    private static FakeFxRateProvider ScenarioRates() => new FakeFxRateProvider()
        .WithRatesOn(Day(2026, 10, 31), Day(2026, 10, 30), (Currency.Eur, 1m), (Currency.Pln, 4.25m))
        .WithRatesOn(Day(2026, 11, 30), Day(2026, 11, 30), (Currency.Eur, 1m), (Currency.Pln, 4.2m))
        .WithRatesOn(Today, Today, (Currency.Eur, 1m), (Currency.Pln, 4.5m));

    [Fact]
    public async Task Row12_NetWorthOverTime()
    {
        var rates = ScenarioRates();

        var history = Value(await GetMonthlyReportHandlerTests.BuildScenario().Budget.NetWorthAsync(M2, M, rates));

        history.KnownOn.ShouldBe(Today);
        history.ReportingCurrency.ShouldBe(Currency.Pln);
        history.Currencies.ShouldBe([Currency.Pln, Currency.Eur]);
        history.FirstEntryMonth.ShouldBe(M2);
        history.Points.Select(point => (point.Month, point.Day)).ShouldBe([(M2, Day(2026, 10, 31)), (M1, Day(2026, 11, 30)), (M, Today)]);
        history.Points.Select(point => point.Currencies[0].Amount).ShouldBe([Pln(14_300m), Pln(13_100m), Pln(13_580m)]);
        history.Points.Select(point => point.Currencies[1].Amount).ShouldBe([Eur(500m), Eur(500m), Eur(505m)]);
        history.Points.Select(point => point.Currencies[0].Conversion).ShouldAllBe(conversion => conversion == null);
        history.Points.Select(point => point.Currencies[1].Conversion).ShouldBe(
        [
            new ConversionDto(Pln(2_125m), 4.25m, Day(2026, 10, 30)),
            new ConversionDto(Pln(2_100m), 4.2m, Day(2026, 11, 30)),
            new ConversionDto(Pln(2_272.50m), 4.5m, Today),
        ]);
        history.Points.Select(point => point.Reporting).ShouldBe(
        [
            new ConvertedTotalDto(Pln(16_425m), Day(2026, 10, 30), null),
            new ConvertedTotalDto(Pln(15_200m), Day(2026, 11, 30), null),
            new ConvertedTotalDto(Pln(15_852.50m), Today, null),
        ]);

        // One call for every day that needs a rate, today for the current month, and never the current rate.
        var call = rates.RatesOnCalls.ShouldHaveSingleItem();
        call.Dates.ShouldBe([Day(2026, 10, 31), Day(2026, 11, 30), Today]);
        call.Currencies.ShouldBe([Currency.Pln, Currency.Eur], ignoreOrder: true);
        rates.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task AGap_IsPerPoint_WithItsReason_AndTheCurrencyAmountsStay()
    {
        var rates = ScenarioRates().WithGapOn(Day(2026, 11, 30));

        var history = Value(await GetMonthlyReportHandlerTests.BuildScenario().Budget.NetWorthAsync(M2, M, rates));

        var gap = history.Points[1];
        gap.Reporting.ShouldBe(new ConvertedTotalDto(null, null, "fx.rate_unavailable"));
        gap.Currencies.Select(currency => currency.Amount).ShouldBe([Pln(13_100m), Eur(500m)]);
        gap.Currencies.ShouldAllBe(currency => currency.Conversion == null);
        history.Points[0].Reporting.Amount.ShouldBe(Pln(16_425m));
        history.Points[2].Reporting.Amount.ShouldBe(Pln(15_852.50m));
    }

    [Fact]
    public async Task APointWithoutForeignMoney_NeedsNoRate_AndListsEveryCurrencyWithZero()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Opening(budget.Bucket("Euro", Currency.Eur), 100m, Day(2026, 12, 2));
        var rates = new FakeFxRateProvider().WithRatesOn(Today, Today, (Currency.Eur, 1m), (Currency.Pln, 4.5m));

        var history = Value(await budget.NetWorthAsync(M1, M, rates));

        // The reporting currency has no money at any point: it is not listed.
        history.Currencies.ShouldBe([Currency.Eur]);
        history.Points[0].Currencies.ShouldHaveSingleItem().ShouldBe(new NetWorthAmountDto(Eur(0m), null));
        history.Points[0].Reporting.ShouldBe(new ConvertedTotalDto(Pln(0m), null, null));
        history.Points[1].Reporting.ShouldBe(new ConvertedTotalDto(Pln(450m), Today, null));
        rates.RatesOnCalls.ShouldHaveSingleItem().Dates.ShouldBe([Today]);
    }

    [Fact]
    public async Task WithoutForeignMoney_NoRateIsAsked()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Opening(budget.Bucket("Main", Currency.Pln), 250m, Day(2026, 11, 2));
        var rates = new FakeFxRateProvider();

        var history = Value(await budget.NetWorthAsync(M2, M, rates));

        history.Points.Select(point => point.Reporting.Amount).ShouldBe([Pln(0m), Pln(250m), Pln(250m)]);
        history.FirstEntryMonth.ShouldBe(M1);
        rates.RatesOnCalls.ShouldBeEmpty();
        rates.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheFirstEntryMonth_IsOfTheWholeJournal_EffectiveEntriesThatMoveMoneyOnly()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var main = budget.Bucket("Main", Currency.Pln);
        budget.Plan(main, 100m, new YearMonth(2026, 1), Day(2026, 1, 5));
        (Value(await budget.NetWorthAsync())).FirstEntryMonth.ShouldBeNull();

        var reversed = budget.Deposit(main, 10m, Day(2026, 3, 1));
        budget.Reverse(reversed, Today);
        budget.Deposit(main, 10m, Day(2026, 5, 1));

        // The range starts after the first entry: the answer is still May.
        Value(await budget.NetWorthAsync(M, M)).FirstEntryMonth.ShouldBe(new YearMonth(2026, 5));
    }

    [Fact]
    public async Task TheDefaultRange_IsTwelveMonthsThroughTheCurrentOne()
    {
        var history = Value(await new ReportBudget(Now).WithSettings(Currency.Pln).NetWorthAsync());

        history.Points.Count.ShouldBe(12);
        history.Points[0].Month.ShouldBe(new YearMonth(2026, 1));
        history.Points[^1].Month.ShouldBe(M);
        history.Points[^1].Day.ShouldBe(Today);
        history.Currencies.ShouldBeEmpty();
    }

    [Fact]
    public async Task FromAloneRunsThroughTheCurrentMonth_AndToAloneStartsElevenMonthsEarlier()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);

        Value(await budget.NetWorthAsync(from: M2)).Points.Select(point => point.Month).ShouldBe([M2, M1, M]);
        var to = Value(await budget.NetWorthAsync(to: M1)).Points;
        (to[0].Month, to[^1].Month, to.Count).ShouldBe((new YearMonth(2025, 12), M1, 12));
        Value(await budget.NetWorthAsync(M1, M1)).Points.ShouldHaveSingleItem().Day.ShouldBe(Day(2026, 11, 30));
    }

    [Fact]
    public async Task EveryRangeReport_CarriesTheRangeAsResolved()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var bucket = budget.Bucket("Main", Currency.Pln);
        var elevenBefore = new YearMonth(2026, 1);

        var worth = Value(await budget.NetWorthAsync());
        (worth.From, worth.To).ShouldBe((elevenBefore, M));
        var history = Value(await budget.BucketHistoryAsync(bucket));
        (history.From, history.To).ShouldBe((elevenBefore, M));
        var asked = Value(await budget.BucketHistoryAsync(bucket, M2, M1));
        (asked.From, asked.To).ShouldBe((M2, M1));

        // Without a plan there are no points to read the range from.
        var empty = Value(await budget.PlanVersusActualAsync(to: M1));
        empty.Buckets.ShouldBeEmpty();
        empty.Currencies.ShouldBeEmpty();
        (empty.From, empty.To).ShouldBe((new YearMonth(2025, 12), M1));
    }

    [Fact]
    public async Task ADefaultStart_IsNeverBeforeTheFirstMonth()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);

        var points = Value(await budget.NetWorthAsync(to: new YearMonth(1, 3))).Points;

        points.Select(point => point.Month).ShouldBe([new YearMonth(1, 1), new YearMonth(1, 2), new YearMonth(1, 3)]);
    }

    [Fact]
    public async Task OneHundredAndTwentyMonths_AreAccepted_AndOneMoreIsNot()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);

        Value(await budget.NetWorthAsync(new YearMonth(2017, 1), M)).Points.Count.ShouldBe(120);
        ShouldBeRefused(await budget.NetWorthAsync(new YearMonth(2016, 12), M), "RangeTooLong");
    }

    [Fact]
    public async Task EveryRangeReport_RefusesTheSameRanges_InTheSameOrder()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var bucket = budget.Bucket("Main", Currency.Pln);
        var next = new YearMonth(2027, 1);
        Func<YearMonth?, YearMonth?, Task<IResultBase>>[] reports =
        [
            async (from, to) => await budget.NetWorthAsync(from, to),
            async (from, to) => await budget.BucketHistoryAsync(bucket, from, to),
            async (from, to) => await budget.PlanVersusActualAsync(from, to),
        ];

        foreach (var report in reports)
        {
            (await report(null, next)).ShouldFailWith(BudgetErrorCodes.ReportMonthInFuture, ErrorKind.BusinessRule);

            // A future month comes before the order of the two.
            (await report(next, M1)).ShouldFailWith(BudgetErrorCodes.ReportMonthInFuture, ErrorKind.BusinessRule);
            (await report(next, null)).ShouldFailWith(BudgetErrorCodes.ReportMonthInFuture, ErrorKind.BusinessRule);
            ShouldBeRefused(await report(M, M1), "MonthOrder");
            ShouldBeRefused(await report(new YearMonth(1, 1), null), "RangeTooLong");
            (await report(M, M)).IsSuccess.ShouldBeTrue();
        }
    }

    [Fact]
    public async Task ARefusedRange_IsReportedBeforeAnUnknownBucket()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var unknown = Guid.CreateVersion7();

        ShouldBeRefused(await budget.BucketHistoryAsync(unknown, M, M1), "MonthOrder");
        ShouldBeRefused(await budget.PlanVersusActualAsync(M, M1, unknown), "MonthOrder");
    }

    [Fact]
    public async Task Today_IsInTheOwnersTimeZone_InEveryReport()
    {
        // 23:30 UTC on 31 December is already 1 January in Warsaw.
        var budget = new ReportBudget(new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.Zero)).WithSettings(Currency.Pln);
        var bucket = budget.Bucket("Main", Currency.Pln);
        var expected = (new DateOnly(2027, 1, 1), new YearMonth(2027, 1));

        var worth = Value(await budget.NetWorthAsync());
        var history = Value(await budget.BucketHistoryAsync(bucket));
        var plans = Value(await budget.PlanVersusActualAsync());

        (worth.KnownOn, worth.To).ShouldBe(expected);
        (history.KnownOn, history.To).ShouldBe(expected);
        (plans.KnownOn, plans.To).ShouldBe(expected);
        Value(await budget.AllocationAsync()).KnownOn.ShouldBe(expected.Item1);
    }

    [Fact]
    public async Task BeforeTheFirstRun_EveryReportIsSettingsNotFound()
    {
        var budget = new ReportBudget(Now);

        // Also with a range that would be refused: the settings come first.
        (await budget.NetWorthAsync(M, M1)).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
        (await budget.BucketHistoryAsync(Guid.CreateVersion7(), M, M1)).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
        (await budget.PlanVersusActualAsync(M, M1)).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
        (await budget.AllocationAsync()).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    private static void ShouldBeRefused(IResultBase result, string rule)
    {
        result.ShouldFailWith(ErrorCodes.ValidationFailed, ErrorKind.Validation);
        var parameters = result.Errors.OfType<AppError>().ShouldHaveSingleItem().Parameters;
        parameters["field"].ShouldBe("from");
        parameters["rule"].ShouldBe(rule);
    }

    [Fact]
    public async Task Row14_TheHistoryOfCar()
    {
        var scenario = GetMonthlyReportHandlerTests.BuildScenario();

        var history = Value(await scenario.Budget.BucketHistoryAsync(scenario.Car, M2, M));

        history.BucketId.ShouldBe(scenario.Car);
        history.Currency.ShouldBe(Currency.Pln);
        history.KnownOn.ShouldBe(Today);
        history.Points.Select(point => point.Available).ShouldBe([Pln(2_500m), Pln(2_800m), Pln(2_800m)]);
        history.Points.Select(point => point.NetContributed).ShouldBe([Pln(2_500m), Pln(2_800m), Pln(2_800m)]);
        history.Points.Select(point => point.OpeningBalance).ShouldBe([Pln(2_000m), Pln(0m), Pln(0m)]);
        history.Points.Select(point => point.Deposits).ShouldBe([Pln(500m), Pln(300m), Pln(0m)]);
    }

    [Fact]
    public async Task TheHistoryOfTheLender_ShowsWhatItLentAndGotBack()
    {
        var scenario = GetMonthlyReportHandlerTests.BuildScenario();

        var points = Value(await scenario.Budget.BucketHistoryAsync(scenario.Cushion, M2, M)).Points;

        points.Select(point => point.Spends).ShouldBe([Pln(1_200m), Pln(0m), Pln(0m)]);
        points.Select(point => point.Deposits).ShouldBe([Pln(3_000m), Pln(0m), Pln(0m)]);
        points.Select(point => point.LentOut).ShouldBe([Pln(0m), Pln(1_500m), Pln(500m)]);
        points.Select(point => point.RepaidToBucket).ShouldBe([Pln(0m), Pln(0m), Pln(1_000m)]);
        points.Select(point => point.AdjustmentsDown).ShouldBe([Pln(0m), Pln(0m), Pln(20m)]);
        points.Select(point => point.NetContributed).ShouldBe([Pln(11_800m), Pln(11_800m), Pln(11_780m)]);
        points.Select(point => point.OutstandingPrincipal).ShouldBe([Pln(0m), Pln(1_500m), Pln(1_000m)]);
        points.Select(point => point.Available).ShouldBe([Pln(11_800m), Pln(10_300m), Pln(10_780m)]);
        points.ShouldAllBe(point => point.BorrowedIn == Pln(0m) && point.RepaidFromBucket == Pln(0m));
    }

    [Fact]
    public async Task ABucketThatBorrowsAndLends_HasBothRoles()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var lender = budget.Bucket("Lender", Currency.Pln);
        var borrower = budget.Bucket("Borrower", Currency.Pln);
        budget.Opening(lender, 1_000m, Day(2026, 12, 1));
        var taken = budget.Borrow(lender, 300m, Day(2026, 12, 2), into: borrower);
        var given = budget.Borrow(borrower, 50m, Day(2026, 12, 3));
        budget.Repay(taken, 100m, Day(2026, 12, 4), from: borrower);
        budget.Repay(given, 20m, Day(2026, 12, 5));

        var point = Value(await budget.BucketHistoryAsync(borrower, M, M)).Points.ShouldHaveSingleItem();
        var other = Value(await budget.BucketHistoryAsync(lender, M, M)).Points.ShouldHaveSingleItem();

        (point.BorrowedIn, point.RepaidFromBucket, point.LentOut, point.RepaidToBucket).ShouldBe((Pln(300m), Pln(100m), Pln(50m), Pln(20m)));
        (point.NetContributed, point.OutstandingPrincipal, point.Available).ShouldBe((Pln(200m), Pln(30m), Pln(170m)));
        (other.LentOut, other.RepaidToBucket, other.BorrowedIn, other.RepaidFromBucket).ShouldBe((Pln(300m), Pln(100m), Pln(0m), Pln(0m)));
        other.Available.ShouldBe(Pln(800m));
    }

    [Fact]
    public async Task TransfersAndAdjustments_AreTheBucketsOwnSide_InItsOwnCurrency()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var main = budget.Bucket("Main", Currency.Pln);
        var euro = budget.Bucket("Euro", Currency.Eur);
        budget.Opening(main, 1_000m, Day(2026, 12, 1));
        budget.Transfer(main, euro, 430m, Day(2026, 12, 2), received: 100m, fee: 5m);
        budget.Adjust(euro, 3m, Contracts.V1.Journal.AdjustmentDirection.Increase, Day(2026, 12, 3));

        var sent = Value(await budget.BucketHistoryAsync(main, M, M)).Points[0];
        var received = Value(await budget.BucketHistoryAsync(euro, M, M)).Points[0];

        (sent.TransfersOut, sent.TransfersIn).ShouldBe((Pln(430m), Pln(0m)));
        (received.TransfersIn, received.TransfersOut, received.AdjustmentsUp, received.Available).ShouldBe((Eur(100m), Eur(0m), Eur(3m), Eur(103m)));
    }

    [Fact]
    public async Task ArchivedInvestmentAndUnallocatedBuckets_HaveHistoriesToo()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var old = budget.Bucket("Old", Currency.Pln);
        budget.Opening(old, 200m, Day(2026, 10, 1));
        budget.Spend(old, 200m, Day(2026, 11, 15));
        budget.Archive(old);
        var coins = budget.Bucket("Coins", Currency.Usd, BucketKind.Investment);
        budget.Adjust(coins, 40m, Contracts.V1.Journal.AdjustmentDirection.Decrease, Day(2026, 11, 3));
        budget.AdjustUnallocated(Currency.Eur, 5m, Contracts.V1.Journal.AdjustmentDirection.Increase, Day(2026, 12, 3));
        var unallocated = budget.Budget.Buckets.Single(bucket => bucket.Name is null).Id;

        Value(await budget.BucketHistoryAsync(old, M2, M)).Points.Select(point => point.Available).ShouldBe([Pln(200m), Pln(0m), Pln(0m)]);
        var invested = Value(await budget.BucketHistoryAsync(coins, M1, M1)).Points[0];
        (invested.Available, invested.NetContributed).ShouldBe((Money.From(-40m, Currency.Usd), Money.From(-40m, Currency.Usd)));
        Value(await budget.BucketHistoryAsync(unallocated, M1, M)).Points.Select(point => point.AdjustmentsUp).ShouldBe([Eur(0m), Eur(5m)]);
    }

    [Fact]
    public async Task AReversalDatedInALaterMonth_LeavesTheEntryOutOfItsOwnMonth()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var main = budget.Bucket("Main", Currency.Pln);
        budget.Opening(main, 100m, Day(2026, 10, 1));
        var deposit = budget.Deposit(main, 1_000m, Day(2026, 10, 10));
        budget.Reverse(deposit, Today);

        var points = Value(await budget.BucketHistoryAsync(main, M2, M)).Points;

        points.Select(point => point.Deposits).ShouldBe([Pln(0m), Pln(0m), Pln(0m)]);
        points.Select(point => point.Available).ShouldBe([Pln(100m), Pln(100m), Pln(100m)]);
        Value(await budget.NetWorthAsync(M2, M2)).Points[0].Currencies[0].Amount.ShouldBe(Pln(100m));
    }

    [Fact]
    public async Task AnUnknownBucket_IsNotFound()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);

        (await budget.BucketHistoryAsync(Guid.CreateVersion7())).ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
    }
}
