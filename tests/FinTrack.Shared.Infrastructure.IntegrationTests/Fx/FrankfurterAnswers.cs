using System.Globalization;
using MongoDB.Bson;

namespace FinTrack.Shared.Infrastructure.IntegrationTests.Fx;

/// <summary>
/// Frankfurter's answers with a rate for every quoted currency, as the real source sends them. All rates are invented; a test
/// names only those it is about, and <c>null</c> leaves a currency out of the answer.
/// </summary>
internal static class FrankfurterAnswers
{
    /// <summary>The codes of every request, written out here so that a change of the registered currencies shows in the tests.</summary>
    public const string Symbols = "AUD,CAD,CHF,CNY,CZK,DKK,GBP,HUF,JPY,NOK,PLN,RON,SEK,USD";

    private static readonly Dictionary<string, decimal> Defaults = new(StringComparer.Ordinal)
    {
        ["AUD"] = 1.6543m,
        ["CAD"] = 1.5432m,
        ["CHF"] = 0.9321m,
        ["CNY"] = 7.8765m,
        ["CZK"] = 25.123m,
        ["DKK"] = 7.4601m,
        ["GBP"] = 0.8456m,
        ["HUF"] = 395.12m,
        ["JPY"] = 161.23m,
        ["NOK"] = 11.765m,
        ["PLN"] = 4.2468m,
        ["RON"] = 4.9765m,
        ["SEK"] = 11.432m,
        ["USD"] = 1.0864m,
    };

    /// <summary>The rates that a test does not name, as they would look in a log line.</summary>
    public static IReadOnlyList<string> RateTexts { get; } = [.. Defaults.Values.Select(rate => rate.ToString(CultureInfo.InvariantCulture))];

    /// <summary>The codes of <see cref="Symbols"/> without <paramref name="leftOut"/>, in order.</summary>
    public static IEnumerable<string> CodesWithout(params string[] leftOut) => Symbols.Split(',').Except(leftOut);

    /// <summary>The rates of one day by code, in code order.</summary>
    public static Dictionary<string, decimal> Rates(params (string Code, decimal? Rate)[] named)
    {
        var rates = new SortedDictionary<string, decimal>(Defaults, StringComparer.Ordinal);
        foreach (var (code, rate) in named)
        {
            if (rate is { } value)
            {
                rates[code] = value;
            }
            else
            {
                rates.Remove(code);
            }
        }

        return new Dictionary<string, decimal>(rates, StringComparer.Ordinal);
    }

    /// <summary>The same rates as they are stored.</summary>
    public static BsonDocument Stored(params (string Code, decimal? Rate)[] named) =>
        new(Rates(named).Select(rate => new BsonElement(rate.Key, new BsonDecimal128(rate.Value))));

    /// <summary>An answer to a request for the latest rates.</summary>
    public static string Latest(string date, params (string Code, decimal? Rate)[] named) =>
        $$"""{"amount":1.0,"base":"EUR","date":"{{date}}","rates":{{Json(named)}}}""";

    /// <summary>An answer to a request for a time series.</summary>
    public static string Series(params (string Date, (string Code, decimal? Rate)[] Named)[] days) =>
        "{\"amount\":1.0,\"base\":\"EUR\",\"rates\":{" + string.Join(',', days.Select(day => $"\"{day.Date}\":{Json(day.Named)}")) + "}}";

    private static string Json((string Code, decimal? Rate)[] named) =>
        "{" + string.Join(',', Rates(named).Select(rate => string.Create(CultureInfo.InvariantCulture, $"\"{rate.Key}\":{rate.Value}"))) + "}";
}
