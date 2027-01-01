using FinTrack.Web.Settings;

namespace FinTrack.Web.Tests.Settings;

/// <summary>The locales the form offers and how they are searched; and that an unknown locale is never applied.</summary>
public class SettingsChoicesTests
{
    [Fact]
    public void Locales_ContainPredefinedCultures_ButNotTheInvariantOne()
    {
        SettingsChoices.LocaleNames.ShouldContain("pl-PL");
        SettingsChoices.LocaleNames.ShouldContain("en-US");
        SettingsChoices.LocaleNames.ShouldNotContain(string.Empty);
    }

    [Theory]
    [InlineData("polish (pol", "pl-PL")]
    [InlineData("PL-pl", "pl-PL")]
    [InlineData("German (Germany)", "de-DE")]
    public void FindLocales_MatchesNameOrEnglishName_InAnyCase(string text, string expected) =>
        SettingsChoices.FindLocales(text).ShouldContain(expected);

    // The label is what the option shows (resource Settings.LocaleOption), and Enter takes the first option.
    [Fact]
    public void FindLocales_TheWholeLabelOfAnOption_FindsThatLocaleAlone()
    {
        foreach (var choice in SettingsChoices.Locales)
        {
            SettingsChoices.FindLocales($"{choice.DisplayName} \u00B7 {choice.Name}").ShouldBe([choice.Name], choice.Name);
        }
    }

    [Theory]
    [InlineData("german de", "de-DE")]
    [InlineData("germany german", "de-DE")]
    [InlineData("PL polish", "pl-PL")]
    [InlineData("pl-PL (Poland)", "pl-PL")]
    public void FindLocales_MatchesEveryWordByItself_InAnyOrder(string text, string expected) =>
        SettingsChoices.FindLocales(text).ShouldContain(expected);

    // "german" is also in "Germany", so word by word "Danish (Germany)" would come first.
    [Theory]
    [InlineData("German (Germany)")]
    [InlineData("german (germany")]
    public void FindLocales_TextThatIsInANameAsItStands_ListsOnlySuchNames(string text) =>
        SettingsChoices.FindLocales(text).First().ShouldBe("de-DE");

    [Fact]
    public void FindLocales_KeepsTheOrderOfTheList()
    {
        var found = SettingsChoices.FindLocales("germany german").ToList();

        found.Count.ShouldBeGreaterThan(1);
        found.ShouldBe(SettingsChoices.LocaleNames.Where(found.Contains));
    }

    [Theory]
    [InlineData("german xyzzy")]
    [InlineData("xyzzy")]
    public void FindLocales_WithAWordThatMatchesNothing_ReturnsNone(string text) =>
        SettingsChoices.FindLocales(text).ShouldBeEmpty();

    [Theory]
    [InlineData("\u00B7")]
    [InlineData(" \u00B7 () ")]
    public void FindLocales_WithSeparatorsOnly_ReturnsAll(string text) =>
        SettingsChoices.FindLocales(text).Count().ShouldBe(SettingsChoices.Locales.Count);

    [Fact]
    public void FindLocales_WithoutText_ReturnsAll() =>
        SettingsChoices.FindLocales(" ").Count().ShouldBe(SettingsChoices.Locales.Count);

    [Fact]
    public void FindLocale_KnowsTheEnglishName()
    {
        SettingsChoices.FindLocale("pl-PL")!.DisplayName.ShouldBe("Polish (Poland)");
        SettingsChoices.FindLocale("xx-XX").ShouldBeNull();
    }

    [Fact]
    public void UnknownLocale_IsNotApplied()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;

        OwnerCulture.TryApply("xx-XX").ShouldBeFalse();

        System.Globalization.CultureInfo.CurrentCulture.ShouldBe(before);
    }
}
