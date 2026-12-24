using System.Globalization;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>
/// The allocation as a CSV file (plan 2 step 24, C18): one row per bucket, the total of the amounts above zero (without one: the reason
/// in Note) and an "As known on" row. Columns: Bucket, Day, Amount, Amount currency, Converted amount, Converted currency, Rate date,
/// Share, Note. The share is the Api's fraction of the total.
/// </summary>
public static class AllocationCsv
{
    /// <summary>The file name: <c>fintrack-allocation-yyyy-MM-dd.csv</c>.</summary>
    public static string FileName(AllocationView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return $"fintrack-allocation-{CsvWriter.Day(view.Report.KnownOn)}.csv";
    }

    /// <summary>The rows, the header first, as text fields (not yet quoted).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Rows(AllocationView view, IStringLocalizer<SharedResource> localizer, CsvWriter writer)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(writer);

        string Text(string key) => localizer[key];

        var day = CsvWriter.Day(view.Report.KnownOn);
        var rows = new List<IReadOnlyList<string>>
        {
            new[]
            {
                Text("Reports.Csv.Column.Bucket"), Text("Reports.Csv.Column.Day"), Text("Reports.Csv.Column.Amount"), Text("Reports.Csv.Column.AmountCurrency"),
                Text("Reports.Csv.Column.Converted"), Text("Reports.Csv.Column.ConvertedCurrency"), Text("Reports.Csv.Column.RateDate"),
                Text("Reports.Csv.Column.Share"), Text("Reports.Csv.Column.Note"),
            },
        };

        foreach (var row in view.Rows(localizer))
        {
            rows.Add(
            [
                row.Name, day, writer.Amount(row.Own), row.Own.Currency.Code,
                row.Converted is { } converted ? writer.Amount(converted) : string.Empty,
                row.Converted?.Currency.Code ?? string.Empty,
                row.RateDate is { } rateDate ? CsvWriter.Day(rateDate) : string.Empty,
                row.Share is { } share ? writer.Number(share) : string.Empty,
                string.Empty,
            ]);
        }

        var total = view.Report.Total;
        var note = string.Empty;
        if (total.Amount is null)
        {
            var reason = total.UnavailableReason ?? MonthlyReportView.RateUnavailable;
            note = reason == MonthlyReportView.RateUnavailable ? Text("Reports.Allocation.NoRate") : SharedResource.ErrorText(localizer, reason);
        }

        rows.Add(
        [
            Text("Reports.Csv.Item.AllocationTotal"), day, string.Empty, string.Empty,
            total.Amount is { } amount ? writer.Amount(amount) : string.Empty,
            view.Report.ReportingCurrency.Code,
            total.RateDate is { } totalDate ? CsvWriter.Day(totalDate) : string.Empty,
            string.Empty,
            note,
        ]);
        rows.Add([Text("Reports.Csv.Item.KnownOn"), day, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty]);
        return rows;
    }

    /// <summary>The whole file (UTF-8 with a BOM) as a <c>data:</c> address for the download link, in the owner's locale <paramref name="culture"/>.</summary>
    public static string DataUrl(AllocationView view, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var writer = new CsvWriter(culture);
        return CsvWriter.DataUrl(CsvWriter.Utf8WithBom(writer.Text(Rows(view, localizer, writer))));
    }
}
