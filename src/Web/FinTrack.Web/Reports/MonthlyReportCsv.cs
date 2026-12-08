using System.Globalization;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>
/// The monthly report as a CSV file (plan 2 step 9, C18): one row per figure of the Api's report under one header row, every figure taken
/// as the Api gives it (nothing added, subtracted or converted here). Columns: Month, Currency (the section), Item, Bucket, Day, Amount,
/// Amount currency, Rate date, Note.
/// </summary>
/// <remarks>
/// Per currency section, in the Api's order: the net worth at the start (Day: the start day), at the end (Day: the end day) and the
/// change; the twelve lines; the start and end conversions when the Api gives them (in the reporting currency, with their rate dates);
/// then four rows per plan (accrued, contributed, waived, shortfall carried over) with the bucket's name and the pause in Note. Then the
/// three rows of the converted summary with an empty Currency (a point without an amount: Amount empty, the reason in Note); last an
/// "As known on" row whose Day is the day the report was made.
/// </remarks>
public static class MonthlyReportCsv
{
    /// <summary>The file name: <c>fintrack-monthly-yyyy-MM.csv</c>.</summary>
    public static string FileName(MonthlyReportDto report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return $"fintrack-monthly-{CsvWriter.Month(report.Month)}.csv";
    }

    /// <summary>The rows, the header first, as text fields (not yet quoted).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Rows(MonthlyReportDto report, IStringLocalizer<SharedResource> localizer, CsvWriter writer)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(writer);

        var month = CsvWriter.Month(report.Month);
        var startDay = CsvWriter.Day(report.StartDay);
        var endDay = CsvWriter.Day(report.EndDay);
        string Text(string key) => localizer[key];

        string[] Row(string currency, string itemKey, string bucket, string day, Money? amount, string amountCurrency, string rateDate, string note) =>
            [month, currency, Text(itemKey), bucket, day, amount is null ? string.Empty : writer.Amount(amount), amountCurrency, rateDate, note];

        string[] Figure(Currency currency, string itemKey, string day, Money amount) =>
            Row(currency.Code, itemKey, string.Empty, day, amount, amount.Currency.Code, string.Empty, string.Empty);

        string[] Conversion(Currency currency, string itemKey, string day, ConversionDto conversion) =>
            Row(currency.Code, itemKey, string.Empty, day, conversion.Amount, conversion.Amount.Currency.Code, CsvWriter.Day(conversion.RateDate), string.Empty);

        var rows = new List<IReadOnlyList<string>>
        {
            new[]
            {
                Text("Reports.Csv.Column.Month"), Text("Reports.Csv.Column.Currency"), Text("Reports.Csv.Column.Item"), Text("Reports.Csv.Column.Bucket"),
                Text("Reports.Csv.Column.Day"), Text("Reports.Csv.Column.Amount"), Text("Reports.Csv.Column.AmountCurrency"), Text("Reports.Csv.Column.RateDate"),
                Text("Reports.Csv.Column.Note"),
            },
        };

