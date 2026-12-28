using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests;

/// <summary>The first minutes of a new owner, all of it through the pages.</summary>
public sealed partial class StartTests(AppFixture app) : E2ETest(app)
{
    // The first load compiles and starts .NET in the browser, and the Api answers its first requests.
    private const float FirstLoad = 60_000;

    [Fact(Explicit = true)]
    public async Task TheAppStarts_AndTakesAnOpeningBalance()
    {
        // First run: the browser is Polish, so the form proposes Warsaw, Polish formats and PLN.
        await Page.GotoAsync("");
        await Expect(Heading("Welcome to FinTrack")).ToBeVisibleAsync(new() { Timeout = FirstLoad });
        await Expect(Page.GetByLabel("Time zone")).ToHaveValueAsync("Europe/Warsaw");
        await Expect(Page.GetByLabel("Number and date format")).ToHaveValueAsync("Polish (Poland) · pl-PL");
        await Expect(Select("Reporting currency")).ToHaveValueAsync("Polish złoty (PLN)");
        await Button("Save and continue").ClickAsync();

        // Saving loads the app again.
        await Expect(Heading("Overview")).ToBeVisibleAsync(new() { Timeout = FirstLoad });
        await Page.GetByRole(AriaRole.Link, new() { Name = "Go to Buckets" }).ClickAsync();

        await Button("Create your first bucket").ClickAsync();
        var dialog = Page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Name").FillAsync("Cushion");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Create", Exact = true }).ClickAsync();
        await Expect(Page.GetByText("Bucket Cushion created.")).ToBeVisibleAsync();

        await Navigation("Overview").ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Add entry" }).ClickAsync();
        await ChooseAsync("What happened", "Opening balance");
        await ChooseAsync("Bucket", "Cushion · PLN");
        await Page.GetByLabel("Amount in PLN").FillAsync("10000");
        await Button("Review").ClickAsync();
        await Expect(Heading("Check before saving")).ToBeVisibleAsync();
        await Button("Confirm and save").ClickAsync();
        await Expect(Page.GetByText("Opening balance saved.")).ToBeVisibleAsync();

        await Navigation("Overview").ClickAsync();
        await Expect(Heading("Cushion")).ToBeVisibleAsync();
        var amounts = Page.GetByText(TenThousand());
        // The total and the bucket's card. Reading the texts does not wait, so the count does.
        await Expect(amounts).ToHaveCountAsync(2);
        (await amounts.AllTextContentsAsync()).ShouldBe(["10\u00A0000,00\u00A0PLN", "10\u00A0000,00\u00A0PLN"]);

        // A deep link, loaded from the server and not by the running app.
        await Page.GotoAsync("reports");
        await Expect(Heading("Reports")).ToBeVisibleAsync(new() { Timeout = FirstLoad });
        await Page.ReloadAsync();
        await Expect(Heading("Reports")).ToBeVisibleAsync(new() { Timeout = FirstLoad });
    }

    private ILocator Heading(string name) => Page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true });

    private ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    // The fields that are chosen from a list (MudSelect).
    private ILocator Select(string name) => Page.GetByRole(AriaRole.Combobox, new() { Name = name, Exact = true });

    private ILocator Navigation(string name) =>
        Page.GetByRole(AriaRole.Navigation, new() { Name = "Main navigation" }).GetByRole(AriaRole.Link, new() { Name = name, Exact = true });

    private async Task ChooseAsync(string field, string option)
    {
        await Select(field).ClickAsync();
        await Page.GetByRole(AriaRole.Option, new() { Name = option, Exact = true }).ClickAsync();
    }

    [GeneratedRegex("10.000,00")]
    private static partial Regex TenThousand();
}
