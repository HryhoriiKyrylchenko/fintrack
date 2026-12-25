using System.Globalization;

namespace FinTrack.Web.Settings;

/// <summary>
/// The app's formatting culture: numbers, money and numeric dates follow the owner's locale, while the words in
/// a date (month and day names) are in the app's language, like every other text (DESIGN 6 and 7). Only the
/// formatting culture changes, never the UI culture of the resource files.
/// </summary>
public static class OwnerCulture
{
    /// <summary>The language of the texts in the resource files. English only for now (DESIGN 7).</summary>
    private const string AppLanguage = "en";

    /// <summary>
    /// Makes the culture of <paramref name="locale"/> (<see cref="For"/>) the formatting culture of the app.
    /// Returns <c>false</c> and changes nothing when the culture data is not available here.
    /// </summary>
    public static bool TryApply(string locale)
    {
        if (For(locale) is not { } culture)
        {
            return false;
        }

        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentCulture = culture;
        return true;
    }

    /// <summary>
    /// The formatting culture for <paramref name="locale"/>, with the date words of the app's language;
    /// <c>null</c> when the locale is not known here.
    /// </summary>
    public static CultureInfo? For(string locale)
    {
        CultureInfo regional;
        try
        {
            regional = CultureInfo.GetCultureInfo(locale, predefinedOnly: true);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }

        // A locale of the app's language already has the right words, in its own regional form ("25 December 2026" in en-GB).
        // A calendar with other months (Persian, Islamic) keeps its own names: "October" would name the wrong month there.
        if (regional.TwoLetterISOLanguageName == AppLanguage || !HasGregorianMonths(regional.DateTimeFormat.Calendar))
        {
            return regional;
        }

        var culture = (CultureInfo)regional.Clone();
        UseWordsOf(CultureInfo.GetCultureInfo(AppLanguage).DateTimeFormat, culture.DateTimeFormat);
        return CultureInfo.ReadOnly(culture);
    }

    // The patterns that spell a month out go with the names, because they hold words and word order too ("de" in Spanish).
    // The short date and time patterns stay the locale's.
    private static void UseWordsOf(DateTimeFormatInfo language, DateTimeFormatInfo format)
    {
        format.MonthNames = language.MonthNames;
        format.MonthGenitiveNames = language.MonthGenitiveNames;
        format.AbbreviatedMonthNames = language.AbbreviatedMonthNames;
        format.AbbreviatedMonthGenitiveNames = language.AbbreviatedMonthGenitiveNames;
        format.DayNames = language.DayNames;
        format.AbbreviatedDayNames = language.AbbreviatedDayNames;
        format.ShortestDayNames = language.ShortestDayNames;
        format.AMDesignator = language.AMDesignator;
        format.PMDesignator = language.PMDesignator;
        format.YearMonthPattern = language.YearMonthPattern;
        format.MonthDayPattern = language.MonthDayPattern;
        format.LongDatePattern = language.LongDatePattern;
    }

    // The Thai calendar counts the years differently but has the same months.
    private static bool HasGregorianMonths(Calendar calendar) => calendar is GregorianCalendar or ThaiBuddhistCalendar;
}

/// <summary>The browser's own time zone and language, read before the owner's locale is applied; the first-run form starts from them.</summary>
/// <param name="TimeZone">The browser's time zone (IANA ID).</param>
/// <param name="Locale">The browser's preferred language, for example <c>pl-PL</c>.</param>
public sealed record BrowserDefaults(string TimeZone, string Locale);
