using Microsoft.Playwright;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>The start page.</summary>
internal sealed class OverviewPage(IPage page) : Screen(page)
{
    public Task OpenOverviewAsync() => OpenAsync("Overview");

    /// <summary>A bucket's card: its name, the caption, the figure and what follows.</summary>
    public ILocator Card(string bucket) => Page.GetByRole(AriaRole.Group, new() { Name = bucket, Exact = true });

    /// <summary>The card's key figure ("Available" or "Invested"): the second paragraph, after the caption.</summary>
    public ILocator Amount(string bucket) => Card(bucket).Locator("xpath=./div/p[2]");

    /// <summary>The converted total's figure: the second paragraph of its card, after the card's name.</summary>
    public ILocator Total(string currency) =>
        Page.GetByRole(AriaRole.Group, new() { Name = $"Total in {currency}", Exact = true }).GetByRole(AriaRole.Paragraph).Nth(1);

    /// <summary>A currency's own total under "By currency": the second paragraph of its line, after the currency's name.</summary>
    public ILocator CurrencyTotal(string currency) => Page.GetByRole(AriaRole.List, new() { Name = "By currency", Exact = true })
        .GetByRole(AriaRole.Listitem)
        .Filter(new() { Has = Page.GetByText(currency, new() { Exact = true }) })
        .GetByRole(AriaRole.Paragraph).Nth(1);
}
