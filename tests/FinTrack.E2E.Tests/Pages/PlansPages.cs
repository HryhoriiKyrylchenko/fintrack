using FinTrack.E2E.Tests.Scenario;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>The Plans list, a plan's detail page and "Pause plans".</summary>
internal sealed class PlansPages(IPage page) : Screen(page)
{
    public Task OpenPlansAsync() => OpenAsync("Plans");

    /// <summary>Creates a plan without an end, from <paramref name="from"/>.</summary>
    public async Task CreateAsync(string bucket, string amount, ScenarioMonth from)
    {
        await Button("Create a plan").ClickAsync();
        var dialog = Dialog("Create a plan");
        await ChooseAsync("Bucket", bucket);
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Amount a month", Exact = true }).FillAsync(amount);
        await PickMonthAsync("First month", from);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Review", Exact = true }).ClickAsync();
        await Button("Create the plan").ClickAsync();
        await SavedAsync("Plan created.");
    }

    /// <summary>The row of a bucket's (only) plan in the list: plan, due now, shortfall, prepaid, actions.</summary>
    public ILocator PlanRow(string bucket) => Page.Locator("tbody")
        .Filter(new() { Has = Page.GetByRole(AriaRole.Rowheader, new() { Name = bucket, Exact = true }) })
        .GetByRole(AriaRole.Row).Filter(new() { Has = Page.GetByRole(AriaRole.Cell) });

    /// <summary>Opens the plan of <paramref name="bucket"/> from the list.</summary>
    public async Task OpenDetailsAsync(string bucket)
    {
        await PlanRow(bucket).GetByRole(AriaRole.Link, new() { NameRegex = new("^Details: ") }).ClickAsync();
        await Expect(Heading("Months")).ToBeVisibleAsync();
    }

    public async Task OpenPauseAsync()
    {
        await Link("Pause plans").ClickAsync();
        await Expect(Heading("Pause plans")).ToBeVisibleAsync();
        await Expect(Select("First paused month")).ToBeVisibleAsync();
    }

    /// <summary>Chooses "Skip" and goes to the summary.</summary>
    public async Task ReviewSkipAsync()
    {
        await Page.GetByRole(AriaRole.Radio, new() { NameRegex = new("^Skip:") }).CheckAsync();
        await Button("Review").ClickAsync();
        await Expect(Button("Pause these plans")).ToBeVisibleAsync();
    }
}
