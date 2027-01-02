using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests;

/// <summary>The first minutes of a new owner, all of it through the pages.</summary>
public sealed partial class StartTests(AppFixture app) : E2ETest(app)
{
    [Fact(Explicit = true)]
    public async Task TheAppStarts_AndTakesAnOpeningBalance()
    {
        var screen = new Screen(Page);

        // First run: the browser is Polish, so the form proposes Warsaw, Polish formats and PLN.
        await Page.GotoAsync("");
        await Expect(screen.Heading("Welcome to FinTrack")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
        await Expect(Page.GetByLabel("Time zone")).ToHaveValueAsync("Europe/Warsaw");
        await Expect(Page.GetByLabel("Number and date format")).ToHaveValueAsync("Polish (Poland) · pl-PL");
        await Expect(screen.Select("Reporting currency")).ToHaveValueAsync("Polish złoty (PLN)");
        // The proposed values are filled in, and each list still opens whole.
        var settings = new SettingsPage(Page);
        await settings.TimeZone.ClickAsync();
        await settings.ExpectEveryOptionAsync("Africa/Abidjan", "Europe/Warsaw", "Pacific/Auckland");
        await settings.ExpectInViewAsync("Europe/Warsaw");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(settings.Options).ToHaveCountAsync(0);
        await settings.TimeZone.PressAsync("ArrowDown");
        await settings.ExpectInViewAsync("Europe/Warsaw");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(settings.Options).ToHaveCountAsync(0);
        await settings.Locale.ClickAsync();
        await settings.ExpectEveryOptionAsync("Amharic · am", "Polish (Poland) · pl-PL", "Vietnamese (Vietnam) · vi-VN");
        await settings.ExpectInViewAsync("Polish (Poland) · pl-PL");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(settings.Options).ToHaveCountAsync(0);
        await settings.Locale.PressAsync("ArrowDown");
        await settings.ExpectInViewAsync("Polish (Poland) · pl-PL");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(settings.Options).ToHaveCountAsync(0);
        await screen.Button("Save and continue").ClickAsync();

        // Saving loads the app again.
        await Expect(screen.Heading("Overview")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
        await Page.GetByRole(AriaRole.Link, new() { Name = "Go to Buckets" }).ClickAsync();

        await screen.Button("Create your first bucket").ClickAsync();
        var dialog = Page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Name").FillAsync("Cushion");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Create", Exact = true }).ClickAsync();
        // Closed, so that the next message is the only one.
        await screen.SavedAsync("Bucket Cushion created.");

        await screen.Navigation("Overview").ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Add entry" }).ClickAsync();
        await screen.ChooseAsync("What happened", "Opening balance");
        await screen.ChooseAsync("Bucket", "Cushion · PLN");
        await Page.GetByLabel("Amount in PLN").FillAsync("10000");
        await screen.Button("Review").ClickAsync();
        await Expect(screen.Heading("Check before saving")).ToBeVisibleAsync();
        await screen.Button("Confirm and save").ClickAsync();
        // Closed again, so that its amount is not counted below.
        await screen.SavedAsync("Opening balance saved: 10 000,00 PLN in Cushion");

        await screen.Navigation("Overview").ClickAsync();
        await Expect(screen.Heading("Cushion")).ToBeVisibleAsync();
        var amounts = Page.GetByText(TenThousand());
        // The total and the bucket's card. Reading the texts does not wait, so the count does.
        await Expect(amounts).ToHaveCountAsync(2);
        (await amounts.AllTextContentsAsync()).ShouldBe(["10\u00A0000,00\u00A0PLN", "10\u00A0000,00\u00A0PLN"]);

        // A deep link, loaded from the server and not by the running app.
        await Page.GotoAsync("reports");
        await Expect(screen.Heading("Reports")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
        await Page.ReloadAsync();
        await Expect(screen.Heading("Reports")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
    }

    [GeneratedRegex("10.000,00")]
    private static partial Regex TenThousand();
}
