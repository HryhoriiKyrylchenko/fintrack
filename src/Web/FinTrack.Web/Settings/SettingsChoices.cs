using System.Globalization;

namespace FinTrack.Web.Settings;

/// <summary>
/// The time zones and locales the settings form offers: what this runtime knows. In the browser
/// that is the IANA time zone data and the ICU culture data shipped with the app.
/// </summary>
public static class SettingsChoices
{
    private static readonly Lazy<IReadOnlyList<string>> TimeZoneIds = new(() =>
        [.. TimeZoneInfo.GetSystemTimeZones().Where(zone => zone.HasIanaId).Select(zone => zone.Id).Order(StringComparer.Ordinal)]);

    private static readonly Lazy<IReadOnlyList<LocaleChoice>> LocaleList = new(() =>
        [.. CultureInfo.GetCultures(CultureTypes.AllCultures)
            .Where(culture => !string.IsNullOrEmpty(culture.Name))
            .Select(culture => new LocaleChoice(culture.Name, culture.EnglishName))
            .OrderBy(choice => choice.DisplayName, StringComparer.Ordinal)]);

    /// <summary>IANA time zone IDs, sorted.</summary>
    public static IReadOnlyList<string> TimeZones => TimeZoneIds.Value;

    /// <summary>Predefined cultures, sorted by their English name.</summary>
    public static IReadOnlyList<LocaleChoice> Locales => LocaleList.Value;

    /// <summary>The locale names of <see cref="Locales"/>.</summary>
    public static IEnumerable<string> LocaleNames => Locales.Select(choice => choice.Name);

    /// <summary>The time zones containing <paramref name="text"/> (any case); all when it is empty.</summary>
    public static IEnumerable<string> FindTimeZones(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? TimeZones
            : TimeZones.Where(zone => zone.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase));

    // What an option's label (Settings.LocaleOption) puts between the English name and the name.
    private const char LabelSeparator = '\u00B7';

    // What a label puts around the names, so no part of a word.
    private static readonly char[] WordSeparators = [' ', '\u00A0', LabelSeparator, '(', ')', '[', ']'];

    /// <summary>
    /// The locale names for <paramref name="text"/> (any case), in the order of <see cref="Locales"/>; all when it is empty. The
    /// first of these that finds any (so separators only, such as a bracket, list the names that contain them, and all when none does):
    /// <list type="number">
    /// <item>the name or English name contains the text as it stands;</item>
    /// <item>the text is an option's label: its separator, and exactly the words of the English name and the name;</item>
    /// <item>every word of the text is contained in the name or the English name.</item>
    /// </list>
    /// The order matters because the form's Enter takes the first: "german" is also in "Germany".
    /// </summary>
    public static IEnumerable<string> FindLocales(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return LocaleNames;
        }

        var whole = text.Trim();
        var words = Words(whole);
        var found = Matching(choice => Contains(choice, whole));
        if (found.Count == 0 && whole.Contains(LabelSeparator))
        {
            found = Matching(choice => words.SequenceEqual(Words($"{choice.DisplayName} {choice.Name}"), StringComparer.OrdinalIgnoreCase));
        }

        if (found.Count == 0)
        {
            found = Matching(choice => words.All(word => Contains(choice, word)));
        }

        return found;
    }

    private static List<string> Matching(Func<LocaleChoice, bool> matches) =>
        [.. Locales.Where(matches).Select(choice => choice.Name)];

    private static bool Contains(LocaleChoice choice, string part) =>
        choice.Name.Contains(part, StringComparison.OrdinalIgnoreCase)
        || choice.DisplayName.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static string[] Words(string text) => text.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The offered locale named <paramref name="name"/>, or <c>null</c>.</summary>
    public static LocaleChoice? FindLocale(string? name) => Locales.FirstOrDefault(choice => choice.Name == name);
}

/// <summary>One offered locale.</summary>
/// <param name="Name">The BCP 47 name, for example <c>pl-PL</c>.</param>
/// <param name="DisplayName">The English name, for example <c>Polish (Poland)</c>.</param>
public sealed record LocaleChoice(string Name, string DisplayName);
