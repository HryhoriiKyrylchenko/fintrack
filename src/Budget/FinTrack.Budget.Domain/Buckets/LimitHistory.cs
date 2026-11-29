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

    /// <summary>
    /// The day from which a bucket has been at its limit without a break through <paramref name="today"/> (attention kind
    /// <c>LimitReached</c>, plan 1b B19, step 13), or <c>null</c> when it is not at its limit today: no limit in force today, or
    /// <c>NetContributed</c> at the end of today below it.
    /// </summary>
    /// <remarks>
    /// The bucket is at its limit at the end of a day when a limit is in force that day (<see cref="LimitOn"/>: a change counts for
    /// its whole day) and <c>NetContributed</c> after every change dated on or before it is at or above that limit. The result is the
    /// first day D such that this holds at the end of every day from D through today. Only the days on which either history changed
    /// can change it, so only those (dated today or earlier) are looked at, latest first. Entries dated after today are ignored.
    /// </remarks>
    /// <param name="limits">The bucket's limit history, in replay order (by date).</param>
    /// <param name="netContributed">The bucket's <c>NetContributed</c> history, in replay order (by date).</param>
    /// <param name="today">The owner's today.</param>
    /// <param name="currency">The bucket's currency (for <c>NetContributed</c> before any change).</param>
    public static DateOnly? ReachedSince(
        IReadOnlyList<LimitPoint> limits,
        IReadOnlyList<NetContributedPoint> netContributed,
        DateOnly today,
        Currency currency)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(netContributed);

        var changeDays = limits.Select(point => point.From)
            .Concat(netContributed.Select(point => point.On))
            .Where(day => day <= today)
            .Distinct()
            .OrderDescending();

        DateOnly? since = null;
        foreach (var day in changeDays)
        {
            if (LimitOn(limits, day) is not { } limit || NetContributedOn(netContributed, day, currency) < limit)
            {
                break;
            }

            since = day;
        }

        // Nothing changed between the latest change day and today, so the end of today looks like the end of that day.
        return since;
    }

    // NetContributed at the end of "day": the value after the last change dated on or before it, or zero before any.
    private static Money NetContributedOn(IReadOnlyList<NetContributedPoint> history, DateOnly day, Currency currency)
    {
        for (var index = history.Count - 1; index >= 0; index--)
        {
            if (history[index].On <= day)
            {
                return history[index].NetContributed;
            }
        }

        return Money.Zero(currency);
    }
}
