using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>"Record balances" and "Reconcile", both opened from the Accounts tab.</summary>
internal sealed class AccountsPages(IPage page) : Screen(page)
{
    /// <summary>Records balances for today; an account that is not named stays blank.</summary>
    public async Task RecordTodayAsync(params (string Account, string Currency, string Balance)[] balances)
    {
        await new BucketsPage(Page).OpenAccountsAsync();
        await Link("Record balances").ClickAsync();
        await Expect(Heading("Record balances")).ToBeVisibleAsync();
        foreach (var (account, currency, balance) in balances)
        {
            await TextBox($"{account} ({currency})").FillAsync(balance);
        }

        await Button("Review").ClickAsync();
        await Expect(Heading("Check the balances")).ToBeVisibleAsync();
        await Button("Record balances").ClickAsync();
        await SavedAsync("Balances recorded");
    }

    /// <summary>Opens today's reconciliation from the Accounts tab.</summary>
    public async Task OpenReconcileAsync()
    {
        await new BucketsPage(Page).OpenAccountsAsync();
        await Link("Reconcile").ClickAsync();
        await Expect(Heading("Reconcile")).ToBeVisibleAsync();
    }

    /// <summary>A currency's card: its totals, notes, actions and, under them, the groups of home accounts.</summary>
    public ILocator Currency(string code) => Page.GetByRole(AriaRole.Group, new() { Name = code, Exact = true });

    /// <summary>
    /// A line of a currency's totals ("In buckets", "In accounts", "Difference", "Unbudgeted") with the words beside its figure; not
    /// a line of a group, which has a list of its own inside the group.
    /// </summary>
    public ILocator TotalLine(string code, string term) =>
        Currency(code).Locator($"xpath=./div/dl[1]/dt[normalize-space(.)='{term}']/following-sibling::dd[1]");

    /// <summary>The figure of a line of a currency's totals.</summary>
    public ILocator Total(string code, string term) => TotalLine(code, term).Locator("span").First;

    /// <summary>A group of home accounts in a currency's card, or "Not linked" of the rest: it is named by its heading.</summary>
    public ILocator Part(string code, string name) => Currency(code).GetByRole(AriaRole.Group, new() { Name = name, Exact = true });

    /// <summary>A line of a group's (or the rest's) list.</summary>
    public ILocator PartTotalLine(string code, string name, string term) => Term(Part(code, name), term);

    /// <summary>The figure of a line of a group's list.</summary>
    public ILocator PartTotal(string code, string name, string term) => PartTotalLine(code, name, term).Locator("span").First;

    /// <summary>Changes the day of the shown reconciliation with its date picker.</summary>
    public Task PickDayAsync(DateOnly day) => PickDateAsync("As of", day);

    /// <summary>Changes what an account is for, on the Accounts tab.</summary>
    public async Task ChangePurposeAsync(string account, string purpose)
    {
        await new BucketsPage(Page).OpenAccountsAsync();
        await Button($"Edit {account}").ClickAsync();
        var dialog = Dialog($"Edit {account}");
        await ChooseAsync("Purpose", purpose);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await SavedAsync($"{account} saved");
    }

    /// <summary>The row of an account in the Accounts tab, found by its "Balance history" button.</summary>
    public ILocator AccountRow(string account) => Page.GetByRole(AriaRole.Row)
        .Filter(new() { Has = Button($"Balance history of {account}") });

    /// <summary>"Resolve with an adjustment" of a currency or of a group ("PLN", or the group's name).</summary>
    public ILocator Resolve(string name) => Page.GetByRole(AriaRole.Link, new() { Name = $"Resolve with an adjustment ({name})", Exact = true });
}
