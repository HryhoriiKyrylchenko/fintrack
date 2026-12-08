using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Web.Tests.Reports;

/// <summary>Invented monthly reports for the Reports tests. Every figure is invented; none is computed from another.</summary>
internal static class ReportTestSupport
{
    // Known on 29 November 2026: November 2026 is the current month.
    public static readonly DateOnly KnownOn = new(2026, 11, 29);

    public static readonly YearMonth November = new(2026, 11);
    public static readonly YearMonth October = new(2026, 10);

    public static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    public static Money Eur(decimal amount) => Money.From(amount, Currency.Eur);

    /// <summary>A section whose lines are numbered so each one is told apart from the others (income 1.01, opening balances 2.02, ...).</summary>
    public static MonthlyCurrencySectionDto Section(
        Currency? currency = null,
        decimal start = 1000m,
        decimal end = 1250.50m,
        decimal change = 250.50m,
        ConversionDto? startConversion = null,
        ConversionDto? endConversion = null,
        IReadOnlyList<MonthlyPlanDto>? plans = null)
    {
        var code = currency ?? Currency.Pln;
        Money Of(decimal amount) => Money.From(amount, code);
        return new MonthlyCurrencySectionDto(
            code,
            Of(start),
            Of(end),
            Of(change),
            Of(1.01m),
            Of(2.02m),
            Of(3.03m),
            Of(4.04m),
            Of(5.05m),
            Of(6.06m),
            Of(7.07m),
            Of(8.08m),
            Of(9.09m),
            Of(10.10m),
            Of(11.11m),
            Of(12.12m),
            startConversion,
            endConversion,
            plans ?? []);
    }

    public static MonthlyPlanDto ReportPlan(string bucketName = "Holiday", PauseMode? paused = null, Currency? currency = null)
    {
        var code = currency ?? Currency.Pln;
        return new MonthlyPlanDto(
            Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b"),
            Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2c"),
            bucketName,
            Money.From(500m, code),
            Money.From(300m, code),
            Money.From(50m, code),
            Money.From(150m, code),
            paused);
    }

    public static ConvertedTotalDto Converted(decimal amount, DateOnly? rateDate) => new(Pln(amount), rateDate, null);

    public static ConvertedTotalDto Gap(string reason = "fx.rate_unavailable") => new(null, null, reason);

    public static MonthlyReportDto Report(
        YearMonth? month = null,
        IReadOnlyList<MonthlyCurrencySectionDto>? sections = null,
        ConvertedTotalDto? start = null,
        ConvertedTotalDto? end = null,
        Money? change = null,
        bool noChange = false,
        DateOnly? knownOn = null)
    {
        var reported = month ?? October;
        var today = knownOn ?? KnownOn;
        var endDay = reported == YearMonth.FromDate(today) ? today : reported.Next().FirstDay.AddDays(-1);
        return new MonthlyReportDto(
            reported,
            reported.FirstDay.AddDays(-1),
            endDay,
            today,
            Currency.Pln,
            sections ?? [Section()],
            new MonthlyReportingSummaryDto(
                start ?? Converted(1000m, null),
                end ?? Converted(1250.50m, null),
                noChange ? null : change ?? Pln(250.50m)));
    }
}
