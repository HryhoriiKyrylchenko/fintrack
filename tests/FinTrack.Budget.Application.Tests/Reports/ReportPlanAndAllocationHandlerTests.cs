using CsCheck;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Application.Tests.Reports;

/// <summary>
/// <c>GetPlanVersusActual</c> and <c>GetAllocationShares</c> through the real command handlers (plan 2 step 23): scenario rows 13 and
/// 15 with figures written by hand, then the rules around them. Today is 8 December 2026 (M) in Warsaw, the reporting currency PLN.
/// </summary>
public class ReportPlanAndAllocationHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly YearMonth M = new(2026, 12);
    private static readonly YearMonth M1 = new(2026, 11);
    private static readonly YearMonth M2 = new(2026, 10);

    private static readonly Currency[] AllocationCurrencies = [Currency.Pln, Currency.Eur, Currency.Usd, Currency.Jpy];

    // Buckets above zero as (currency, minor units), and a rate to PLN per foreign currency in ten-thousandths. Small amounts and small
    // rates are common, so that totals that round to zero or differ from the sum of the conversions occur.
    private static readonly Gen<((int Currency, long Units)[] Buckets, long[] Rates)> Allocations = Gen.Select(
        Gen.Select(Gen.Int[0, 3], Gen.OneOf(Gen.Long[1, 5], Gen.Long[1, 5_000_000])).Array[1, 8],
        Gen.OneOf(Gen.Long[1, 500], Gen.Long[1, 100_000]).Array[3]);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static Money Eur(decimal amount) => Money.From(amount, Currency.Eur);

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    private static T Value<T>(Result<T> result)
    {
        result.IsSuccess.ShouldBeTrue(string.Join(", ", result.Errors.Select(error => error.Message)));
        return result.Value;
    }

    private static void ShouldBe(IReadOnlyList<PlanVersusActualPointDto> points, params (decimal Accrued, decimal Contributed)[] expected) =>
        points.Select(point => (point.Accrued.Amount, point.Contributed.Amount)).ShouldBe(expected);

    [Fact]
    public async Task Row13_PlanVersusActualOfCar()
    {
        var scenario = GetMonthlyReportHandlerTests.BuildScenario();

        var report = Value(await scenario.Budget.PlanVersusActualAsync(M2, M, scenario.Car));

        report.KnownOn.ShouldBe(Today);
        var car = report.Buckets.ShouldHaveSingleItem();
        (car.BucketId, car.BucketName, car.Currency).ShouldBe((scenario.Car, "Car", Currency.Pln));
        car.Points.Select(point => point.Month).ShouldBe([M2, M1, M]);
        ShouldBe(car.Points, (500m, 500m), (500m, 300m), (0m, 0m));
        var total = report.Currencies.ShouldHaveSingleItem();
        total.Currency.ShouldBe(Currency.Pln);
        total.Points.ShouldBe(car.Points);
    }

    [Fact]
    public async Task WithoutABucket_EveryCurrencyHasItsOwnTotals()
    {
        var scenario = GetMonthlyReportHandlerTests.BuildScenario();

        var report = Value(await scenario.Budget.PlanVersusActualAsync(M2, M));

        report.Buckets.Select(bucket => bucket.BucketId).ShouldBe([scenario.Car, scenario.Holiday]);
        report.Currencies.Select(currency => currency.Currency).ShouldBe([Currency.Pln, Currency.Eur]);
        ShouldBe(report.Currencies[1].Points, (100m, 0m), (100m, 0m), (0m, 0m));
        report.Currencies[1].Points[0].Accrued.ShouldBe(Eur(100m));
    }

    [Fact]
    public async Task TwoPlansOfOneBucket_AreSummed_AndAPlanWithAPastStartAccruesInPastMonths_UnlinkedMoneyIsLeftOut()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var car = budget.Bucket("Car", Currency.Pln);

        // Both created today with a past start.
        var first = budget.Plan(car, 100m, M2, Today);
        var second = budget.Plan(car, 40m, M1, Today);
        budget.Deposit(car, 70m, Day(2026, 11, 5), first);
        budget.Deposit(car, 10m, Day(2026, 11, 6), second);
        budget.Deposit(car, 999m, Day(2026, 11, 7));

        var series = Value(await budget.PlanVersusActualAsync(M2, M)).Buckets.ShouldHaveSingleItem();

        // The current month's accrual is the whole month's.
        ShouldBe(series.Points, (100m, 0m), (140m, 80m), (140m, 0m));
    }

    [Fact]
    public async Task ASeries_IsListedForAPlanThatCoversAMonth_OrHasAFigure()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var paused = budget.Bucket("Paused", Currency.Pln);
        var ended = budget.Bucket("Ended", Currency.Pln);
        var paidLate = budget.Bucket("PaidLate", Currency.Pln);
        var later = budget.Bucket("Later", Currency.Pln);
        budget.Pause(budget.Plan(paused, 100m, M, Today), M, M, PauseMode.Skip, Today);
        budget.Plan(ended, 100m, new YearMonth(2026, 9), Today, to: M2);
        var settled = budget.Plan(paidLate, 100m, new YearMonth(2026, 9), Today, to: M2);
        budget.Deposit(paidLate, 50m, Day(2026, 12, 2), settled);
        budget.Plan(later, 100m, M, Today);

        var inM = Value(await budget.PlanVersusActualAsync(M, M));

        // Ended with only a carried shortfall: no accrual and no contribution in the month, so not listed. A late payment is a figure.
        inM.Buckets.Select(bucket => bucket.BucketName).ShouldBe(["Paused", "PaidLate", "Later"]);
        ShouldBe(inM.Buckets[0].Points, (0m, 0m));
        ShouldBe(inM.Buckets[1].Points, (0m, 50m));
    }

    [Fact]
    public async Task OverSeveralMonths_APausedPlanInsideTheRangeIsListed_OneBeforeOrAfterItIsNot()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var september = new YearMonth(2026, 9);
        budget.Plan(budget.Bucket("Before", Currency.Pln), 100m, september, Today, to: september);
        budget.Plan(budget.Bucket("After", Currency.Pln), 100m, new YearMonth(2027, 1), Today);

        // The plan's only month is paused: no figure, but the plan covers a month inside the range.
        budget.Pause(budget.Plan(budget.Bucket("Paused", Currency.Pln), 100m, M, Today, to: M), M, M, PauseMode.Skip, Today);

        Value(await budget.PlanVersusActualAsync(M2, M)).Buckets.Select(bucket => bucket.BucketName).ShouldBe(["Paused"]);
    }

    [Fact]
    public async Task TheSeries_AreInTheOrderOfTheBuckets_NotOfTheirPlans()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var first = budget.Bucket("First", Currency.Pln);
        var second = budget.Bucket("Second", Currency.Pln);
        budget.Plan(second, 100m, M, Today);
        budget.Plan(first, 100m, M, Today);

        Value(await budget.PlanVersusActualAsync(M, M)).Buckets.Select(bucket => bucket.BucketId).ShouldBe([first, second]);
    }

    [Fact]
    public async Task ABucketWithoutPlans_GivesEmptyLists_AndAnUnknownOneIsNotFound()
    {
        var scenario = GetMonthlyReportHandlerTests.BuildScenario();

        var report = Value(await scenario.Budget.PlanVersusActualAsync(M2, M, scenario.Cushion));

        report.Buckets.ShouldBeEmpty();
        report.Currencies.ShouldBeEmpty();
        (await scenario.Budget.PlanVersusActualAsync(bucket: Guid.CreateVersion7())).ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
    }

    // Row 15: EUR at 4 PLN.
    private static FakeFxRateProvider CurrentRates() => new FakeFxRateProvider().With(Currency.Eur, Currency.Pln, 4m, Day(2026, 12, 7));

    [Fact]
    public async Task Row15_Allocation()
    {
        var scenario = GetMonthlyReportHandlerTests.BuildScenario();
        var rates = CurrentRates();

        var report = Value(await scenario.Budget.AllocationAsync(rates));

        report.KnownOn.ShouldBe(Today);
        report.ReportingCurrency.ShouldBe(Currency.Pln);
        report.Total.ShouldBe(new ConvertedTotalDto(Pln(15_600m), Day(2026, 12, 7), null));
        report.Buckets.Select(bucket => (bucket.Name, bucket.Available, bucket.Conversion?.Amount, bucket.Share)).ShouldBe(
        [
            ("Cushion", Pln(10_780m), null, 0.691026m),
            ("Car", Pln(2_800m), null, 0.179487m),
            ("Holiday", Eur(500m), Pln(2_000m), 0.128205m),
            (null, Eur(5m), Pln(20m), 0.001282m),
        ]);
        report.Buckets.Single(bucket => bucket.Name is null).SystemRole.ShouldBe(BucketSystemRole.Unallocated);

        // One current rate per currency, never the historical lookup.
        rates.Requests.ShouldBe([(Currency.Eur, Currency.Pln)]);
        rates.RatesOnCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task AMissingRate_LeavesNoTotalNoConversionAndNoShare_ButTheOwnAmounts()
    {
        var scenario = GetMonthlyReportHandlerTests.BuildScenario();

        var report = Value(await scenario.Budget.AllocationAsync());

        report.Total.ShouldBe(new ConvertedTotalDto(null, null, "fx.rate_unavailable"));
        report.Buckets.Count.ShouldBe(4);
        report.Buckets.ShouldAllBe(bucket => bucket.Conversion == null && bucket.Share == null);
        report.Buckets.Select(bucket => bucket.Available).ShouldBe([Pln(10_780m), Pln(2_800m), Eur(500m), Eur(5m)]);
    }

    [Fact]
    public async Task ANegativeAmount_HasNoShare_AndTheTotalSumsWhatIsAboveZero_ArchivedBucketsAreLeftOut()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var main = budget.Bucket("Main", Currency.Pln);
        var coins = budget.Bucket("Coins", Currency.Usd, BucketKind.Investment);
        var empty = budget.Bucket("Empty", Currency.Eur);
        var old = budget.Bucket("Old", Currency.Pln);
        budget.Opening(main, 300m, Day(2026, 12, 1));
        budget.Adjust(coins, 10m, Contracts.V1.Journal.AdjustmentDirection.Decrease, Day(2026, 12, 2));
        budget.Archive(old);

        // EUR has no rate: a zero amount needs none.
        var rates = new FakeFxRateProvider().With(Currency.Usd, Currency.Pln, 4m, Day(2026, 12, 4));

        var report = Value(await budget.AllocationAsync(rates));

        report.Total.ShouldBe(new ConvertedTotalDto(Pln(300m), Day(2026, 12, 4), null));
        report.Buckets.Select(bucket => bucket.BucketId).ShouldBe([main, coins, empty]);
        report.Buckets.Select(bucket => bucket.Share).ShouldBe([1m, null, 0m]);
        report.Buckets[1].Conversion.ShouldBe(new ConversionDto(Pln(-40m), 4m, Day(2026, 12, 4)));
        report.Buckets[2].Conversion.ShouldBeNull();
        report.Buckets[1].Kind.ShouldBe(BucketKind.Investment);
    }

    [Fact]
    public async Task ANegativeAmountThatConvertsToZero_StillHasNoShare()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Opening(budget.Bucket("Main", Currency.Pln), 300m, Day(2026, 12, 1));
        var coins = budget.Bucket("Coins", Currency.Usd, BucketKind.Investment);
        budget.Adjust(coins, 0.01m, Contracts.V1.Journal.AdjustmentDirection.Decrease, Day(2026, 12, 2));
        var rates = new FakeFxRateProvider().With(Currency.Usd, Currency.Pln, 0.25m, Day(2026, 12, 4));

        var share = Value(await budget.AllocationAsync(rates)).Buckets.Single(bucket => bucket.BucketId == coins);

        share.Conversion!.Amount.ShouldBe(Pln(0m));
        share.Share.ShouldBeNull();
    }

    [Fact]
    public async Task AZeroTotal_GivesNoShares()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Bucket("Main", Currency.Pln);
        budget.Adjust(budget.Bucket("Coins", Currency.Pln, BucketKind.Investment), 10m, Contracts.V1.Journal.AdjustmentDirection.Decrease, Day(2026, 12, 2));

        var report = Value(await budget.AllocationAsync());

        report.Total.ShouldBe(new ConvertedTotalDto(Pln(0m), null, null));
        report.Buckets.Count.ShouldBe(2);
        report.Buckets.ShouldAllBe(bucket => bucket.Share == null);
    }

    [Fact]
    public async Task TheRateDate_IsTheOldestUsed_EachBucketIsConvertedByItself_AndEachCurrencysSumOnce()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Opening(budget.Bucket("First", Currency.Eur), 0.10m, Day(2026, 12, 2));
        budget.Opening(budget.Bucket("Second", Currency.Eur), 0.10m, Day(2026, 12, 2));
        budget.Opening(budget.Bucket("Dollars", Currency.Usd), 1m, Day(2026, 12, 2));
        var rates = new FakeFxRateProvider()
            .With(Currency.Eur, Currency.Pln, 4.25m, Day(2026, 12, 7))
            .With(Currency.Usd, Currency.Pln, 4m, Day(2026, 12, 4));

        var report = Value(await budget.AllocationAsync(rates));

        // 0.425 rounds to 0.42 in each bucket (together 0.84); the total converts 0.20 EUR at once, to 0.85.
        report.Total.ShouldBe(new ConvertedTotalDto(Pln(4.85m), Day(2026, 12, 4), null));
        report.Buckets.Where(bucket => bucket.Conversion is not null).Select(bucket => bucket.Conversion!.Amount).ShouldBe([Pln(0.42m), Pln(0.42m), Pln(4m)]);
        rates.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task TheTotal_ConvertsEachCurrencysSumOnce_AsTheOverviewDoes()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Opening(budget.Bucket("Main", Currency.Pln), 100m, Day(2026, 12, 1));
        budget.Opening(budget.Bucket("First", Currency.Eur), 10m, Day(2026, 12, 2));
        budget.Opening(budget.Bucket("Second", Currency.Eur), 10m, Day(2026, 12, 2));
        var rates = new FakeFxRateProvider().With(Currency.Eur, Currency.Pln, 4.2534m, Day(2026, 12, 7));

        var report = Value(await budget.AllocationAsync(rates));
        var overview = Value(await budget.OverviewAsync(rates));

        // By bucket 100 + 42.53 + 42.53 = 185.06; 20 EUR at once are 85.068, so 185.07.
        report.Buckets.Where(bucket => bucket.Conversion is not null).Select(bucket => bucket.Conversion!.Amount).ShouldBe([Pln(42.53m), Pln(42.53m)]);
        report.Total.Amount.ShouldBe(Pln(185.07m));
        report.Total.Amount.ShouldBe(overview.ReportingTotal.Amount);
    }

    [Fact]
    public async Task SharesAreOfTheUnroundedValues_SoATinyMinorUnitDoesNotAddUpToMoreThanOne()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        for (var number = 1; number <= 7; number++)
        {
            budget.Opening(budget.Bucket($"Yen {number}", Currency.Jpy), 1m, Day(2026, 12, 2));
        }

        var rates = new FakeFxRateProvider().With(Currency.Jpy, Currency.Pln, 0.026m, Day(2026, 12, 7));

        var report = Value(await budget.AllocationAsync(rates));

        // Each converts to 0.03, together 0.21, while 7 JPY at once are 0.18.
        report.Total.Amount.ShouldBe(Pln(0.18m));
        report.Buckets.Count.ShouldBe(7);
        report.Buckets.ShouldAllBe(bucket => bucket.Conversion!.Amount == Pln(0.03m) && bucket.Share == 0.142857m);
    }

    [Fact]
    public async Task ATotalThatRoundsToZero_GivesNoShares()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Opening(budget.Bucket("Yen", Currency.Jpy), 1m, Day(2026, 12, 2));
        var rates = new FakeFxRateProvider().With(Currency.Jpy, Currency.Pln, 0.004m, Day(2026, 12, 7));

        var report = Value(await budget.AllocationAsync(rates));

        report.Total.Amount.ShouldBe(Pln(0m));
        report.Buckets.ShouldHaveSingleItem().Share.ShouldBeNull();
    }

    [Fact]
    public void TheTotalIsTheOverviews_AndTheSharesAddUpToOne() =>
        Allocations.Sample((buckets, units) =>
        {
            var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
            var rates = new FakeFxRateProvider();
            for (var index = 1; index < AllocationCurrencies.Length; index++)
            {
                rates.With(AllocationCurrencies[index], Currency.Pln, units[index - 1] / 10_000m, Day(2026, 12, 7));
            }

            foreach (var (number, (index, minorUnits)) in buckets.Index())
            {
                var currency = AllocationCurrencies[index];
                var amount = currency.DecimalPlaces == 0 ? minorUnits : minorUnits / 100m;
                budget.Opening(budget.Bucket($"Bucket {number}", currency), amount, Day(2026, 12, 2));
            }

            var report = Value(budget.AllocationAsync(rates).GetAwaiter().GetResult());
            var overview = Value(budget.OverviewAsync(rates).GetAwaiter().GetResult());

            report.Total.Amount.ShouldBe(overview.ReportingTotal.Amount);
            report.Buckets.Count.ShouldBe(buckets.Length);
            if (report.Total.Amount!.Amount == 0m)
            {
                report.Buckets.ShouldAllBe(bucket => bucket.Share == null);
                return;
            }

            var shares = report.Buckets.Select(bucket => bucket.Share!.Value).ToList();
            shares.ShouldAllBe(share => share >= 0m && share <= 1m);
            Math.Abs(shares.Sum() - 1m).ShouldBeLessThanOrEqualTo(0.0000005m * shares.Count);
        });

    [Fact]
    public async Task ASeries_IsListedForAFigureInOnlySomeMonthsOfTheRange_WhenNoPlanCoversTheRange()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var late = budget.Bucket("Late", Currency.Pln);
        var plan = budget.Plan(late, 100m, new YearMonth(2026, 9), Today, to: M2);
        budget.Deposit(late, 200m, Day(2026, 12, 3), plan);

        var series = Value(await budget.PlanVersusActualAsync(M1, M)).Buckets.ShouldHaveSingleItem();

        ShouldBe(series.Points, (0m, 0m), (0m, 200m));
    }

    [Fact]
    public async Task ASeries_IsListedWhenOneOfTwoPlansCoversTheRange_AndTheOtherEndedBefore()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        var car = budget.Bucket("Car", Currency.Pln);
        budget.Plan(car, 100m, new YearMonth(2026, 9), Today, to: M2);
        budget.Pause(budget.Plan(car, 100m, M, Today, to: M), M, M, PauseMode.Skip, Today);

        var series = Value(await budget.PlanVersusActualAsync(M, M)).Buckets.ShouldHaveSingleItem();

        ShouldBe(series.Points, (0m, 0m));
    }

    [Fact]
    public async Task TheShares_AreInTheOrderOfTheBuckets_NotOfTheirNames()
    {
        var budget = new ReportBudget(Now).WithSettings(Currency.Pln);
        budget.Bucket("Zeta", Currency.Pln);
        budget.Bucket("Alpha", Currency.Pln);

        var report = Value(await budget.AllocationAsync());

        report.Buckets.Where(bucket => bucket.Name is not null).Select(bucket => bucket.Name).ShouldBe(["Zeta", "Alpha"]);
    }
}
