using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>The Settings screen.</summary>
internal sealed class SettingsPage(IPage page) : Screen(page)
{
    public Task OpenSettingsAsync() => OpenAsync("Settings");

    /// <summary>"Number and date format"; its value ends with the locale's name. The name of a required field ends with an asterisk.</summary>
    public ILocator Locale => Page.GetByRole(AriaRole.Combobox, new() { NameRegex = new Regex(@"^Number and date format\*?$") });

    /// <summary>Chooses another locale and saves. The app then starts again, and this returns when it has.</summary>
    public async Task SaveLocaleAsync(string locale)
    {
        var option = Page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex($"· {Regex.Escape(locale)}$") });
        await Locale.ClickAsync();
        await Locale.FillAsync(locale);
        await option.ClickAsync();
        await Expect(Locale).ToHaveValueAsync(new Regex($"· {Regex.Escape(locale)}$"));

        // The mark is gone once the page has been loaded again.
        await Page.EvaluateAsync("() => { window.beforeTheReload = true; }");
        await Button("Save").ClickAsync();
        await Page.WaitForFunctionAsync("() => !window.beforeTheReload");
        await Expect(Heading("Settings")).ToBeVisibleAsync(new() { Timeout = FirstLoad });
        await Expect(Locale).ToHaveValueAsync(new Regex($"· {Regex.Escape(locale)}$"));
    }
}
