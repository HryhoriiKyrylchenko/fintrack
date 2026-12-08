using System.Globalization;
using System.Text;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Reports;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;
using static FinTrack.Web.Tests.Reports.ReportTestSupport;

namespace FinTrack.Web.Tests.Reports;

/// <summary>
/// The monthly report as CSV (plan 2 step 9): one row per figure of the Api's report, in the decided order, under one header row from
/// the resource texts; every amount is the Api's, written by <see cref="CsvWriter"/>.
/// </summary>
public class MonthlyReportCsvTests
{
    private static readonly CsvWriter EnglishWriter = new(English);
    private static readonly CsvWriter PolishWriter = new(Polish);

    private static string[] Header => ["Month", "Currency", "Item", "Bucket", "Day", "Amount", "Amount currency", "Rate date", "Note"];

    [Fact]
    public void TheHeader_ComesFromTheResourceTexts()
    {
        var rows = MonthlyReportCsv.Rows(Report(), L, EnglishWriter);

        rows[0].ShouldBe(Header);
    }

    [Fact]
    public void ASection_GivesItsNetWorth_TheChange_AndTheTwelveLines_InOrder_WithTheApisAmounts()
    {
        var rows = MonthlyReportCsv.Rows(Report(October, sections: [Section()]), L, EnglishWriter);

        rows.Skip(1).Take(15).ShouldBe(
        [
            ["2026-10", "PLN", "Net worth at the start", "", "2026-09-30", "1000.00", "PLN", "", ""],
            ["2026-10", "PLN", "Net worth at the end", "", "2026-10-31", "1250.50", "PLN", "", ""],
            ["2026-10", "PLN", "Change in net worth", "", "", "250.50", "PLN", "", ""],
            ["2026-10", "PLN", "Income (deposits)", "", "", "1.01", "PLN", "", ""],
            ["2026-10", "PLN", "Opening balances", "", "", "2.02", "PLN", "", ""],
            ["2026-10", "PLN", "Spends", "", "", "3.03", "PLN", "", ""],
            ["2026-10", "PLN", "Transfers in", "", "", "4.04", "PLN", "", ""],
            ["2026-10", "PLN", "Transfers out", "", "", "5.05", "PLN", "", ""],
            ["2026-10", "PLN", "Adjustments up", "", "", "6.06", "PLN", "", ""],
            ["2026-10", "PLN", "Adjustments down", "", "", "7.07", "PLN", "", ""],
            ["2026-10", "PLN", "Loans opened", "", "", "8.08", "PLN", "", ""],
            ["2026-10", "PLN", "Loans opened to the outside", "", "", "9.09", "PLN", "", ""],
            ["2026-10", "PLN", "Loans repaid", "", "", "10.10", "PLN", "", ""],
            ["2026-10", "PLN", "Loans repaid from the outside", "", "", "11.11", "PLN", "", ""],
            ["2026-10", "PLN", "Waived shortfalls", "", "", "12.12", "PLN", "", ""],
        ]);
    }

    [Fact]
    public void AForeignSection_AddsItsConversions_InTheReportingCurrency_WithTheirRateDates()
    {
        var eur = Section(
            Currency.Eur,
            start: 200m,
            end: 150m,
            change: -50m,
            startConversion: new ConversionDto(Pln(855.10m), 4.2755m, new DateOnly(2026, 9, 30)),
            endConversion: new ConversionDto(Pln(640.20m), 4.268m, new DateOnly(2026, 10, 30)));

        var rows = MonthlyReportCsv.Rows(Report(October, sections: [eur]), L, EnglishWriter);

        rows[3].ShouldBe(["2026-10", "EUR", "Change in net worth", "", "", "-50.00", "EUR", "", ""]);
        rows[16].ShouldBe(["2026-10", "EUR", "Net worth at the start, converted", "", "2026-09-30", "855.10", "PLN", "2026-09-30", ""]);
        rows[17].ShouldBe(["2026-10", "EUR", "Net worth at the end, converted", "", "2026-10-31", "640.20", "PLN", "2026-10-30", ""]);
    }

