using CsCheck;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Application.Tests.Reports;

/// <summary>
/// The properties of plan 2 step 23, on the random histories of <see cref="MonthlyReportPropertyTests"/>: (1) both identities of every
/// bucket history; (2) the bucket histories of one currency sum to the net worth at each point; (3) the net worth history's points equal
/// the monthly report's start and end figures, converted ones included, with gaps; (4) the plan-versus-actual currency totals equal the
/// sum of the bucket series.
/// </summary>
public class ReportHistoryPropertyTests
{
    // The histories reach 120 days back from 8 December 2026 (August), so July is before every entry.
    private static readonly YearMonth First = new(2026, 7);
    private static readonly YearMonth Current = new(2026, 12);

    private static readonly Gen<(int Bucket, long Units, int MonthsBack, int DaysBack, long Paid)> PlanSpecs =
        Gen.Select(Gen.Int[0, 3], Gen.Long[1, 30_000], Gen.Int[0, 6], Gen.Int[0, 120], Gen.Long[0, 30_000]);

    private static T Value<T>(Task<FluentResults.Result<T>> task)
    {
        var result = task.GetAwaiter().GetResult();
        result.IsSuccess.ShouldBeTrue(string.Join(", ", result.Errors.Select(error => error.Message)));
        return result.Value;
    }

    [Fact]
    public void BucketHistories_HoldBothIdentities_AndSumToTheNetWorth() =>
        MonthlyReportPropertyTests.Histories.Sample(history =>
        {
            var run = new MonthlyReportPropertyTests.Run();
            run.Play(history.Operations);
            var budget = run.Budget;

            var histories = budget.Budget.Buckets.Select(bucket => Value(budget.BucketHistoryAsync(bucket.Id, First, Current))).ToList();
            var worth = Value(budget.NetWorthAsync(First, Current));

            foreach (var bucket in histories)
            {
                var netContributed = Money.Zero(bucket.Currency);
                var available = Money.Zero(bucket.Currency);
                foreach (var point in bucket.Points)
                {
                    var changed = point.OpeningBalance + point.Deposits + point.TransfersIn - point.TransfersOut - point.Spends
                        + point.AdjustmentsUp - point.AdjustmentsDown + point.BorrowedIn - point.RepaidFromBucket;
                    (point.NetContributed - netContributed).ShouldBe(changed, $"net contributed in {point.Month}");
                    (point.Available - available).ShouldBe(changed - point.LentOut + point.RepaidToBucket, $"available in {point.Month}");
                    point.Available.ShouldBe(point.NetContributed - point.OutstandingPrincipal);
                    (netContributed, available) = (point.NetContributed, point.Available);
                }
            }

            foreach (var currency in new[] { Currency.Pln, Currency.Eur })
            {
                var index = worth.Currencies.ToList().IndexOf(currency);
                for (var month = 0; month < worth.Points.Count; month++)
                {
                    var sum = histories.Where(bucket => bucket.Currency == currency).Sum(bucket => bucket.Points[month].Available.Amount);
                    var reported = index < 0 ? 0m : worth.Points[month].Currencies[index].Amount.Amount;
                    reported.ShouldBe(sum, $"net worth in {currency.Code} of {worth.Points[month].Month}");
                }
            }
        });

    [Fact]
    public void TheNetWorthHistory_EqualsTheMonthlyReportsStartAndEnd() =>
        MonthlyReportPropertyTests.Histories.Sample(history =>
        {
            var run = new MonthlyReportPropertyTests.Run();
            run.Play(history.Operations);
            var budget = run.Budget;
            var month = Current.AddMonths(-history.MonthsBack);

            // The previous month end has no rate in half of the cases, so gaps are compared too.
            var rates = new FakeFxRateProvider();
            foreach (var point in new[] { month.Previous(), month })
            {
                var day = point == Current ? new DateOnly(2026, 12, 8) : point.Next().FirstDay.AddDays(-1);
                if (point == month || history.Operations.Length % 2 == 0)
                {
                    rates.WithRatesOn(day, day, (Currency.Eur, 1m), (Currency.Pln, 4.3m));
                }
            }

            var report = Value(budget.ReportAsync(month, rates));
            var worth = Value(budget.NetWorthAsync(month.Previous(), month, rates));
            var (start, end) = (worth.Points[0], worth.Points[1]);

            (start.Day, end.Day).ShouldBe((report.StartDay, report.EndDay));
            start.Reporting.ShouldBe(report.Reporting.Start);
            end.Reporting.ShouldBe(report.Reporting.End);
            report.Currencies.Where(section => section.NetWorthStart.Amount != 0m || section.NetWorthEnd.Amount != 0m).Select(section => section.Currency)
                .ShouldBeSubsetOf(worth.Currencies);

            foreach (var currency in worth.Currencies)
            {
                var index = worth.Currencies.ToList().IndexOf(currency);
                var section = report.Currencies.SingleOrDefault(candidate => candidate.Currency == currency);
                start.Currencies[index].ShouldBe(new NetWorthAmountDto(section?.NetWorthStart ?? Money.Zero(currency), section?.StartConversion));
                end.Currencies[index].ShouldBe(new NetWorthAmountDto(section?.NetWorthEnd ?? Money.Zero(currency), section?.EndConversion));
            }
        });

    [Fact]
    public void PlanVersusActual_CurrencyTotals_AreTheSumOfTheBucketSeries() =>
        Gen.Select(MonthlyReportPropertyTests.Histories, PlanSpecs.Array[1, 6]).Sample((history, plans) =>
        {
            var run = new MonthlyReportPropertyTests.Run();
            run.Play(history.Operations);
            var budget = run.Budget;
            var today = new DateOnly(2026, 12, 8);

            foreach (var spec in plans)
            {
                // The four buckets the run creates; a refused command is noise, as in the histories.
                var bucket = budget.Budget.Buckets[spec.Bucket];
                var id = Guid.CreateVersion7();
                budget.Send(new CreatePlan(id, bucket.Id, Money.From(spec.Units / 100m, bucket.Currency), Current.AddMonths(-spec.MonthsBack), null, today, null, []));
                if (spec.Paid > 0)
                {
                    budget.Send(new AddDeposit(Guid.CreateVersion7(), Money.From(spec.Paid / 100m, bucket.Currency), today.AddDays(-spec.DaysBack), bucket.Id, null, null, [], id));
                }
            }

            var report = Value(budget.PlanVersusActualAsync(First, Current));

            foreach (var currency in new[] { Currency.Pln, Currency.Eur })
            {
                var series = report.Buckets.Where(bucket => bucket.Currency == currency).ToList();
                var total = report.Currencies.SingleOrDefault(candidate => candidate.Currency == currency);
                (total is null).ShouldBe(series.Count == 0);
                for (var month = 0; total is not null && month < total.Points.Count; month++)
                {
                    total.Points[month].Accrued.Amount.ShouldBe(series.Sum(bucket => bucket.Points[month].Accrued.Amount));
                    total.Points[month].Contributed.Amount.ShouldBe(series.Sum(bucket => bucket.Points[month].Contributed.Amount));
                }
            }
        });
}
