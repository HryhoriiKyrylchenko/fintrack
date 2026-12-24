using System.Globalization;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Reports;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;

namespace FinTrack.Web.Tests.Reports;

/// <summary>The monthly report call always names its month (plan 2 step 9) and reads the Api's report as the Api writes it.</summary>
public class ReportsClientTests
{
    // The Api's pinned shape (JsonResponseTests.MonthlyReport_HasTheV1Shape), with invented figures.
    private const string Eur0 = "{\"amount\":\"0.00\",\"currency\":\"EUR\"}";
    private const string Eur2 = "{\"amount\":\"2.00\",\"currency\":\"EUR\"}";

    private const string Answer =
        "{\"month\":\"2026-01\",\"startDay\":\"2025-12-31\",\"endDay\":\"2026-01-15\",\"knownOn\":\"2026-01-15\",\"reportingCurrency\":\"PLN\","
        + "\"currencies\":[{\"currency\":\"EUR\",\"netWorthStart\":" + Eur2 + ",\"netWorthEnd\":" + Eur2 + ",\"netWorthChange\":" + Eur0
        + ",\"income\":" + Eur0 + ",\"openingBalances\":" + Eur0 + ",\"spends\":" + Eur0 + ",\"transfersIn\":" + Eur0 + ",\"transfersOut\":" + Eur0
        + ",\"adjustmentsUp\":" + Eur0 + ",\"adjustmentsDown\":" + Eur0 + ",\"loansOpened\":" + Eur0 + ",\"loansOpenedToOutside\":" + Eur0
        + ",\"loansRepaid\":" + Eur0 + ",\"loansRepaidFromOutside\":" + Eur0 + ",\"waived\":" + Eur0
        + ",\"startConversion\":{\"amount\":{\"amount\":\"8.55\",\"currency\":\"PLN\"},\"rate\":\"4.2735\",\"rateDate\":\"2025-12-31\"},\"endConversion\":null,"
        + "\"plans\":[{\"planId\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b\",\"bucketId\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2c\",\"bucketName\":\"Holiday\","
        + "\"accrued\":" + Eur0 + ",\"contributed\":" + Eur0 + ",\"waived\":" + Eur0 + ",\"shortfallCarried\":{\"amount\":\"100.00\",\"currency\":\"EUR\"},\"paused\":\"Skip\"}]}],"
        + "\"reporting\":{\"start\":{\"amount\":{\"amount\":\"8.55\",\"currency\":\"PLN\"},\"rateDate\":\"2025-12-31\",\"unavailableReason\":null},"
        + "\"end\":{\"amount\":null,\"rateDate\":null,\"unavailableReason\":\"fx.rate_unavailable\"},\"change\":null}}";

    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetMonthly_AsksForTheMonthExplicitly_WhateverTheCulture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
        try
        {
            var client = new ReportsClient(RecordingApi(sent, Answer));

            var result = await client.GetMonthlyAsync(new YearMonth(2026, 1), Cancellation);

            result.IsSuccess.ShouldBeTrue();
            sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Get, Base + "v1/reports/monthly?month=2026-01", null));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public async Task GetNetWorth_SendsBothMonths_AndReadsAGapAsNoAmount()
    {
        const string History =
            "{\"knownOn\":\"2026-01-15\",\"from\":\"2025-12\",\"to\":\"2026-01\",\"reportingCurrency\":\"PLN\",\"currencies\":[\"EUR\"],"
            + "\"points\":[{\"month\":\"2026-01\",\"day\":\"2026-01-15\",\"currencies\":[{\"amount\":" + Eur2 + ",\"conversion\":null}],"
            + "\"reporting\":{\"amount\":null,\"rateDate\":null,\"unavailableReason\":\"fx.rate_unavailable\"}}],\"firstEntryMonth\":\"2025-12\"}";
        var client = new ReportsClient(RecordingApi(sent, History));

        var report = (await client.GetNetWorthAsync(new YearMonth(2025, 12), new YearMonth(2026, 1), Cancellation)).Value!;

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Get, Base + "v1/reports/net-worth?from=2025-12&to=2026-01", null));
        report.FirstEntryMonth.ShouldBe(new YearMonth(2025, 12));
        report.Points.ShouldHaveSingleItem().Reporting.Amount.ShouldBeNull();
    }

    [Fact]
    public async Task TheOtherReports_AskTheirOwnRoutes()
    {
        var client = new ReportsClient(RecordingApi(sent, "{}"));
        var bucket = Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b");

        await client.GetPlanVersusActualAsync(new YearMonth(2025, 12), new YearMonth(2026, 1), Cancellation);
        await client.GetAllocationAsync(Cancellation);
        await client.GetBucketHistoryAsync(bucket, new YearMonth(2025, 12), new YearMonth(2026, 1), Cancellation);

        sent.Select(call => call.Uri).ShouldBe(
        [
            Base + "v1/reports/plan-versus-actual?from=2025-12&to=2026-01",
            Base + "v1/reports/allocation",
            Base + "v1/reports/buckets/0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b/history?from=2025-12&to=2026-01",
        ]);
    }

    [Fact]
    public async Task GetMonthly_ReadsTheReport_WithItsDays_Sections_PlansAndSummary()
    {
        var client = new ReportsClient(RecordingApi(sent, Answer));

        var report = (await client.GetMonthlyAsync(new YearMonth(2026, 1), Cancellation)).Value!;

        report.Month.ShouldBe(new YearMonth(2026, 1));
        report.StartDay.ShouldBe(new DateOnly(2025, 12, 31));
        report.EndDay.ShouldBe(new DateOnly(2026, 1, 15));
        report.KnownOn.ShouldBe(new DateOnly(2026, 1, 15));
        var section = report.Currencies.ShouldHaveSingleItem();
        section.NetWorthStart.ShouldBe(Money.From(2m, Currency.Eur));
        section.NetWorthStart.Amount.Scale.ShouldBe((byte)2);
        section.StartConversion!.RateDate.ShouldBe(new DateOnly(2025, 12, 31));
        section.EndConversion.ShouldBeNull();
        var plan = section.Plans.ShouldHaveSingleItem();
        plan.BucketName.ShouldBe("Holiday");
        plan.Paused.ShouldBe(PauseMode.Skip);
        plan.ShortfallCarried.ShouldBe(Money.From(100m, Currency.Eur));
        report.Reporting.Start.Amount.ShouldBe(Money.From(8.55m, Currency.Pln));
        report.Reporting.End.Amount.ShouldBeNull();
        report.Reporting.End.UnavailableReason.ShouldBe("fx.rate_unavailable");
        report.Reporting.Change.ShouldBeNull();
    }
}
