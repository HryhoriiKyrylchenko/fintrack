using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Domain.Buckets;

/// <summary>One effective <c>LimitChanged</c> of a bucket as replayed (plan 1b B12).</summary>
/// <param name="From">Its date: the limit applies from this day on, the whole day.</param>
/// <param name="Limit">The limit, or <c>null</c> when the change removed it.</param>
public sealed record LimitPoint(DateOnly From, Money? Limit);

/// <summary>A bucket's <c>NetContributed</c> right after an entry changed it.</summary>
/// <param name="On">The entry's date.</param>
/// <param name="NetContributed">The bucket's <c>NetContributed</c> after it.</param>
public sealed record NetContributedPoint(DateOnly On, Money NetContributed);

/// <summary>Reads a bucket's limit and <c>NetContributed</c> histories, each in replay order (so by date, oldest first).</summary>
public static class LimitHistory
{
    /// <summary>
    /// The limit in force on <paramref name="day"/>: the latest change dated on or before it, the later in replay order of several
    /// dated the same day; <c>null</c> when there is none or it removed the limit.
    /// </summary>
    public static Money? LimitOn(IReadOnlyList<LimitPoint> history, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(history);
        for (var index = history.Count - 1; index >= 0; index--)
        {
            if (history[index].From <= day)
            {
                return history[index].Limit;
            }
        }

        return null;
    }

    /// <summary>
    /// The bucket's <c>NetContributed</c> at the end of the day before <paramref name="day"/>: the value after the last change dated
    /// before it, or zero in <paramref name="currency"/> before any.
    /// </summary>
    public static Money NetContributedBefore(IReadOnlyList<NetContributedPoint> history, DateOnly day, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(history);
        for (var index = history.Count - 1; index >= 0; index--)
        {
            if (history[index].On < day)
            {
                return history[index].NetContributed;
            }
        }

        return Money.Zero(currency);
    }
}