    [Fact]
    public void AConversionTheApiDoesNotGive_HasNoRow()
    {
        var eur = Section(Currency.Eur, startConversion: null, endConversion: new ConversionDto(Pln(640.20m), 4.268m, new DateOnly(2026, 10, 30)));

        var rows = MonthlyReportCsv.Rows(Report(October, sections: [eur]), L, EnglishWriter);

        rows.Count(row => row[2] == "Net worth at the start, converted").ShouldBe(0);
        rows.Count(row => row[2] == "Net worth at the end, converted").ShouldBe(1);
    }

    [Fact]
    public void APlan_GivesFourRows_WithItsBucket_AndThePauseInTheNote()
    {
        var section = Section(plans: [ReportPlan("Holiday", PauseMode.Shift), ReportPlan("Car")]);

        var rows = MonthlyReportCsv.Rows(Report(October, sections: [section]), L, EnglishWriter);

        rows.Skip(16).Take(8).ShouldBe(
        [
            ["2026-10", "PLN", "Plan: accrued", "Holiday", "", "500.00", "PLN", "", "Paused - end moves"],
            ["2026-10", "PLN", "Plan: contributed", "Holiday", "", "300.00", "PLN", "", "Paused - end moves"],
            ["2026-10", "PLN", "Plan: waived", "Holiday", "", "50.00", "PLN", "", "Paused - end moves"],
            ["2026-10", "PLN", "Plan: shortfall carried over", "Holiday", "", "150.00", "PLN", "", "Paused - end moves"],
            ["2026-10", "PLN", "Plan: accrued", "Car", "", "500.00", "PLN", "", ""],
            ["2026-10", "PLN", "Plan: contributed", "Car", "", "300.00", "PLN", "", ""],
            ["2026-10", "PLN", "Plan: waived", "Car", "", "50.00", "PLN", "", ""],
            ["2026-10", "PLN", "Plan: shortfall carried over", "Car", "", "150.00", "PLN", "", ""],
        ]);
    }

    [Fact]
    public void TheSummary_FollowsTheSections_WithAnEmptyCurrency_ThenTheAsKnownOnRow()
    {
        var report = Report(
            October,
            sections: [Section(), Section(Currency.Eur)],
            start: Converted(4321.09m, new DateOnly(2026, 9, 30)),
            end: Converted(4400.00m, new DateOnly(2026, 10, 30)),
            change: Pln(78.91m));

        var rows = MonthlyReportCsv.Rows(report, L, EnglishWriter);

        rows.Count.ShouldBe(1 + 15 + 15 + 3 + 1);
        rows.TakeLast(4).ShouldBe(
        [
            ["2026-10", "", "Net worth at the start, all currencies converted", "", "2026-09-30", "4321.09", "PLN", "2026-09-30", ""],
            ["2026-10", "", "Net worth at the end, all currencies converted", "", "2026-10-31", "4400.00", "PLN", "2026-10-30", ""],
            ["2026-10", "", "Change in net worth, all currencies converted", "", "", "78.91", "PLN", "", ""],
            ["2026-10", "", "As known on", "", "2026-11-29", "", "", "", ""],
        ]);
        rows[16][1].ShouldBe("EUR");
    }

    [Fact]
    public void ASummaryPointWithoutARate_HasNoAmount_AndTheReasonInTheNote()
    {
        var report = Report(October, start: Converted(10m, null), end: Gap(), noChange: true);

        var rows = MonthlyReportCsv.Rows(report, L, EnglishWriter);

        rows[^4].ShouldBe(["2026-10", "", "Net worth at the start, all currencies converted", "", "2026-09-30", "10.00", "PLN", "", "No conversion needed."]);
        rows[^3].ShouldBe(["2026-10", "", "Net worth at the end, all currencies converted", "", "2026-10-31", "", "PLN", "", L["Reports.Csv.Note.RateUnavailable"].Value]);
        rows[^2].ShouldBe(["2026-10", "", "Change in net worth, all currencies converted", "", "", "", "PLN", "", L["Reports.Csv.Note.ChangeUnavailable"].Value]);
    }

