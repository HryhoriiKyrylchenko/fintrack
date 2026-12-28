using FinTrack.E2E.Tests.Pages;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Scenario;

/// <summary>
/// The rows of docs/plans/stage-2/scenario.md through the UI (plan 2 step 32c), in order, on one database: every row builds on the ones
/// before, so a failing row ends the test and its message names the row. Every expected figure is a literal from that file.
/// </summary>
public sealed partial class Phase2Scenario(AppFixture app) : E2ETest(app)
{
    private ScenarioMonths months = null!;

    [Fact(Explicit = true)]
    public async Task TheScenariosRows_RunInOrder()
    {
        months = new ScenarioMonths(App.Rates.Today);

        await RowAsync("0", "First run", FirstRunAsync);
        await RowAsync("1", "Buckets and accounts", Row1Async);
        await RowAsync("2", "Opening balances", Row2Async);
        await RowAsync("3", "Deposits, a spend and plans", Row3Async);
        await RowAsync("4", "Monthly report of M-2", Row4Async);
        await RowAsync("5", "A loan and the report of M-1", Row5Async);
        await RowAsync("6", "Pausing plans", Row6Async);
        await RowAsync("7", "Repaying all loans", Row7Async);
        await RowAsync("8", "Balances and reconciliation", Row8Async);
        await RowAsync("9", "Archiving Spare", Row9Async);
        await RowAsync("10", "Resolving with adjustments", Row10Async);
        await RowAsync("11", "Monthly report of M and CSV", Row11Async);
        await RowAsync("12", "Net worth over time", Row12Async);
        await RowAsync("13", "Plan versus actual", Row13Async);
        await RowAsync("14", "Bucket history", Row14Async);
        await RowAsync("15", "Allocation", Row15Async);
        await RowAsync("16", "Limit and goal of Car", Row16Async);
        await RowAsync("17", "Proposing a payment", Row17Async);
        await RowAsync("18", "Equal priority, cancelled", Row18Async);
        await RowAsync("19", "Home accounts and unbudgeted money", Row19Async);
        await RowAsync("20", "A group with a spending account", Row20Async);
        await RowAsync("21", "EUR home accounts and a past day", Row21Async);
        await RowAsync("closing: Overview", "Overview", ClosingOverviewAsync);
        await RowAsync("closing: Journal", "Journal", ClosingJournalAsync);
        await RowAsync("closing: Accounts", "Accounts tab", ClosingAccountsAsync);
        await RowAsync("offline", "Without the rate source", OfflineAsync);
    }

    /// <summary>
    /// Runs one row. A failure is reported with the row's number and name before the assertion's own expected and actual value; a run
    /// that crossed midnight says that instead.
    /// </summary>
    private async Task RowAsync(string number, string name, Func<Task> row)
    {
        months.RequireSameDay(DateTimeOffset.UtcNow);
        try
        {
            await row();
        }
        catch (Exception failure)
        {
            months.RequireSameDay(DateTimeOffset.UtcNow);
            throw new InvalidOperationException($"Scenario row {number} ({name}) failed: {failure.Message}", failure);
        }
    }

    private async Task FirstRunAsync()
    {
        // The browser is Polish, so the form proposes Warsaw, Polish formats and PLN.
        var screen = new Screen(Page);
        await Page.GotoAsync("");
        await Expect(screen.Heading("Welcome to FinTrack")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
        await Expect(screen.Select("Reporting currency")).ToHaveValueAsync("Polish złoty (PLN)");
        await screen.Button("Save and continue").ClickAsync();
        await Expect(screen.Heading("Overview")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
    }
}