        foreach (var section in report.Currencies)
        {
            var currency = section.Currency;
            rows.Add(Figure(currency, "Reports.Csv.Item.NetWorthStart", startDay, section.NetWorthStart));
            rows.Add(Figure(currency, "Reports.Csv.Item.NetWorthEnd", endDay, section.NetWorthEnd));
            rows.Add(Figure(currency, "Reports.Csv.Item.NetWorthChange", string.Empty, section.NetWorthChange));
            rows.Add(Figure(currency, "Reports.Csv.Item.Income", string.Empty, section.Income));
            rows.Add(Figure(currency, "Reports.Csv.Item.OpeningBalances", string.Empty, section.OpeningBalances));
            rows.Add(Figure(currency, "Reports.Csv.Item.Spends", string.Empty, section.Spends));
            rows.Add(Figure(currency, "Reports.Csv.Item.TransfersIn", string.Empty, section.TransfersIn));
            rows.Add(Figure(currency, "Reports.Csv.Item.TransfersOut", string.Empty, section.TransfersOut));
            rows.Add(Figure(currency, "Reports.Csv.Item.AdjustmentsUp", string.Empty, section.AdjustmentsUp));
            rows.Add(Figure(currency, "Reports.Csv.Item.AdjustmentsDown", string.Empty, section.AdjustmentsDown));
            rows.Add(Figure(currency, "Reports.Csv.Item.LoansOpened", string.Empty, section.LoansOpened));
            rows.Add(Figure(currency, "Reports.Csv.Item.LoansOpenedToOutside", string.Empty, section.LoansOpenedToOutside));
            rows.Add(Figure(currency, "Reports.Csv.Item.LoansRepaid", string.Empty, section.LoansRepaid));
            rows.Add(Figure(currency, "Reports.Csv.Item.LoansRepaidFromOutside", string.Empty, section.LoansRepaidFromOutside));
            rows.Add(Figure(currency, "Reports.Csv.Item.Waived", string.Empty, section.Waived));

            if (section.StartConversion is { } start)
            {
                rows.Add(Conversion(currency, "Reports.Csv.Item.NetWorthStartConverted", startDay, start));
            }

            if (section.EndConversion is { } end)
            {
                rows.Add(Conversion(currency, "Reports.Csv.Item.NetWorthEndConverted", endDay, end));
            }

            foreach (var plan in section.Plans)
            {
                var pause = MonthlyPlanRow.PauseLabelKeyOf(plan.Paused) is { } key ? Text(key) : string.Empty;
                rows.Add(Row(currency.Code, "Reports.Csv.Item.PlanAccrued", plan.BucketName, string.Empty, plan.Accrued, plan.Accrued.Currency.Code, string.Empty, pause));
                rows.Add(Row(currency.Code, "Reports.Csv.Item.PlanContributed", plan.BucketName, string.Empty, plan.Contributed, plan.Contributed.Currency.Code, string.Empty, pause));
                rows.Add(Row(currency.Code, "Reports.Csv.Item.PlanWaived", plan.BucketName, string.Empty, plan.Waived, plan.Waived.Currency.Code, string.Empty, pause));
                rows.Add(Row(currency.Code, "Reports.Csv.Item.PlanShortfallCarried", plan.BucketName, string.Empty, plan.ShortfallCarried, plan.ShortfallCarried.Currency.Code, string.Empty, pause));
            }
        }

        var reporting = report.ReportingCurrency.Code;
        rows.Add(Summary(report.Reporting.Start, "Reports.Csv.Item.TotalStart", startDay));
        rows.Add(Summary(report.Reporting.End, "Reports.Csv.Item.TotalEnd", endDay));
        rows.Add(report.Reporting.Change is { } change
            ? Row(string.Empty, "Reports.Csv.Item.TotalChange", string.Empty, string.Empty, change, change.Currency.Code, string.Empty, string.Empty)
            : Row(string.Empty, "Reports.Csv.Item.TotalChange", string.Empty, string.Empty, null, reporting, string.Empty, Text("Reports.Csv.Note.ChangeUnavailable")));
        rows.Add(Row(string.Empty, "Reports.Csv.Item.KnownOn", string.Empty, CsvWriter.Day(report.KnownOn), null, string.Empty, string.Empty, string.Empty));
        return rows;

        string[] Summary(ConvertedTotalDto point, string itemKey, string day)
        {
            if (point.Amount is { } amount)
            {
                return point.RateDate is { } rateDate
                    ? Row(string.Empty, itemKey, string.Empty, day, amount, amount.Currency.Code, CsvWriter.Day(rateDate), string.Empty)
                    : Row(string.Empty, itemKey, string.Empty, day, amount, amount.Currency.Code, string.Empty, Text("Reports.Monthly.NoConversion"));
            }

            var reason = point.UnavailableReason ?? MonthlyReportView.RateUnavailable;
            var note = reason == MonthlyReportView.RateUnavailable ? Text("Reports.Csv.Note.RateUnavailable") : SharedResource.ErrorText(localizer, reason);
            return Row(string.Empty, itemKey, string.Empty, day, null, reporting, string.Empty, note);
        }
    }

    /// <summary>The whole file (UTF-8 with a BOM) as a <c>data:</c> address for the download link, in the owner's locale <paramref name="culture"/>.</summary>
    public static string DataUrl(MonthlyReportDto report, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var writer = new CsvWriter(culture);
        return CsvWriter.DataUrl(CsvWriter.Utf8WithBom(writer.Text(Rows(report, localizer, writer))));
    }
}
