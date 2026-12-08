using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Infrastructure.IntegrationTests;

/// <summary>
/// The exchange rates of the Budget integration tests, without network or database: EUR and PLN only (an
/// invented rate); every other currency or pair fails with <c>fx.rate_unavailable</c>, as the real provider does when
/// it has nothing stored. The provider itself is tested in the shared infrastructure tests.
/// </summary>
internal sealed class FixedFxRates : IFxRateProvider
{
    public static readonly FxRate EurToPln = new(Currency.Eur, Currency.Pln, 4.2735m, new DateOnly(2026, 1, 14));

    public static readonly FixedFxRates Instance = new();

    private FixedFxRates()
    {
    }

    public Task<Result<FxRate>> GetRateAsync(Currency from, Currency to, CancellationToken cancellationToken) =>
        Task.FromResult(from == EurToPln.From && to == EurToPln.To
            ? Result.Ok(EurToPln)
            : Result.Fail<FxRate>(AppError.Unavailable(ErrorCodes.FxRateUnavailable)));

    // Every date is answered from the same invented EUR to PLN rate, published for the date itself (no weekends, no gaps). Only EUR and PLN are
    // known: a set with any other currency is a gap on every date. Fewer than two distinct currencies: identity, without a lookup.
    public Task<IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>> GetRatesOnAsync(
        IReadOnlyCollection<DateOnly> dates,
        IReadOnlyCollection<Currency> currencies,
        CancellationToken cancellationToken)
    {
        var distinctDates = dates.Distinct().ToList();
        var distinctCurrencies = currencies.Distinct().ToList();

        var units = new Dictionary<Currency, decimal> { [EurToPln.From] = 1m, [EurToPln.To] = EurToPln.Rate };
        var answer = new Dictionary<DateOnly, Result<FxRatesOn>>();
        foreach (var date in distinctDates)
        {
            answer[date] = distinctCurrencies.Count < 2
                ? Result.Ok(new FxRatesOn(date, date, distinctCurrencies.ToDictionary(currency => currency, _ => 1m)))
                : distinctCurrencies.All(units.ContainsKey)
                    ? Result.Ok(new FxRatesOn(date, date, distinctCurrencies.ToDictionary(currency => currency, currency => units[currency])))
                    : Result.Fail<FxRatesOn>(AppError.Unavailable(ErrorCodes.FxRateUnavailable));
        }

        return Task.FromResult<IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>>(answer);
    }
}
