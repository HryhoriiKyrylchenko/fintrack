using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Web.Formatting;

/// <summary>
/// The currencies every screen offers, in one order (plan 2 C28): PLN, EUR, USD, then by code. It holds every registered currency
/// (<see cref="Currency.All"/>, which has no order of its own); a test keeps the two in step, and requires a <c>Currency.&lt;code&gt;</c>
/// text for each.
/// </summary>
public static class CurrencyChoices
{
    /// <summary>The currencies, in the order the lists show them.</summary>
    public static IReadOnlyList<Currency> All { get; } =
    [
        Currency.Pln, Currency.Eur, Currency.Usd,
        Currency.Aud, Currency.Cad, Currency.Chf, Currency.Cny, Currency.Czk, Currency.Dkk,
        Currency.Gbp, Currency.Huf, Currency.Jpy, Currency.Nok, Currency.Ron, Currency.Sek,
    ];
}
