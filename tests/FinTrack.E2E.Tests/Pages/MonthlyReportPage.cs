using System.Text;
using FinTrack.E2E.Tests.Scenario;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>The monthly report on the Reports screen, and its CSV file.</summary>
internal sealed class MonthlyReportPage(IPage page) : Screen(page)
{
    /// <summary>Opens the report of <paramref name="month"/>; <paramref name="current"/> is the month of the run.</summary>
    public async Task OpenMonthAsync(ScenarioMonth month, ScenarioMonth current)
    {
        await OpenAsync("Reports");
        await Expect(Select("Month")).ToBeVisibleAsync();
        if (await Select("Month").InputValueAsync() != month.Name)
        {
            await PickMonthAsync("Month", month);
        }

        await Expect(Heading(month == current ? $"{month.Name} so far" : month.Name)).ToBeVisibleAsync();
    }

    /// <summary>The card of one currency.</summary>
    public ILocator Currency(string code) => Page.GetByRole(AriaRole.Group, new() { Name = code, Exact = true });

    /// <summary>A line of a currency's card, by its label ("Income (deposits)", "Spends", ...).</summary>
    public ILocator Line(string code, string label) => Figure(Currency(code), label);

    /// <summary>The net worth of a currency at the start of the month.</summary>
    public ILocator Start(string code) => NetWorth(code, "Start (");

    /// <summary>At the end of the month, or today in the month of the run.</summary>
    public ILocator End(string code, bool current) => NetWorth(code, current ? "Today (" : "End of month (");

    public ILocator Change(string code) => Figure(Currency(code), "Change");

    /// <summary>A bucket's plan in a currency's card: plan, accrued, contributed, waived, carried over, status.</summary>
    public ILocator PlanCells(string code, string bucket) => Cells(Currency(code).GetByRole(AriaRole.Row)
        .Filter(new() { Has = Page.GetByRole(AriaRole.Link, new() { Name = bucket, Exact = true }) }));

    /// <summary>Downloads the CSV of the shown month and returns the file's bytes.</summary>
    public async Task<byte[]> ExportAsync(ScenarioMonth month)
    {
        var download = await Page.RunAndWaitForDownloadAsync(() => Link($"Export CSV for {month.Name}").ClickAsync());
        await using var stream = await download.CreateReadStreamAsync();
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes);
        return bytes.ToArray();
    }

    /// <summary>A CSV file's lines as cells, quoted cells unquoted. The file must start with a UTF-8 byte order mark.</summary>
    public static IReadOnlyList<string[]> ReadCsv(byte[] file, char separator)
    {
        file.Take(3).ShouldBe(Encoding.UTF8.GetPreamble(), "the file starts with a UTF-8 BOM");
        var rows = new List<string[]>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        // The last line holds something that no line break has closed yet.
        var open = false;
        var text = Encoding.UTF8.GetString(file, 3, file.Length - 3);
        var position = 0;
        while (position < text.Length)
        {
            var next = text[position++];
            open = quoted || next != '\n';
            if (quoted)
            {
                if (next != '"')
                {
                    cell.Append(next);
                }
                else if (position < text.Length && text[position] == '"')
                {
                    // A doubled quote is one quote of the cell's text.
                    cell.Append('"');
                    position++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (next == '"')
            {
                quoted = true;
            }
            else if (next == separator)
            {
                EndCell();
            }
            else if (next == '\n')
            {
                EndRow();
            }
            else
            {
                cell.Append(next);
            }
        }

        quoted.ShouldBeFalse("every quoted cell of the file is closed");
        if (open)
        {
            EndRow();
        }

        return rows;

        void EndCell()
        {
            cells.Add(cell.ToString());
            cell.Clear();
        }

        // The carriage return of a CRLF is not part of the last cell.
        void EndRow()
        {
            cells.Add(cell.ToString().TrimEnd('\r'));
            cell.Clear();
            rows.Add([.. cells]);
            cells.Clear();
        }
    }

    // The label carries the day, so it is matched by its start.
    private ILocator NetWorth(string code, string start) =>
        Currency(code).Locator($"xpath=.//dt[starts-with(normalize-space(.),'{start}')]/following-sibling::dd[1]").Locator("span").First;
}
