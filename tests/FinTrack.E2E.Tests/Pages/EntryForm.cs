using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>"Add entry", also as "Resolve with an adjustment": the fields, the summary to check, and the save.</summary>
internal sealed class EntryForm(IPage page) : Screen(page)
{
    /// <summary>Opens the form from the Overview.</summary>
    public async Task OpenFromOverviewAsync()
    {
        await OpenAsync("Overview");
        await Link("Add entry").ClickAsync();
        await Expect(Select("What happened")).ToBeVisibleAsync();
    }

    public Task KindAsync(string kind) => ChooseAsync("What happened", kind);

    public Task AmountAsync(string field, string amount) => TextBox(field).FillAsync(amount);

    /// <summary>"Review", then "Confirm and save", and waits for <paramref name="saved"/>.</summary>
    public async Task SaveAsync(string saved)
    {
        await Button("Review").ClickAsync();
        await Expect(Heading("Check before saving")).ToBeVisibleAsync();
        await Button("Confirm and save").ClickAsync();
        await SavedAsync(saved);
    }
}
