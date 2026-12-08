namespace FinTrack.Shared.Kernel.Monetary;

/// <summary>
/// The exchange rates in force on one asked <see cref="Date"/>, between the currencies that were asked
/// for (ARCHITECTURE 3, "Historical rates"; plan 2 C5). Each rate comes from the rates published for
/// <see cref="RateDate"/>, the newest publication on or before <see cref="Date"/>; a rate is never
/// invented, and every converted figure shows its rate date (13.4).
/// </summary>
/// <remarks>
/// The rates are held as units of each currency per unit of one common reference currency (EUR for
/// Frankfurter). <see cref="Rate"/> crosses two of them as the unrounded quotient, as
/// <see cref="IFxRateProvider.GetRateAsync"/> does; rounding happens once, in <see cref="FxRate.Convert"/>.
/// </remarks>
public sealed class FxRatesOn
{
    private readonly Dictionary<Currency, decimal> unitsPerReference;

    /// <summary>
    /// The rates on <paramref name="date"/>, published for <paramref name="rateDate"/>;
    /// <paramref name="unitsPerReference"/> holds every asked currency with its units per unit of the
    /// common reference currency.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The rate date is after the asked date (that would be a later rate standing in for an earlier day),
    /// or a rate is zero or negative.
    /// </exception>
    public FxRatesOn(DateOnly date, DateOnly rateDate, IReadOnlyDictionary<Currency, decimal> unitsPerReference)
    {
        ArgumentNullException.ThrowIfNull(unitsPerReference);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rateDate, date);

        this.unitsPerReference = [];
        foreach (var (currency, units) in unitsPerReference)
        {
            ArgumentNullException.ThrowIfNull(currency);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(units);
            this.unitsPerReference.Add(currency, units);
        }

        Date = date;
        RateDate = rateDate;
    }

    /// <summary>The day that was asked for.</summary>
    public DateOnly Date { get; }

    /// <summary>
    /// The day the rates were published for: <see cref="Date"/> itself, or the last publication before it
    /// (weekends and holidays). Never after <see cref="Date"/>.
    /// </summary>
    public DateOnly RateDate { get; }

    /// <summary>The currencies these rates are for: the ones that were asked for.</summary>
    public IReadOnlyCollection<Currency> Currencies => unitsPerReference.Keys;

    /// <summary>
    /// The rate from <paramref name="from"/> to <paramref name="to"/>, dated <see cref="RateDate"/>: 1 for the
    /// same currency, otherwise the unrounded quotient of the two rates against the reference currency.
    /// </summary>
    /// <exception cref="ArgumentException">A currency was not asked for (a bug).</exception>
    public FxRate Rate(Currency from, Currency to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        var fromUnits = UnitsOf(from, nameof(from));
        var toUnits = UnitsOf(to, nameof(to));

        return new FxRate(from, to, from == to ? 1m : toUnits / fromUnits, RateDate);
    }

    private decimal UnitsOf(Currency currency, string parameterName) =>
        unitsPerReference.TryGetValue(currency, out var units)
            ? units
            : throw new ArgumentException($"The rates on {Date:yyyy-MM-dd} were not asked for {currency.Code}.", parameterName);
}
