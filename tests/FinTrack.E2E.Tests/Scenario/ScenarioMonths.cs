using System.Globalization;

namespace FinTrack.E2E.Tests.Scenario;

/// <summary>A calendar month of the scenario.</summary>
public sealed record ScenarioMonth(int Year, int Month)
{
    /// <summary>The month a date is in.</summary>
    public static ScenarioMonth Of(DateOnly date) => new(date.Year, date.Month);

    /// <summary>The day <paramref name="day"/> of the month.</summary>
    public DateOnly Day(int day) => new(Year, Month, day);

    /// <summary>The 1st.</summary>
    public DateOnly First => Day(1);

    /// <summary>The last day.</summary>
    public DateOnly Last => Day(DateTime.DaysInMonth(Year, Month));

    /// <summary>The month <paramref name="months"/> later (earlier when negative).</summary>
    public ScenarioMonth Plus(int months) => Of(First.AddMonths(months));

    /// <summary>The month as the app writes it, "October 2026": pl-PL formats, with English names.</summary>
    public string Name => First.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
}

/// <summary>
/// M, M-1 and M-2 and the days of the rows of scenario.md, all from one "today" in Europe/Warsaw, taken once when the run starts
/// (<c>AppFixture.Rates.Today</c>). The app reads "today" again on every page, so a run that crosses midnight is refused with that
/// reason (<see cref="RequireSameDay"/>) and not left to fail on a figure.
/// </summary>
public sealed class ScenarioMonths(DateOnly today)
{
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");

    /// <summary>The day of the run.</summary>
    public DateOnly Today { get; } = today;

    /// <summary>M, the month of the run.</summary>
    public ScenarioMonth M { get; } = ScenarioMonth.Of(today);

    /// <summary>M-1.</summary>
    public ScenarioMonth M1 => M.Plus(-1);

    /// <summary>M-2.</summary>
    public ScenarioMonth M2 => M.Plus(-2);

    /// <summary>A date as the pages write it: <c>dd.MM.yyyy</c>.</summary>
    public static string Text(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>The day it is in Warsaw at <paramref name="now"/>.</summary>
    public static DateOnly DayInWarsaw(DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Warsaw).DateTime);

    /// <summary>Fails when it is no longer <see cref="Today"/> in Warsaw.</summary>
    public void RequireSameDay(DateTimeOffset now)
    {
        var day = DayInWarsaw(now);
        if (day != Today)
        {
            throw new InvalidOperationException(
                $"The run crossed midnight in Europe/Warsaw: it started on {Text(Today)} and it is now {Text(day)}. The figures belong to the first day; run it again.");
        }
    }
}
