using System.Collections.Frozen;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Shared.Kernel.Monetary;

/// <summary>
/// A currency and its precision: the number of decimal places an amount may have.
/// </summary>
/// <remarks>
/// The set of currencies is closed: every currency is registered here, so a code can never
/// exist with two different precisions. To support a new currency, add a field and register it.
/// A code is never removed and its precision never changes (plan 2 C28): stored amounts are read strictly, so they would
/// become unreadable. A currency that is no longer published stays registered; its amounts stay correct in their own currency.
/// </remarks>
public sealed record Currency
{
    /// <summary>The largest precision a currency may have (crypto quantities, ARCHITECTURE section 3).</summary>
    public const int MaxDecimalPlaces = 18;

    private const int MinCodeLength = 2;
    private const int MaxCodeLength = 10;

    /// <summary>Polish zloty.</summary>
    public static readonly Currency Pln = new("PLN", 2);

    /// <summary>Euro.</summary>
    public static readonly Currency Eur = new("EUR", 2);

    /// <summary>US dollar.</summary>
    public static readonly Currency Usd = new("USD", 2);

    /// <summary>Czech koruna.</summary>
    public static readonly Currency Czk = new("CZK", 2);

    /// <summary>Danish krone.</summary>
    public static readonly Currency Dkk = new("DKK", 2);

    /// <summary>Hungarian forint.</summary>
    public static readonly Currency Huf = new("HUF", 2);

    /// <summary>Romanian leu.</summary>
    public static readonly Currency Ron = new("RON", 2);

    /// <summary>Swedish krona.</summary>
    public static readonly Currency Sek = new("SEK", 2);

    /// <summary>Pound sterling.</summary>
    public static readonly Currency Gbp = new("GBP", 2);

    /// <summary>Swiss franc.</summary>
    public static readonly Currency Chf = new("CHF", 2);

    /// <summary>Norwegian krone.</summary>
    public static readonly Currency Nok = new("NOK", 2);

    /// <summary>Japanese yen, which has no decimal places.</summary>
    public static readonly Currency Jpy = new("JPY", 0);

    /// <summary>Canadian dollar.</summary>
    public static readonly Currency Cad = new("CAD", 2);

    /// <summary>Australian dollar.</summary>
    public static readonly Currency Aud = new("AUD", 2);

    /// <summary>Chinese yuan (renminbi).</summary>
    public static readonly Currency Cny = new("CNY", 2);

    private static readonly FrozenDictionary<string, Currency> Registered =
        new[] { Pln, Eur, Usd, Czk, Dkk, Huf, Ron, Sek, Gbp, Chf, Nok, Jpy, Cad, Aud, Cny }.ToFrozenDictionary(currency => currency.Code, StringComparer.Ordinal);

    /// <summary>Every registered currency, for example to ask a rate source for all of them.</summary>
    public static IReadOnlyCollection<Currency> All => Registered.Values;

    private Currency(string code, int decimalPlaces)
    {
        if (!IsValidCode(code))
        {
            throw new ArgumentException($"A currency code has {MinCodeLength} to {MaxCodeLength} upper-case letters or digits.", nameof(code));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(decimalPlaces);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(decimalPlaces, MaxDecimalPlaces);

        Code = code;
        DecimalPlaces = decimalPlaces;
    }

    /// <summary>The currency code, for example <c>PLN</c>.</summary>
    public string Code { get; }

    /// <summary>How many decimal places an amount in this currency may have (0 to 18).</summary>
    public int DecimalPlaces { get; }

    /// <summary>
    /// Finds a registered currency by its exact code (upper case, no spaces).
    /// Fails with <see cref="ErrorCodes.CurrencyUnknown"/> for anything else; the code as sent
    /// is the parameter <c>currency</c> (absent when the code is null).
    /// </summary>
    public static Result<Currency> FromCode(string? code)
    {
        if (code is null)
        {
            return Result.Fail<Currency>(AppError.Validation(ErrorCodes.CurrencyUnknown));
        }

        return Registered.TryGetValue(code, out var currency)
            ? Result.Ok(currency)
            : Result.Fail<Currency>(AppError.Validation(ErrorCodes.CurrencyUnknown, ("currency", code)));
    }

    /// <inheritdoc />
    public override string ToString() => Code;

    /// <summary>Creates an unregistered currency. For tests only, to cover every precision.</summary>
    internal static Currency Define(string code, int decimalPlaces) => new(code, decimalPlaces);

    private static bool IsValidCode(string? code) =>
        code is { Length: >= MinCodeLength and <= MaxCodeLength }
        && code.All(character => char.IsAsciiLetterUpper(character) || char.IsAsciiDigit(character));
}
