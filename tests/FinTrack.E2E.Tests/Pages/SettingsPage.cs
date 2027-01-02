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

    /// <summary>"Time zone"; the name of a required field ends with an asterisk.</summary>
    public ILocator TimeZone => Page.GetByRole(AriaRole.Combobox, new() { NameRegex = new Regex(@"^Time zone\*?$") });

    /// <summary>The options of the list that is open.</summary>
    public ILocator Options => Page.GetByRole(AriaRole.Option);

    public ILocator Option(string name) => Page.GetByRole(AriaRole.Option, new() { Name = name, Exact = true });

    /// <summary>That the option can be seen as a whole, also by what the scrolling list cuts off.</summary>
    public Task ExpectInViewAsync(string option) => Expect(Option(option)).ToBeInViewportAsync(new() { Ratio = 0.99f });

    /// <summary>
    /// That the open list is the whole one, of some hundreds: more than a hundred options, these far apart ones among them. What the
    /// browser knows is not what this runtime knows, so no exact count.
    /// </summary>
    public async Task ExpectEveryOptionAsync(params string[] among)
    {
        try
        {
            await Expect(Options.Nth(100)).ToBeAttachedAsync();
        }
        catch (PlaywrightException)
        {
            // The assertion below says what is listed.
        }

        var listed = await Options.AllInnerTextsAsync();
        listed.Count.ShouldBeGreaterThan(100, $"Listed: [{string.Join(" | ", listed.Take(5))}]");
        foreach (var name in among)
        {
            await Expect(Option(name)).ToHaveCountAsync(1);
        }
    }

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