    [Fact]
    public void ASummaryPointWithoutAmountOrReason_HasTheMissingRateNote()
    {
        var rows = MonthlyReportCsv.Rows(Report(October, end: new ConvertedTotalDto(null, null, null), noChange: true), L, EnglishWriter);

        rows[^3][5].ShouldBeEmpty();
        rows[^3][8].ShouldBe(L["Reports.Csv.Note.RateUnavailable"].Value);
    }

    [Fact]
    public void ASummaryPointWithAnotherReason_HasThatReasonsText()
    {
        var rows = MonthlyReportCsv.Rows(Report(October, start: Gap("server.error"), noChange: true), L, EnglishWriter);

        rows[^4][8].ShouldBe(L["Error.server.error"].Value);
        rows[^4][5].ShouldBeEmpty();
    }

    [Fact]
    public void AReportWithoutSections_HasOnlyTheHeader_TheSummary_AndTheAsKnownOnRow()
    {
        var rows = MonthlyReportCsv.Rows(Report(October, sections: []), L, EnglishWriter);

        rows.Count.ShouldBe(5);
    }

    [Fact]
    public void TheCurrentMonth_EndsOnToday()
    {
        var rows = MonthlyReportCsv.Rows(Report(November), L, EnglishWriter);

        rows[2][4].ShouldBe("2026-11-29");
        rows[1][4].ShouldBe("2026-10-31");
    }

    [Fact]
    public void InPolish_AmountsHaveACommaAndFieldsASemicolon()
    {
        var text = PolishWriter.Text(MonthlyReportCsv.Rows(Report(October, sections: [Section(change: -250.50m)]), L, PolishWriter));

        var lines = text.Split("\r\n");
        lines[0].ShouldBe("Month;Currency;Item;Bucket;Day;Amount;Amount currency;Rate date;Note");
        lines[1].ShouldBe("2026-10;PLN;Net worth at the start;;2026-09-30;1000,00;PLN;;");
        lines[3].ShouldBe("2026-10;PLN;Change in net worth;;;-250,50;PLN;;");
        text.ShouldEndWith("2026-10;;As known on;;2026-11-29;;;;\r\n");
    }

    [Fact]
    public void ABucketName_IsWrittenAsTyped_AndQuotedWhenItHoldsTheSeparator()
    {
        var section = Section(plans: [ReportPlan(" Car; \"new\"")]);

        var text = PolishWriter.Text(MonthlyReportCsv.Rows(Report(October, sections: [section]), L, PolishWriter));

        text.ShouldContain("2026-10;PLN;Plan: accrued;\" Car; \"\"new\"\"\";;500,00;PLN;;\r\n");
    }

    [Fact]
    public void TheFileName_NamesTheMonth() =>
        MonthlyReportCsv.FileName(Report(October)).ShouldBe("fintrack-monthly-2026-10.csv");

    [Fact]
    public void TheDataUrl_HoldsTheWholeFile_WithItsBom_InTheOwnersLocale()
    {
        var report = Report(October);

        var url = MonthlyReportCsv.DataUrl(report, L, Polish);

        url.ShouldStartWith("data:text/csv;base64,");
        var bytes = Convert.FromBase64String(url["data:text/csv;base64,".Length..]);
        bytes[..3].ShouldBe(new byte[] { 0xEF, 0xBB, 0xBF });
        Encoding.UTF8.GetString(bytes[3..]).ShouldBe(PolishWriter.Text(MonthlyReportCsv.Rows(report, L, PolishWriter)));
    }

    [Fact]
    public void TheDataUrl_UsesTheCultureGiven_NotTheThreads()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = Polish;
        try
        {
            var url = MonthlyReportCsv.DataUrl(Report(October), L, English);
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(url["data:text/csv;base64,".Length..])[3..]);

            text.ShouldContain("2026-10,PLN,Net worth at the start,,2026-09-30,1000.00,PLN,,\r\n");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
