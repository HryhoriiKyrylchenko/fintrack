using System.Globalization;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>
/// The net worth report as a CSV file (plan 2 step 24, C18): the months of the table, each with one row for the converted total (without
/// an amount: the reason in Note) and one per currency with its own amount; last an "As known on" row. Columns: Month, Currency, Item,
/// Day, Amount, Amount currency, Rate date, Note.
/// </summary>
public static class NetWorthCsv
{
    /// <summary>The file name: <c>fintrack-net-worth-yyyy-MM-yyyy-MM.csv</c>, the first and last month of the file.</summary>
    /// <exception cref="InvalidOperationException">The report has no month to show.</exception>
    public static string FileName(NetWorthView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.IsEmpty
            ? throw new InvalidOperationException("A report without months has no file.")
            : $"fintrack-net-worth-{CsvWriter.Month(view.Points[0].Month)}-{CsvWriter.Month(view.Points[^1].Month)}.csv";
    }

    /// <summary>The rows, the header first, as text fields (not yet quoted).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Rows(NetWorthView view, IStringLocalizer<SharedResource> localizer, CsvWriter writer)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(writer);

        string Text(string key) => localizer[key];

        var reporting = view.Report.ReportingCurrency.Code;
        var rows = new List<IReadOnlyList<string>>
        {
            new[]
            {
                Text("Reports.Csv.Column.Month"), Text("Reports.Csv.Column.Currency"), Text("Reports.Csv.Column.Item"), Text("Reports.Csv.Column.Day"),
                Text("Reports.Csv.Column.Amount"), Text("Reports.Csv.Column.AmountCurrency"), Text("Reports.Csv.Column.RateDate"),
                Text("Reports.Csv.Column.Note"),
            },
        };

        foreach (var point in view.Points)
        {
            var month = CsvWriter.Month(point.Month);
            var day = CsvWriter.Day(point.Day);
            var total = point.Reporting;

            var note = string.Empty;
            if (total.Amount is null)
            {
                var reason = total.UnavailableReason ?? MonthlyReportView.RateUnavailable;
                note = reason == MonthlyReportView.RateUnavailable
                    ? Text("Reports.Csv.Note.RateUnavailable")
                    : SharedResource.ErrorText(localizer, reason);
            }
            else if (total.RateDate is null)
            {
                note = Text("Reports.Monthly.NoConversion");
            }

            rows.Add(
            [
                month, string.Empty, Text("Reports.Csv.Item.NetWorthTotal"), day,
                total.Amount is { } amount ? writer.Amount(amount) : string.Empty,
                total.Amount?.Currency.Code ?? reporting,
                total.RateDate is { } rateDate ? CsvWriter.Day(rateDate) : string.Empty,
                note,
            ]);

            foreach (var currency in point.Currencies.Select(currency => currency.Amount))
            {
                rows.Add([month, currency.Currency.Code, Text("Reports.Csv.Item.NetWorth"), day, writer.Amount(currency), currency.Currency.Code, string.Empty, string.Empty]);
            }
        }

        rows.Add([string.Empty, string.Empty, Text("Reports.Csv.Item.KnownOn"), CsvWriter.Day(view.Report.KnownOn), string.Empty, string.Empty, string.Empty, string.Empty]);
        return rows;
    }

    /// <summary>The whole file (UTF-8 with a BOM) as a <c>data:</c> address for the download link, in the owner's locale <paramref name="culture"/>.</summary>
    public static string DataUrl(NetWorthView view, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var writer = new CsvWriter(culture);
        return CsvWriter.DataUrl(CsvWriter.Utf8WithBom(writer.Text(Rows(view, localizer, writer))));
    }
}
