using FinTrack.E2E.Tests.Pages;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>The two long lists of the Settings screen (plan 2c E21).</summary>
public sealed partial class BehaviourTests
{
    [Fact(Explicit = true)]
    public async Task TheFilledTimeZoneField_OpensEveryTimeZone_AndTypingNarrowsThem()
    {
        var settings = await OpenSettingsPageAsync();
        await Expect(settings.TimeZone).ToHaveValueAsync("Europe/Warsaw");

        await settings.TimeZone.ClickAsync();

        await settings.ExpectEveryOptionAsync("Africa/Abidjan", "Europe/Warsaw", "Pacific/Auckland");

        await settings.TimeZone.FillAsync("europe/");
        await Expect(settings.Option("Africa/Abidjan")).ToHaveCountAsync(0);
        var narrowed = await settings.Options.AllInnerTextsAsync();
        narrowed.Count.ShouldBeGreaterThan(1);
        narrowed.ShouldAllBe(zone => zone.Contains("Europe/"));
    }

    [Fact(Explicit = true)]
    public async Task TheFilledFormatField_OpensEveryFormat_AndTypingNarrowsThem()
    {
        var settings = await OpenSettingsPageAsync();
        await Expect(settings.Locale).ToHaveValueAsync("Polish (Poland) · pl-PL");

        await settings.Locale.ClickAsync();

        await settings.ExpectEveryOptionAsync("Amharic · am", "Polish (Poland) · pl-PL", "Vietnamese (Vietnam) · vi-VN");

        await settings.Locale.FillAsync("german");
        await Expect(settings.Option("Polish (Poland) · pl-PL")).ToHaveCountAsync(0);
        var narrowed = await settings.Options.AllInnerTextsAsync();
        narrowed.Count.ShouldBeGreaterThan(1);
        narrowed.ShouldAllBe(format => format.Contains("German"));
    }

    // Keys only after the page has loaded. A new locale loads the app again.
    [Fact(Explicit = true)]
    public async Task ChoosingGermanyAsTheFormat_AndSaving_WorksByKeyboardAlone()
    {
        const string Germany = "German (Germany) · de-DE";
        try
        {
            await OpenAppAsync();
            var settings = new SettingsPage(Page);
            await Page.TabToAsync(settings.Navigation("Settings"));
            await Page.Keyboard.PressAsync("Enter");
            await Expect(settings.Heading("Settings")).ToBeFocusedAsync();

            await Page.TabToAsync(settings.Locale);
            // Tabbing onto the field opens nothing; the down arrow opens the whole list.
            await Page.Keyboard.PressAsync("ArrowDown");
            await settings.ExpectEveryOptionAsync(Germany);
            await Page.Keyboard.PressAsync("ControlOrMeta+a");
            await Page.Keyboard.TypeAsync("German (Germany)");
            // The first of what is left is the one that Enter takes.
            await Expect(settings.Options.First).ToHaveTextAsync(Germany);
            await Page.Keyboard.PressAsync("Enter");
            await Expect(settings.Locale).ToHaveValueAsync(Germany);
            await Expect(settings.Options).ToHaveCountAsync(0);

            // The mark is gone once the page has been loaded again.
            await Page.EvaluateAsync("() => { window.beforeTheReload = true; }");
            await Page.TabToAsync(settings.Button("Save"));
            await Page.Keyboard.PressAsync("Enter");
            await Page.WaitForFunctionAsync("() => !window.beforeTheReload");

            await Expect(settings.Heading("Settings")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
            await Expect(settings.Locale).ToHaveValueAsync(Germany);
        }
        finally
        {
            await Seed.SettingsAsync();
        }
    }

    private async Task<SettingsPage> OpenSettingsPageAsync()
    {
        await OpenAppAsync();
        var settings = new SettingsPage(Page);
        await settings.OpenSettingsAsync();
        return settings;
    }
}
