namespace FinTrack.E2E.Tests.Harness;

/// <summary>
/// The invented rates of a run, in units per EUR: on business days only, up to the day the run started. PLN has one value per
/// calendar month, so that a test sees which month's rate was used; the other currencies have one value each.
/// </summary>
/// <param name="today">The day of the run in the owner's time zone.</param>
public sealed class SuiteRates(DateOnly today)
{
    /// <summary>The first day CNY was published.</summary>
    public static readonly DateOnly FirstCnyDay = new(2000, 1, 13);

    private static readonly SortedDictionary<string, decimal> Constant = new(StringComparer.Ordinal)
    {
        ["AUD"] = 1.6000m,
        ["CAD"] = 1.5000m,
        ["CHF"] = 0.9500m,
        ["CNY"] = 7.8000m,
        ["CZK"] = 25.000m,
        ["DKK"] = 7.4600m,
        ["GBP"] = 0.8500m,
        ["HUF"] = 400.00m,
        ["JPY"] = 160.00m,
        ["NOK"] = 11.500m,
        ["RON"] = 5.0000m,
        ["SEK"] = 11.250m,
        ["USD"] = 1.2500m,
    };

    /// <summary>The day of the run: the last one that can have rates.</summary>
    public DateOnly Today { get; } = today;

    /// <summary>The last day on or before <paramref name="date"/> that has rates.</summary>
    public static DateOnly RateDay(DateOnly date) => date.DayOfWeek switch
    {
        DayOfWeek.Saturday => date.AddDays(-1),
        DayOfWeek.Sunday => date.AddDays(-2),
        _ => date,
    };

    /// <summary>
    /// The rate that holds on <paramref name="date"/>, or null when the currency has none. On a weekend it is Friday's, which on the
    /// first days of a month is the month before.
    /// </summary>
    public decimal? RateOn(string code, DateOnly date)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(date, Today);
        if (code == "EUR")
        {
            return 1m;
        }

        return PublishedOn(RateDay(date)).TryGetValue(code, out var rate) ? rate : null;
    }

    /// <summary>What is published on exactly this day, by code: nothing on a weekend or after <see cref="Today"/>.</summary>
    public IReadOnlyDictionary<string, decimal> PublishedOn(DateOnly date)
    {
        var rates = new SortedDictionary<string, decimal>(StringComparer.Ordinal);
        if (date > Today || RateDay(date) != date)
        {
            return rates;
        }

        foreach (var (code, rate) in Constant)
        {
            if (code != "CNY" || date >= FirstCnyDay)
            {
                rates.Add(code, rate);
            }
        }

        rates.Add("PLN", PlnIn(date));
        return rates;
    }

    private decimal PlnIn(DateOnly date) => (((Today.Year - date.Year) * 12) + Today.Month - date.Month) switch
    {
        0 => 4.1000m,
        1 => 4.2000m,
        _ => 4.0000m,
    };
}
