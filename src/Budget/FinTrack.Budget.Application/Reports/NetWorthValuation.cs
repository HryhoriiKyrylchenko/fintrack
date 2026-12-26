using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Application.Reports;

/// <summary>
/// Net worth per currency and its value in the reporting currency at past points (plan 2 C5, C6), used by the monthly report and the
/// net worth history. Net worth of a currency is the sum of <c>Available</c> over every bucket of it.
/// </summary>
/// <remarks>
/// Conversion asks <see cref="IFxRateProvider.GetRatesOnAsync"/> at most once, only for the days that need a rate and the currencies
/// needed at any of them (never <c>GetRateAsync</c>: a past day must not fall back to the newest rate). A foreign currency whose net
/// worth at a point is exactly zero needs no rate there; with none needing one the point is the reporting currency's own figure. Each
/// currency is converted once, with banker's rounding, and each point is all or nothing: one missing rate leaves that point without an
/// amount, with the provider's reason. Every day is asked for all the needed currencies, so a currency leaves
/// a gap also in a point on a day it was not published, even where it holds nothing: before its first rate (CNY: 13 January 2000) or
/// after its last one (plan 2 C28).
/// </remarks>
internal static class NetWorthValuation
{
    /// <summary>The sum of <c>Available</c> over every bucket of each currency: savings, Unallocated, investment (net invested) and archived buckets.</summary>
    public static Dictionary<Currency, Money> Of(BudgetState state)
    {
        var worth = new Dictionary<Currency, Money>();
        foreach (var balance in state.Balances)
        {
            var available = balance.Available;
            worth[available.Currency] = worth.TryGetValue(available.Currency, out var sum) ? sum + available : available;
        }

        return worth;
    }

    /// <summary>The currency's net worth, zero when it has none.</summary>
    public static Money Worth(IReadOnlyDictionary<Currency, Money> worth, Currency currency) =>
        worth.TryGetValue(currency, out var found) ? found : Money.Zero(currency);

    /// <summary>The reporting currency first, then the others by code.</summary>
    public static IEnumerable<Currency> ReportOrder(this IEnumerable<Currency> currencies, Currency reporting) =>
        currencies
            .OrderBy(currency => currency == reporting ? 0 : 1)
            .ThenBy(currency => currency.Code, StringComparer.Ordinal);

    /// <summary>Converts every point to <paramref name="reporting"/>, one result per point in the order given.</summary>
    public static async Task<IReadOnlyList<ConvertedPoint>> ConvertAsync(
        IReadOnlyList<(DateOnly Day, IReadOnlyDictionary<Currency, Money> Worth)> points,
        Currency reporting,
        IFxRateProvider rates,
        CancellationToken cancellationToken)
    {
        // A currency with exactly zero net worth at a point needs no rate there: only the other foreign currencies are converted.
        var needed = points
            .Select(point => point.Worth.Where(worth => worth.Key != reporting && worth.Value.Amount != 0m).Select(worth => worth.Key).ToList())
            .ToList();
        var days = points.Where((_, index) => needed[index].Count > 0).Select(point => point.Day).ToList();

        IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>? rateSets = null;
        if (days.Count > 0)
        {
            rateSets = await rates.GetRatesOnAsync(days, [reporting, .. needed.SelectMany(currencies => currencies).Distinct()], cancellationToken)
                .ConfigureAwait(false);
        }

        return [.. points.Select((point, index) => ToReporting(point.Day, point.Worth, needed[index], reporting, rateSets))];
    }

    /// <summary>The provider's own code (<c>fx.rate_unavailable</c>); a failure without one is a bug in the provider.</summary>
    public static string ReasonOf(IResultBase failed) =>
        failed.Errors.OfType<AppError>().FirstOrDefault()?.Code
        ?? throw new InvalidOperationException("The exchange rate provider failed without an error code.");

    // Nothing to convert (no foreign currency with a non-zero worth at the point) gives the reporting currency's own figure; otherwise the
    // day's rates, all or nothing.
    private static ConvertedPoint ToReporting(
        DateOnly day,
        IReadOnlyDictionary<Currency, Money> worth,
        List<Currency> foreign,
        Currency reporting,
        IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>? rateSets)
    {
        var own = Worth(worth, reporting);
        if (foreign.Count == 0 || rateSets is null)
        {
            return new ConvertedPoint(new ConvertedTotalDto(own, RateDate: null, UnavailableReason: null), new Dictionary<Currency, ConversionDto>());
        }

        var answer = rateSets[day];
        if (answer.IsFailed)
        {
            return new ConvertedPoint(new ConvertedTotalDto(Amount: null, RateDate: null, ReasonOf(answer)), new Dictionary<Currency, ConversionDto>());
        }

        var conversions = new Dictionary<Currency, ConversionDto>();
        var total = own;
        foreach (var currency in foreign)
        {
            var rate = answer.Value.Rate(currency, reporting);
            var converted = rate.Convert(Worth(worth, currency));
            conversions[currency] = new ConversionDto(converted, rate.Rate, rate.Date);
            total += converted;
        }

        return new ConvertedPoint(new ConvertedTotalDto(total, answer.Value.RateDate, UnavailableReason: null), conversions);
    }
}

/// <summary>A point converted to the reporting currency: its total and the conversion of each foreign currency that was converted.</summary>
internal sealed record ConvertedPoint(ConvertedTotalDto Total, IReadOnlyDictionary<Currency, ConversionDto> Conversions);
