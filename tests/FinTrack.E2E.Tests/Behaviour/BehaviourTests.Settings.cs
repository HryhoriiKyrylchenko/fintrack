using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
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

    // On a phone width, where the list covers the most of the page.
    [Fact(Explicit = true)]
    public async Task AnOpenedList_ShowsTheSavedValue_AndThePageDoesNotScroll()
    {
        await Page.SetViewportSizeAsync(360, 780);
        var settings = await OpenSettingsByAddressAsync();

        await ExpectTheListToFollowTheValueAsync(settings, settings.TimeZone, "Europe/Warsaw");
        await ExpectTheListToFollowTheValueAsync(settings, settings.Locale, "Polish (Poland) · pl-PL");
    }

    // The label of an outlined field sits on its top border, where a list that opens upward ends.
    [Fact(Explicit = true)]
    public async Task AListThatOpensUpward_LeavesTheFieldsLabelFree_AndCanBeReadToItsEnd()
    {
        // Low enough that the window has no room for the list below either field.
        await Page.SetViewportSizeAsync(360, 560);
        var settings = await OpenSettingsByAddressAsync();

        // An autocomplete with more options than fit, and a select.
        await ExpectTheListAboveTheLabelAsync(settings, settings.Locale, "Number and date format", "Polish (Poland) · pl-PL");
        await ExpectTheListAboveTheLabelAsync(settings, settings.Select("When money is left over"), "When money is left over", "Ask me each time");
    }

    private async Task ExpectTheListAboveTheLabelAsync(SettingsPage settings, ILocator field, string name, string current)
    {
        // The field near the bottom of the window, above the bar.
        await field.EvaluateAsync("input => window.scrollBy(0, input.getBoundingClientRect().bottom - window.innerHeight + 100)");
        await field.ClickAsync();
        await settings.ExpectInViewAsync(current);
        await AnimationsEndedAsync();

        var list = (await Page.GetByRole(AriaRole.Listbox).BoundingBoxAsync()).ShouldNotBeNull();
        var label = (await Page.Locator("label").Filter(new() { HasText = name }).BoundingBoxAsync()).ShouldNotBeNull();
        var input = (await field.BoundingBoxAsync()).ShouldNotBeNull();
        list.Y.ShouldBeLessThan(input.Y, "the list opens upward");
        (list.Y + list.Height).ShouldBeLessThanOrEqualTo(label.Y, "the list ends above the label");
        list.Y.ShouldBeGreaterThanOrEqualTo(0);

        await settings.Options.Last.ScrollIntoViewIfNeededAsync();
        await Expect(settings.Options.Last).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await Page.Keyboard.PressAsync("Escape");
        await Expect(settings.Options).ToHaveCountAsync(0);
    }

    // The list stands at the current value when it opens; what is typed then gives a new result, and Enter takes its first option.
    [Fact(Explicit = true)]
    public async Task WhatIsTypedIntoAnOpenList_IsShownFromItsFirstOption()
    {
        await Page.SetViewportSizeAsync(360, 560);
        var settings = await OpenSettingsByAddressAsync();

        await settings.Locale.ClickAsync();
        await settings.ExpectInViewAsync("Polish (Poland) \u00b7 pl-PL");
        await settings.Locale.FillAsync("german");
        await Expect(settings.Option("Polish (Poland) \u00b7 pl-PL")).ToHaveCountAsync(0);
        await Expect(settings.Options.First).ToBeInViewportAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(settings.Options).ToHaveCountAsync(0);

        // Also where the field's value is itself the first match, so that its option is drawn already. Nothing is saved.
        await settings.TimeZone.ClickAsync();
        await settings.TimeZone.FillAsync("America/Adak");
        await settings.Option("America/Adak").ClickAsync();
        await Expect(settings.Options).ToHaveCountAsync(0);
        await settings.TimeZone.PressAsync("ArrowDown");
        await settings.ExpectInViewAsync("America/Adak");
        await settings.TimeZone.FillAsync("america/");
        await Expect(settings.Option("Europe/Warsaw")).ToHaveCountAsync(0);
        await Expect(settings.Options.First).ToHaveTextAsync("America/Adak");
        await Expect(settings.Options.First).ToBeInViewportAsync();
    }

    // The window's middle is where a list finds too little room on either side of its field.
    [Fact(Explicit = true)]
    public async Task AListInALowWindow_LeavesTheFieldAndItsLabelFree()
    {
        await Page.SetViewportSizeAsync(360, 640);
        var settings = await OpenSettingsByAddressAsync();

        foreach (var height in new[] { 640, 560 })
        {
            await Page.SetViewportSizeAsync(360, height);
            await Page.EvaluateAsync("() => window.scrollTo(0, 0)");

            await settings.TimeZone.ClickAsync();
            await settings.ExpectInViewAsync("Europe/Warsaw");
            await AnimationsEndedAsync();

            var list = (await Page.GetByRole(AriaRole.Listbox).BoundingBoxAsync()).ShouldNotBeNull();
            var label = (await Page.Locator("label").Filter(new() { HasText = "Time zone" }).BoundingBoxAsync()).ShouldNotBeNull();
            var input = (await settings.TimeZone.BoundingBoxAsync()).ShouldNotBeNull();
            (list.Y + list.Height <= label.Y || list.Y >= input.Y + input.Height).ShouldBeTrue(
                $"at {height}: list {list.Y} to {list.Y + list.Height}, label from {label.Y}, input to {input.Y + input.Height}");
            list.Y.ShouldBeGreaterThanOrEqualTo(0);

            await settings.Options.Last.ScrollIntoViewIfNeededAsync();
            await Expect(settings.Options.Last).ToBeInViewportAsync(new() { Ratio = 0.99f });
            await Page.Keyboard.PressAsync("Escape");
            await Expect(settings.Options).ToHaveCountAsync(0);
        }
    }

    // The narrow layout has no link to Settings in its bar, so the address is opened.
    private async Task<SettingsPage> OpenSettingsByAddressAsync()
    {
        await Page.GotoAsync("settings");
        var settings = new SettingsPage(Page);
        await Expect(settings.Heading("Settings")).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
        return settings;
    }

    private async Task ExpectTheListToFollowTheValueAsync(SettingsPage settings, ILocator field, string saved)
    {
        await field.ScrollIntoViewIfNeededAsync();
        var scrolled = await PageScrollAsync();

        // The first opening and a later one, by click and by the down arrow. Enter right away keeps the value.
        await field.ClickAsync();
        await settings.ExpectInViewAsync(saved);
        (await PageScrollAsync()).ShouldBe(scrolled);
        await Page.Keyboard.PressAsync("Enter");
        await Expect(settings.Options).ToHaveCountAsync(0);
        await Expect(field).ToHaveValueAsync(saved);

        await field.PressAsync("ArrowDown");
        await settings.ExpectInViewAsync(saved);
        (await PageScrollAsync()).ShouldBe(scrolled);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(settings.Options).ToHaveCountAsync(0);

        await field.ClickAsync();
        await settings.ExpectInViewAsync(saved);

        // A list that was emptied of its text starts at the top, now and when it is opened again.
        await field.FillAsync(string.Empty);
        await Expect(settings.Options.Nth(100)).ToBeAttachedAsync();
        await Expect(settings.Options.First).ToBeInViewportAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(settings.Options).ToHaveCountAsync(0);
        await field.PressAsync("ArrowDown");
        await Expect(settings.Options.Nth(100)).ToBeAttachedAsync();
        await SettleAsync();
        await Expect(settings.Options.First).ToBeInViewportAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(settings.Options).ToHaveCountAsync(0);
    }

    private Task<double> PageScrollAsync() => Page.EvaluateAsync<double>("() => window.scrollY");

    private async Task<SettingsPage> OpenSettingsPageAsync()
    {
        await OpenAppAsync();
        var settings = new SettingsPage(Page);
        await settings.OpenSettingsAsync();
        return settings;
    }
}
