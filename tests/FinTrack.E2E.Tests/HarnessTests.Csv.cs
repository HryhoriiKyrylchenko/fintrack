using System.Text;
using FinTrack.E2E.Tests.Pages;

namespace FinTrack.E2E.Tests;

/// <summary>The reader of the report's CSV file. Fast, and part of this class so that <c>run-e2e.ps1</c> leaves it out.</summary>
public sealed partial class HarnessTests
{
    [Fact]
    public void ACsvFile_IsReadWithItsQuotedCellsAndCrlf()
    {
        var rows = ReadCsv("Name;Note;Amount\r\n\"Car; old\";\"say \"\"yes\"\"\";\r\n\"two\r\nlines\";\"\";1,50\r\n");

        rows.Count.ShouldBe(3);
        rows[0].ShouldBe(["Name", "Note", "Amount"]);
        rows[1].ShouldBe(["Car; old", "say \"yes\"", ""]);
        rows[2].ShouldBe(["two\r\nlines", "", "1,50"]);
    }

    [Theory]
    [InlineData("a;b\r\nc;d", "c", "d")]
    [InlineData("a;b\r\nc;", "c", "")]
    [InlineData("a;b\r\n\"c\";\"d\"", "c", "d")]
    public void ALastLineWithoutALineBreak_IsKept(string text, string first, string second)
    {
        var rows = ReadCsv(text);

        rows.Count.ShouldBe(2);
        rows[1].ShouldBe([first, second]);
    }

    [Fact]
    public void ACsvFile_WithoutAByteOrderMark_IsRefused() =>
        Should.Throw<ShouldAssertException>(() => MonthlyReportPage.ReadCsv(Encoding.UTF8.GetBytes("a;b\r\n"), ';'));

    [Fact]
    public void ACsvFile_WithAQuotedCellThatIsNotClosed_IsRefused() =>
        Should.Throw<ShouldAssertException>(() => ReadCsv("a;\"b\r\n"));

    private static IReadOnlyList<string[]> ReadCsv(string text) =>
        MonthlyReportPage.ReadCsv([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)], ';');
}
