using System.Globalization;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>
/// Plan versus actual as a CSV file (plan 2 step 24, C18): every series, whichever the page shows. First each currency's total (no bucket
/// name), then each bucket, per month one row for what was planned and one for what was contributed; last an "As known on" row. Columns:
/// Month, Currency, Item, Bucket, Day (only in the last row), Amount, Amount currency.
/// </summary>
public static class PlanVersusActualCsv
{
    /// <summary>The file name: <c>fintrack-plan-versus-actual-yyyy-MM-yyyy-MM.csv</c>.</summary>
    public static string FileName(PlanVersusActualView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return $"fintrack-plan-versus-actual-{CsvWriter.Month(view.Report.From)}-{CsvWriter.Month(view.Report.To)}.csv";
    }

    /// <summary>The rows, the header first, as text fields (not yet quoted).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Rows(PlanVersusActualView view, IStringLocalizer<SharedResource> localizer, CsvWriter writer)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(writer);

        string Text(string key) => localizer[key];

        var rows = new List<IReadOnlyList<string>>
        {
            new[]
            {
                Text("Reports.Csv.Column.Month"), Text("Reports.Csv.Column.Currency"), Text("Reports.Csv.Column.Item"), Text("Reports.Csv.Column.Bucket"),
                Text("Reports.Csv.Column.Day"), Text("Reports.Csv.Column.Amount"), Text("Reports.Csv.Column.AmountCurrency"),
            },
        };

        void Add(string currency, string bucket, string plannedKey, string contributedKey, IReadOnlyList<PlanVersusActualPointDto> points)
        {
            foreach (var point in points)
            {
                var month = CsvWriter.Month(point.Month);
                rows.Add([month, currency, Text(plannedKey), bucket, string.Empty, writer.Amount(point.Accrued), point.Accrued.Currency.Code]);
                rows.Add([month, currency, Text(contributedKey), bucket, string.Empty, writer.Amount(point.Contributed), point.Contributed.Currency.Code]);
            }
        }

        foreach (var total in view.Report.Currencies)
        {
            Add(total.Currency.Code, string.Empty, "Reports.Csv.Item.TotalPlanned", "Reports.Csv.Item.TotalContributed", total.Points);
        }

        foreach (var bucket in view.Report.Buckets)
        {
            Add(bucket.Currency.Code, bucket.BucketName, "Reports.Plans.Planned", "Reports.Plans.Contributed", bucket.Points);
        }

        // Only this row has a day: the figures are whole months'.
        rows.Add([string.Empty, string.Empty, Text("Reports.Csv.Item.KnownOn"), string.Empty, CsvWriter.Day(view.Report.KnownOn), string.Empty, string.Empty]);
        return rows;
    }

    /// <summary>The whole file (UTF-8 with a BOM) as a <c>data:</c> address for the download link, in the owner's locale <paramref name="culture"/>.</summary>
    public static string DataUrl(PlanVersusActualView view, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var writer = new CsvWriter(culture);
        return CsvWriter.DataUrl(CsvWriter.Utf8WithBom(writer.Text(Rows(view, localizer, writer))));
    }
}
