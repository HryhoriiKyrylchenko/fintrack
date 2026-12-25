using System.Globalization;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Formatting;
using FinTrack.Web.Settings;

namespace FinTrack.Web.Tests.Settings;

/// <summary>
/// The app's formatting culture (DESIGN 6 and 7): the words in a date are in the app's language, and
/// everything else (numbers, numeric dates, the first day of the week) follows the owner's locale.
/// </summary>
[Collection(nameof(ProcessCulture))]
public class OwnerCultureTests
{
    private const char Nbsp = '\u00A0';

    // A Friday.
    private static readonly DateOnly Day = new(2026, 12, 25);

    [Theory]
    [InlineData("pl-PL")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("ja-JP")]
    [InlineData("en-US")]
    public void MonthAndDayNames_AreInTheAppsLanguage_WhateverTheLocale(string locale)
    {
        var culture = Culture(locale);

        MonthText.Format(new YearMonth(2026, 11), culture).ShouldBe("November 2026");
        Day.ToString("MMM yy", culture).ShouldBe("Dec 26");
        Day.ToString("ddd, dd MMM", culture).ShouldBe("Fri, 25 Dec");
        Day.ToString("D", culture).ShouldBe("Friday, December 25, 2026");
        Day.ToString("M", culture).ShouldBe("December 25");
        culture.DateTimeFormat.ShortestDayNames.ShouldBe(CultureInfo.GetCultureInfo("en").DateTimeFormat.ShortestDayNames);
    }

    [Fact]
    public void NumbersNumericDatesAndTheWeek_FollowTheLocale()
    {
        var polish = Culture("pl-PL");

        polish.Name.ShouldBe("pl-PL");
        MoneyFormatter.Format(Money.From(1234.56m, Currency.Pln), polish).ShouldBe($"1{Nbsp}234,56{Nbsp}PLN");
        Day.ToString("d", polish).ShouldBe("25.12.2026");
        Day.ToDateTime(new TimeOnly(15, 5)).ToString("g", polish).ShouldBe("25.12.2026 15:05");
        polish.DateTimeFormat.FirstDayOfWeek.ShouldBe(DayOfWeek.Monday);
        Culture("en-US").DateTimeFormat.FirstDayOfWeek.ShouldBe(DayOfWeek.Sunday);
    }

    [Fact]
    public void TheHalfOfTheDay_IsInTheAppsLanguage() =>
        Day.ToDateTime(new TimeOnly(15, 5)).ToString("tt", Culture("ko-KR")).ShouldBe("PM");

    [Fact]
    public void ALocaleOfTheAppsLanguage_KeepsItsOwnForms()
    {
        var british = Culture("en-GB");

        Day.ToString("D", british).ShouldBe(Day.ToString("D", CultureInfo.GetCultureInfo("en-GB")));
        MonthText.Format(new YearMonth(2026, 11), british).ShouldBe("November 2026");
    }

    [Fact]
    public void TheThaiCalendar_HasTheSameMonths_SoItsNamesAreInTheAppsLanguage() =>
        MonthText.Format(new YearMonth(2026, 11), Culture("th-TH")).ShouldBe("November 2569");

    [Fact]
    public void ALocaleWhoseCalendarHasOtherMonths_KeepsItsOwnNames()
    {
        // 25 December 2026 is in the Persian month Dey: calling its tenth month "October" would be a wrong date.
        var persian = Culture("fa-IR");

        persian.DateTimeFormat.Calendar.ShouldBeOfType<PersianCalendar>();
        persian.DateTimeFormat.MonthNames.ShouldBe(CultureInfo.GetCultureInfo("fa-IR").DateTimeFormat.MonthNames);
    }

    [Fact]
    public void EveryOfferedLocale_StillReadsBackItsOwnNumericDate()
    {
        // The date pickers accept a typed date in the short pattern.
        foreach (var name in SettingsChoices.LocaleNames)
        {
            var culture = Culture(name);
            var text = Day.ToString("d", culture);

            DateOnly.TryParseExact(text, "d", culture, DateTimeStyles.None, out var read).ShouldBeTrue($"{name}: {text}");
            read.Month.ShouldBe(Day.Month, name);
            read.Day.ShouldBe(Day.Day, name);
        }
    }

    [Fact]
    public void AnUnknownLocale_HasNoCulture() => OwnerCulture.For("xx-XX").ShouldBeNull();

    [Fact]
    public void ApplyingALocale_FormatsTheWholeAppThisWay()
    {
        var current = CultureInfo.CurrentCulture;
        var ofNewThreads = CultureInfo.DefaultThreadCurrentCulture;
        try
        {
            OwnerCulture.TryApply("pl-PL").ShouldBeTrue();

            foreach (var culture in new[] { CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture.ShouldNotBeNull() })
            {
                culture.Name.ShouldBe("pl-PL");
                MonthText.Format(new YearMonth(2026, 11), culture).ShouldBe("November 2026");
            }
        }
        finally
        {
            CultureInfo.DefaultThreadCurrentCulture = ofNewThreads;
            CultureInfo.CurrentCulture = current;
        }
    }

    private static CultureInfo Culture(string locale) => OwnerCulture.For(locale).ShouldNotBeNull();
}

/// <summary>Runs alone: applying a locale changes the default culture of the whole test process.</summary>
[CollectionDefinition(nameof(ProcessCulture), DisableParallelization = true)]
public sealed class ProcessCulture;
