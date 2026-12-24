using System.Globalization;
using System.Text;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Web.Reports;

/// <summary>
/// Writes rows of fields as CSV for a spreadsheet in the owner's locale (plan 2 C18): RFC 4180 records ending in CRLF, UTF-8 with a byte
/// order mark. Amounts are written without grouping and without a currency code (a currency column stands beside each amount), with
/// an ASCII minus and the owner's decimal separator; fields are separated by <c>;</c> when that separator is <c>,</c> (so Excel in
/// <c>pl-PL</c> opens the file as columns), otherwise by <c>,</c>. Days and months are ISO (<c>yyyy-MM-dd</c>, <c>yyyy-MM</c>). A
/// rendering only: nothing is computed here.
/// </summary>
public sealed class CsvWriter
{
    private const string LineEnd = "\r\n";

    private readonly string decimalSeparator;

    /// <summary>A writer for <paramref name="culture"/>, the owner's locale.</summary>
    public CsvWriter(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        decimalSeparator = culture.NumberFormat.CurrencyDecimalSeparator;
        Separator = decimalSeparator == "," ? ';' : ',';
    }

    /// <summary>The character between fields: <c>;</c> when the owner's decimal separator is <c>,</c>, otherwise <c>,</c>.</summary>
    public char Separator { get; }

    /// <summary>
    /// An amount as a field: invariant digits at the currency's precision (<see cref="Currency.DecimalPlaces"/>), an ASCII <c>-</c> when
    /// negative, no grouping, no currency code, the owner's decimal separator.
    /// </summary>
    public string Amount(Money money)
    {
        ArgumentNullException.ThrowIfNull(money);

        var text = money.Amount.ToString("F" + money.Currency.DecimalPlaces.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return decimalSeparator == "." ? text : text.Replace(".", decimalSeparator, StringComparison.Ordinal);
    }

    /// <summary>A number that is not money (a share) as a field: its own digits, with the owner's decimal separator.</summary>
    public string Number(decimal value)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        return decimalSeparator == "." ? text : text.Replace(".", decimalSeparator, StringComparison.Ordinal);
    }

    /// <summary>A day as a field: <c>yyyy-MM-dd</c>.</summary>
    public static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A month as a field: <c>yyyy-MM</c>.</summary>
    public static string Month(YearMonth month) => month.ToString();

    /// <summary>
    /// The field as written: in double quotes, with each quote doubled, only when it holds the separator, a quote, CR or LF, or starts or
    /// ends with a space; otherwise as it is.
    /// </summary>
    public string Field(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var quoted = value.Contains(Separator, StringComparison.Ordinal)
            || value.Contains('"', StringComparison.Ordinal)
            || value.Contains('\r', StringComparison.Ordinal)
            || value.Contains('\n', StringComparison.Ordinal)
            || value.StartsWith(' ')
            || value.EndsWith(' ');
        return quoted ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    /// <summary>The rows as CSV text: the fields of a row joined by <see cref="Separator"/>, each row ending in CRLF.</summary>
    public string Text(IEnumerable<IReadOnlyList<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var text = new StringBuilder();
        foreach (var row in rows)
        {
            text.AppendJoin(Separator, row.Select(Field)).Append(LineEnd);
        }

        return text.ToString();
    }

    /// <summary>The text as UTF-8 bytes, starting with the byte order mark (EF BB BF) that tells a spreadsheet the encoding.</summary>
    public static byte[] Utf8WithBom(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)];
    }

    /// <summary>A <c>data:</c> address holding the bytes as a CSV file, for a download link (no script needed).</summary>
    public static string DataUrl(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return "data:text/csv;base64," + Convert.ToBase64String(bytes);
    }
}
