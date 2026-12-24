using System.Globalization;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>
/// One bucket's history as a CSV file (plan 2 step 24, C18): the months of the table, one row per figure; last an "As known on" row.
/// Columns: Month, Currency, Item, Bucket, Day, Amount, Amount currency.
/// </summary>
public static class BucketHistoryCsv
{
    /// <summary>The file name: <c>fintrack-bucket-history-yyyy-MM-yyyy-MM.csv</c>.</summary>
    /// <exception cref="InvalidOperationException">The report has no month to show.</exception>
    public static string FileName(BucketHistoryView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.IsEmpty
            ? throw new InvalidOperationException("A report without months has no file.")
            : $"fintrack-bucket-history-{CsvWriter.Month(view.Points[0].Month)}-{CsvWriter.Month(view.Points[^1].Month)}.csv";
    }

    /// <summary>The rows, the header first, as text fields (not yet quoted).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Rows(BucketHistoryView view, string bucketName, IStringLocalizer<SharedResource> localizer, CsvWriter writer)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(writer);

        string Text(string key) => localizer[key];

        var currency = view.Report.Currency.Code;
        var rows = new List<IReadOnlyList<string>>
        {
            new[]
            {
                Text("Reports.Csv.Column.Month"), Text("Reports.Csv.Column.Currency"), Text("Reports.Csv.Column.Item"), Text("Reports.Csv.Column.Bucket"),
                Text("Reports.Csv.Column.Day"), Text("Reports.Csv.Column.Amount"), Text("Reports.Csv.Column.AmountCurrency"),
            },
        };

        foreach (var point in view.Points)
        {
            foreach (var column in view.ColumnGroups.SelectMany(group => group.Columns))
            {
                var amount = column.Of(point);
                rows.Add([CsvWriter.Month(point.Month), currency, Text(column.LabelKey), bucketName, CsvWriter.Day(point.Day), writer.Amount(amount), amount.Currency.Code]);
            }
        }

        rows.Add([string.Empty, string.Empty, Text("Reports.Csv.Item.KnownOn"), string.Empty, CsvWriter.Day(view.Report.KnownOn), string.Empty, string.Empty]);
        return rows;
    }

    /// <summary>The whole file (UTF-8 with a BOM) as a <c>data:</c> address for the download link, in the owner's locale <paramref name="culture"/>.</summary>
    public static string DataUrl(BucketHistoryView view, string bucketName, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var writer = new CsvWriter(culture);
        return CsvWriter.DataUrl(CsvWriter.Utf8WithBom(writer.Text(Rows(view, bucketName, localizer, writer))));
    }
}
