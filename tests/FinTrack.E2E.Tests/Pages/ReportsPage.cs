using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>The tabs of the Reports screen other than the monthly report, with their tables.</summary>
internal sealed class ReportsPage(IPage page) : Screen(page)
{
    public async Task OpenTabAsync(string tab)
    {
        await OpenAsync("Reports");
        await Page.GetByRole(AriaRole.Tab, new() { Name = tab, Exact = true }).ClickAsync();
    }

    public async Task ShowAsTableAsync()
    {
        await Page.GetByRole(AriaRole.Switch, new() { Name = "Show as table", Exact = true }).CheckAsync();
        await Expect(Page.GetByRole(AriaRole.Table).First).ToBeVisibleAsync();
    }

    /// <summary>The row of the first table that has <paramref name="name"/> as its row header.</summary>
    public ILocator TableRow(string name) => Page.GetByRole(AriaRole.Table).First.GetByRole(AriaRole.Row)
        .Filter(new() { Has = Page.GetByRole(AriaRole.Rowheader, new() { Name = name, Exact = true }) });

    /// <summary>The data rows of the first table.</summary>
    public ILocator TableRows => Page.GetByRole(AriaRole.Table).First.GetByRole(AriaRole.Row)
        .Filter(new() { Has = Page.GetByRole(AriaRole.Rowheader) });
}
