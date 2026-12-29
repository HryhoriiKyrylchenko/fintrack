using System.Globalization;
using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Scenario;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>
/// What every page helper shares: elements found by role, label and visible text, as a person finds them. Text is compared by
/// Playwright, which collapses white space, no-break spaces included.
/// </summary>
internal class Screen(IPage page)
{
    /// <summary>The first load compiles and starts .NET in the browser, and the Api answers its first requests.</summary>
    public const float FirstLoad = 60_000;

    public IPage Page { get; } = page;

    /// <summary>The page's content, without the app bar and the navigation.</summary>
    public ILocator Main => Page.GetByRole(AriaRole.Main);

    public ILocator Heading(string name) => Page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true });

    public ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    public ILocator Link(string name) => Page.GetByRole(AriaRole.Link, new() { Name = name, Exact = true });

    /// <summary>A field that is chosen from a list, or opens a picker.</summary>
    public ILocator Select(string name) => Page.GetByRole(AriaRole.Combobox, new() { Name = name, Exact = true });

    public ILocator TextBox(string name) => Page.GetByRole(AriaRole.Textbox, new() { Name = name, Exact = true });

    public ILocator Dialog(string name) => Page.GetByRole(AriaRole.Dialog, new() { Name = name, Exact = true });

    public ILocator Navigation(string name) =>
        Page.GetByRole(AriaRole.Navigation, new() { Name = "Main navigation" }).GetByRole(AriaRole.Link, new() { Name = name, Exact = true });

    /// <summary>Opens a page from the main navigation and waits for its title.</summary>
    public async Task OpenAsync(string name)
    {
        await Navigation(name).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true, Level = 1 })).ToBeVisibleAsync();
    }

    public async Task ChooseAsync(string field, string option)
    {
        await Select(field).ClickAsync();
        await Page.GetByRole(AriaRole.Option, new() { Name = option, Exact = true }).ClickAsync();
    }

    /// <summary>
    /// Picks a day in a date picker that shows that day or a later one. It cannot be typed into: it is stepped back month by month,
    /// as a person does.
    /// </summary>
    public async Task PickDateAsync(string field, DateOnly date)
    {
        var box = Select(field);
        await Expect(box).ToHaveValueAsync(new Regex(@"^\d{2}\.\d{2}\.\d{4}$"));
        var shown = DateOnly.ParseExact(await box.InputValueAsync(), "dd.MM.yyyy", CultureInfo.InvariantCulture);
        var back = ((shown.Year - date.Year) * 12) + shown.Month - date.Month;
        ArgumentOutOfRangeException.ThrowIfNegative(back);

        await box.ClickAsync();
        var picker = Dialog(field);
        var month = ScenarioMonth.Of(shown);
        for (var step = 0; step < back; step++)
        {
            month = month.Plus(-1);
            await picker.GetByRole(AriaRole.Button, new() { Name = $"Previous month ({month.Name})", Exact = true }).ClickAsync();
        }

        await picker.GetByRole(AriaRole.Button, new() { Name = date.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture), Exact = true }).ClickAsync();
        await Expect(box).ToHaveValueAsync(ScenarioMonths.Text(date));
        await Expect(picker).ToBeHiddenAsync();
    }

    /// <summary>Picks a month in a month picker (plans, reports).</summary>
    public async Task PickMonthAsync(string field, ScenarioMonth month)
    {
        var box = Select(field);
        await Expect(box).ToHaveValueAsync(new Regex(@"^[A-Z][a-z]+ \d{4}$"));
        var year = DateOnly.ParseExact(await box.InputValueAsync(), "MMMM yyyy", CultureInfo.InvariantCulture).Year;

        await box.ClickAsync();
        var picker = Dialog(field);
        while (year != month.Year)
        {
            var step = month.Year < year ? -1 : 1;
            year += step;
            var label = $"{(step < 0 ? "Previous" : "Next")} year ({year})";
            await picker.GetByRole(AriaRole.Button, new() { Name = label, Exact = true }).ClickAsync();
        }

        await picker.GetByRole(AriaRole.Button, new() { Name = month.First.ToString("MMMM", CultureInfo.InvariantCulture), Exact = true }).ClickAsync();
        await Expect(box).ToHaveValueAsync(month.Name);
        await Expect(picker).ToBeHiddenAsync();
    }

    /// <summary>Waits for the message that something was done, and closes it so that the next one is not taken for it.</summary>
    public async Task SavedAsync(string message)
    {
        var note = Page.GetByRole(AriaRole.Status).Filter(new() { HasText = message });
        await Expect(note).ToBeVisibleAsync();
        await note.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync();
        await Expect(note).ToHaveCountAsync(0);
    }

    /// <summary>The part of a page under a heading: the element that holds the heading.</summary>
    public static ILocator SectionOf(ILocator heading) => heading.Locator("xpath=..");

    /// <summary>What a summary list inside <paramref name="scope"/> says for <paramref name="term"/> (the dd after the dt).</summary>
    public static ILocator Term(ILocator scope, string term) => scope.Locator($"xpath=.//dt[normalize-space(.)='{term}']/following-sibling::dd[1]");

    /// <summary>The first figure of a summary list's line, without the captions under it.</summary>
    public static ILocator Figure(ILocator scope, string term) => Term(scope, term).Locator("span").First;

    /// <summary>The table rows that hold <paramref name="text"/>.</summary>
    public ILocator Rows(string text) => Page.GetByRole(AriaRole.Row).Filter(new() { HasText = text });

    public static ILocator Cells(ILocator row) => row.GetByRole(AriaRole.Cell);
}
