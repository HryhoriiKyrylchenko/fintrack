using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Shared.Kernel.Monetary;

/// <summary>
/// Fiat exchange rates for totals across currencies (ARCHITECTURE 3, plan 1a D8, plan 2 C5). Declared
/// here because every context needs it; implemented in <c>FinTrack.Shared.Infrastructure</c>.
/// Never called from Domain.
/// </summary>
public interface IFxRateProvider
{
    /// <summary>
    /// The newest rate from <paramref name="from"/> to <paramref name="to"/>, for current totals: one fetched
    /// today, a fresh one from the source, or, when the source cannot be reached, the newest stored one; its
    /// <see cref="FxRate.Date"/> says which day it is for. Fails with <c>Unavailable</c>
    /// <see cref="ErrorCodes.FxRateUnavailable"/> when there is none at all, or when the newest rates do not
    /// hold one of the two currencies (the source no longer publishes it, plan 2 C28): an older rate of it is
    /// not used, and the other currencies are not affected. Never fails because the source is down while the
    /// newest stored rates hold both.
    /// </summary>
    Task<Result<FxRate>> GetRateAsync(Currency from, Currency to, CancellationToken cancellationToken);

    /// <summary>
    /// The rates in force on each of <paramref name="dates"/> between <paramref name="currencies"/>, for
    /// figures of past days (plan 2 C5): one entry per distinct date, each either the rates published for
    /// the newest rate date on or before it (<see cref="FxRatesOn.RateDate"/>) or a gap.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>A rate is never invented (ARCHITECTURE 13.4): there is no fallback to a later rate or to
    /// the newest stored one. A date whose rate is not known and cannot be had (the source is down, too slow
    /// or answers wrongly) is a gap: <c>Unavailable</c> <see cref="ErrorCodes.FxRateUnavailable"/>. The other
    /// dates are still answered.</description></item>
    /// <item><description>All or nothing per date: when any asked currency has no rate on a date, that date is a gap.</description></item>
    /// <item><description>Fewer than two distinct currencies: every date is answered with identity rates, without a
    /// lookup, and its <see cref="FxRatesOn.RateDate"/> is the date itself.</description></item>
    /// <item><description>No dates: an empty answer, without a lookup.</description></item>
    /// <item><description>However many dates are asked, the source is asked at most once per call.</description></item>
    /// <item><description>The caller's cancellation is passed on (<see cref="OperationCanceledException"/>), never a gap.</description></item>
    /// </list>
    /// </remarks>
    Task<IReadOnlyDictionary<DateOnly, Result<FxRatesOn>>> GetRatesOnAsync(
        IReadOnlyCollection<DateOnly> dates,
        IReadOnlyCollection<Currency> currencies,
        CancellationToken cancellationToken);
}
