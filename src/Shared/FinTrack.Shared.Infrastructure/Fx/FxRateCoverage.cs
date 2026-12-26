namespace FinTrack.Shared.Infrastructure.Fx;

/// <summary>A stored rate set as the coverage rule sees it: its rate date and the UTC day it was fetched on.</summary>
/// <param name="Date">The rate date.</param>
/// <param name="FetchedOn">The UTC day of its <c>fetchedAt</c>.</param>
internal readonly record struct StoredRateDate(DateOnly Date, DateOnly FetchedOn);

/// <summary>A recorded range: every rate published from <paramref name="From"/> through <paramref name="To"/> is stored.</summary>
/// <param name="From">The first day of the range.</param>
/// <param name="To">The last day of the range; not before <paramref name="From"/>.</param>
internal readonly record struct RecordedRange(DateOnly From, DateOnly To);

/// <summary>
/// Which stored rate set answers an asked date, without inventing one (plan 2 C5, rule settled with the
/// developer on 7 Dec 2026). Pure: it sees only rate dates, fetch days, recorded ranges and today.
/// </summary>
/// <remarks>
/// <para>"Today" is the UTC day of the clock: rates have no owner, so no owner's time zone.</para>
/// <para>A date D before today is covered when</para>
/// <list type="bullet">
/// <item><description>a set dated exactly D is stored (it is D's own rate and final, whoever stored it); or</description></item>
/// <item><description>S, the newest stored set dated before D, is at most <see cref="MaxDaysWithoutPublication"/>
/// days before D, and the recorded ranges together contain every day from S's date through D (so nothing was
/// published after S up to D). The answer is S.</description></item>
/// </list>
/// <para>
/// A date D on or after today is never covered by a range, because today's rate may not be published yet.
/// It is answered as the current rule does, without its newest-stored fallback: N, the set with the newest
/// rate date, answers D when it was fetched today, is not after D and at most
/// <see cref="MaxDaysWithoutPublication"/> days before it.
/// </para>
/// <para>Anything else is not covered: the caller fetches it, or it is a gap.</para>
/// <para>
/// The rule picks the day, the same for every currency. Whether that day's set also settles the asked currencies
/// (<see cref="FxRateSet.Knows"/>) is the caller's to say; <see cref="FetchFrom"/> joins the two (plan 2 C28).
/// </para>
/// </remarks>
internal static class FxRateCoverage
{
    /// <summary>The longest run of days without publication an answer may bridge (weekends, holidays, Easter).</summary>
    public const int MaxDaysWithoutPublication = 7;

    /// <summary>
    /// The rate date of the stored set that answers <paramref name="date"/>, or <c>null</c> when the date is not covered.
    /// </summary>
    public static DateOnly? RateDateFor(
        DateOnly date,
        DateOnly today,
        IReadOnlyCollection<StoredRateDate> sets,
        IReadOnlyCollection<RecordedRange> ranges)
    {
        ArgumentNullException.ThrowIfNull(sets);
        ArgumentNullException.ThrowIfNull(ranges);

        return date < today ? PastRateDate(date, sets, ranges) : CurrentRateDate(date, today, sets);
    }

    /// <summary>
    /// Whether <paramref name="date"/> can be covered at all on <paramref name="today"/>: not when it is more than
    /// <see cref="MaxDaysWithoutPublication"/> days after today, because no rate date is after today. Such a date is a
    /// gap without asking the source.
    /// </summary>
    public static bool CanBeCovered(DateOnly date, DateOnly today) => DaysBetween(today, date) <= MaxDaysWithoutPublication;

    /// <summary>
    /// The day a fetch has to start from to answer <paramref name="date"/>, or <c>null</c> when a fetch is not needed or
    /// cannot help. A date that is not covered is asked from itself (from today when it is later: the source has nothing
    /// after today). A covered date whose set does not settle every asked currency (<paramref name="settlesCurrencies"/>,
    /// given the set's rate date) is asked from that set's rate date, so the answer holds the day that lacks them.
    /// </summary>
    public static DateOnly? FetchFrom(
        DateOnly date,
        DateOnly today,
        IReadOnlyCollection<StoredRateDate> sets,
        IReadOnlyCollection<RecordedRange> ranges,
        Func<DateOnly, bool> settlesCurrencies)
    {
        ArgumentNullException.ThrowIfNull(settlesCurrencies);

        if (RateDateFor(date, today, sets, ranges) is { } rateDate)
        {
            return settlesCurrencies(rateDate) ? null : rateDate;
        }

        if (!CanBeCovered(date, today))
        {
            return null;
        }

        return date < today ? date : today;
    }

