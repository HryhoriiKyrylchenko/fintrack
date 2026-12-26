using System.Globalization;
using System.Text;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Reports;

namespace FinTrack.Web.Tests.Reports;

/// <summary>
/// CSV for a spreadsheet in the owner's locale (plan 2 C18): RFC 4180 with CRLF, UTF-8 with a BOM, <c>;</c> between fields when the
/// decimal separator is <c>,</c>, amounts without grouping or code, days and months ISO.
/// </summary>
public class CsvWriterTests
{
    private static readonly CsvWriter Polish = new(CultureInfo.GetCultureInfo("pl-PL"));
    private static readonly CsvWriter English = new(CultureInfo.GetCultureInfo("en-US"));

    [Theory]
    [InlineData("pl-PL", ';')]
    [InlineData("de-DE", ';')]
    [InlineData("fr-FR", ';')]
    [InlineData("en-US", ',')]
    [InlineData("en-GB", ',')]
    [InlineData("ja-JP", ',')]
    public void TheSeparator_IsASemicolon_ExactlyWhenTheDecimalSeparatorIsAComma(string locale, char separator) =>
        new CsvWriter(CultureInfo.GetCultureInfo(locale)).Separator.ShouldBe(separator);

    [Fact]
    public void TheSeparator_FollowsTheCurrencyDecimalSeparator()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.NumberFormat.CurrencyDecimalSeparator = ",";
        culture.NumberFormat.NumberDecimalSeparator = ".";

        var writer = new CsvWriter(culture);

        writer.Separator.ShouldBe(';');
        writer.Amount(Money.From(1.50m, Currency.Pln)).ShouldBe("1,50");
    }

    [Theory]
    [InlineData(1234567.5, "1234567,50")]
    [InlineData(-1234.05, "-1234,05")]
    [InlineData(0, "0,00")]
    [InlineData(7, "7,00")]
    public void AnAmount_InPolish_HasNoGroupingAndACommaDecimalSeparator(double amount, string expected) =>
        Polish.Amount(Money.From((decimal)amount, Currency.Pln)).ShouldBe(expected);

    [Theory]
    [InlineData(1234567.5, "1234567.50")]
    [InlineData(-1234.05, "-1234.05")]
    [InlineData(0, "0.00")]
    public void AnAmount_InEnglish_HasNoGroupingAndADotDecimalSeparator(double amount, string expected) =>
        English.Amount(Money.From((decimal)amount, Currency.Eur)).ShouldBe(expected);

    [Fact]
    public void AnAmountWithoutDecimals_HasNoSeparatorAtAll()
    {
        Polish.Amount(Money.From(1234567m, Currency.Jpy)).ShouldBe("1234567");
        English.Amount(Money.From(-1235m, Currency.Jpy)).ShouldBe("-1235");
    }

    [Fact]
    public void ANegativeAmount_HasAnAsciiMinus_NotTheScreensMinusSign()
    {
        var text = Polish.Amount(Money.From(-12.30m, Currency.Pln));

        text.ShouldBe("-12,30");
        text.ShouldNotContain('\u2212');
    }

    [Fact]
    public void AnAmount_IsPaddedToItsCurrencysPrecision() =>
        English.Amount(Money.From(3m, Currency.Usd)).ShouldBe("3." + new string('0', Currency.Usd.DecimalPlaces));

    [Fact]
    public void AnAmount_IsTheSameWhateverTheThreadsCulture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
        try
        {
            English.Amount(Money.From(-1234.56m, Currency.Pln)).ShouldBe("-1234.56");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void DaysAndMonths_AreIso()
    {
        CsvWriter.Day(new DateOnly(2026, 3, 7)).ShouldBe("2026-03-07");
        CsvWriter.Month(new YearMonth(2026, 3)).ShouldBe("2026-03");
    }

    [Theory]
    [InlineData("Holiday", "Holiday")]
    [InlineData("", "")]
    [InlineData("Car; new", "\"Car; new\"")]
    [InlineData("Car, new", "Car, new")]
    [InlineData("The \"big\" one", "\"The \"\"big\"\" one\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("two\r\nlines", "\"two\r\nlines\"")]
    [InlineData(" leading", "\" leading\"")]
    [InlineData("trailing ", "\"trailing \"")]
    [InlineData("in between", "in between")]
    [InlineData("Za\u017C\u00F3\u0142\u0107", "Za\u017C\u00F3\u0142\u0107")]
    public void AField_InPolish_IsQuotedOnlyWhenItMustBe(string value, string expected) =>
        Polish.Field(value).ShouldBe(expected);

    [Theory]
    [InlineData("Car, new", "\"Car, new\"")]
    [InlineData("Car; new", "Car; new")]
    public void AField_InEnglish_IsQuotedForTheComma(string value, string expected) =>
        English.Field(value).ShouldBe(expected);

    [Fact]
    public void TheText_JoinsFieldsByTheSeparator_AndEndsEveryRowInCrLf()
    {
        var text = Polish.Text([["Month", "Amount"], ["2026-10", "1,50"], ["2026-10", "a;b"]]);

        text.ShouldBe("Month;Amount\r\n2026-10;1,50\r\n2026-10;\"a;b\"\r\n");
    }

    [Fact]
    public void TheText_InEnglish_UsesCommas_AndQuotesAFieldWithAComma()
    {
        var text = English.Text([["a", "b, c", ""]]);

        text.ShouldBe("a,\"b, c\",\r\n");
    }

    [Fact]
    public void TheBytes_AreUtf8_WithTheByteOrderMarkFirst()
    {
        var bytes = CsvWriter.Utf8WithBom("Za\u017C\u00F3\u0142\u0107;1,50\r\n");

        bytes[..3].ShouldBe(new byte[] { 0xEF, 0xBB, 0xBF });
        bytes.Length.ShouldBe(3 + 2 + (4 * 2) + 7);
        Encoding.UTF8.GetString(bytes[3..]).ShouldBe("Za\u017C\u00F3\u0142\u0107;1,50\r\n");
    }

    [Fact]
    public void TheDataUrl_HoldsTheBytesAsBase64Csv()
    {
        var bytes = CsvWriter.Utf8WithBom("a,b\r\n");

        var url = CsvWriter.DataUrl(bytes);

        url.ShouldStartWith("data:text/csv;base64,");
        Convert.FromBase64String(url["data:text/csv;base64,".Length..]).ShouldBe(bytes);
    }
}