    /// <summary>
    /// The range a fetch of <c>{start}..<paramref name="requestedEnd"/></c> on <paramref name="today"/> may record when its
    /// answer runs from <paramref name="firstReturned"/> to <paramref name="lastReturned"/>. It starts at the first day and
    /// ends at the last returned day, extended over the run of Saturdays and Sundays directly after it; a weekday ends
    /// the run, because a missing weekday may be a holiday or the source being late, and only a holiday has no rate.
    /// It never ends after the requested end or after the day before today (today's rate may still be published
    /// later); <c>null</c> when empty.
    /// </summary>
    public static RecordedRange? RangeOf(DateOnly firstReturned, DateOnly lastReturned, DateOnly requestedEnd, DateOnly today)
    {
        var yesterday = today.AddDays(-1);
        var end = requestedEnd < yesterday ? requestedEnd : yesterday;
        var to = lastReturned < end ? WeekendRunAfter(lastReturned, end) : end;

        return to < firstReturned ? null : new RecordedRange(firstReturned, to);
    }

    /// <summary>Whether the union of <paramref name="ranges"/> contains every day from <paramref name="first"/> through <paramref name="last"/>.</summary>
    public static bool Contains(IReadOnlyCollection<RecordedRange> ranges, DateOnly first, DateOnly last)
    {
        ArgumentNullException.ThrowIfNull(ranges);

        return RangesContain(ranges, first, last);
    }

    // The last day of the run of Saturdays and Sundays directly after the given day, at most the end; the day itself
    // when the next day is a weekday or after the end.
    private static DateOnly WeekendRunAfter(DateOnly day, DateOnly end)
    {
        var last = day;
        for (var next = day.AddDays(1); next <= end && next.DayOfWeek is (DayOfWeek.Saturday or DayOfWeek.Sunday); next = next.AddDays(1))
        {
            last = next;
        }

        return last;
    }

    private static DateOnly? PastRateDate(DateOnly date, IReadOnlyCollection<StoredRateDate> sets, IReadOnlyCollection<RecordedRange> ranges)
    {
        StoredRateDate? newestBefore = null;
        foreach (var set in sets)
        {
            if (set.Date == date)
            {
                return date;
            }

            if (set.Date < date && (newestBefore is null || set.Date > newestBefore.Value.Date))
            {
                newestBefore = set;
            }
        }

        if (newestBefore is not { } previous || DaysBetween(previous.Date, date) > MaxDaysWithoutPublication)
        {
            return null;
        }

        return RangesContain(ranges, previous.Date, date) ? previous.Date : null;
    }

    private static DateOnly? CurrentRateDate(DateOnly date, DateOnly today, IReadOnlyCollection<StoredRateDate> sets)
    {
        if (sets.Count == 0)
        {
            return null;
        }

        var newest = sets.MaxBy(set => set.Date);
        return newest.FetchedOn == today
            && newest.Date <= date
            && DaysBetween(newest.Date, date) <= MaxDaysWithoutPublication
                ? newest.Date
                : null;
    }

    // Whether the union of the ranges contains every day from first through last.
    private static bool RangesContain(IReadOnlyCollection<RecordedRange> ranges, DateOnly first, DateOnly last)
    {
        var next = first;
        foreach (var range in ranges.OrderBy(range => range.From))
        {
            if (range.From > next)
            {
                return false;
            }

            if (range.To >= next)
            {
                if (range.To >= last)
                {
                    return true;
                }

                next = range.To.AddDays(1);
            }
        }

        return false;
    }

    private static int DaysBetween(DateOnly earlier, DateOnly later) => later.DayNumber - earlier.DayNumber;
}
