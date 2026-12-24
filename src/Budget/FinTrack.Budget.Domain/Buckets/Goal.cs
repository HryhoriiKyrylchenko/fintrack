using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Buckets;

/// <summary>
/// Where a bucket's goal stands (plan 2 C16): computed from the replayed state, never stored. The goal's amount is the bucket's limit.
/// </summary>
/// <param name="TargetMonth">The month by which the limit is to be reached.</param>
/// <param name="RequiredMonthly">What to add each month, the current one included (<see cref="Goal.RequiredMonthly"/>).</param>
/// <param name="ForecastMonth">The month the plans reach the limit (<c>PlanSchedule.FirstMonthReaching</c>), or <c>null</c>.</param>
public sealed record GoalStanding(YearMonth TargetMonth, Money? RequiredMonthly, YearMonth? ForecastMonth);

/// <summary>The arithmetic of a goal that does not depend on plans (plan 2 C16).</summary>
public static class Goal
{
    /// <summary>
    /// What to add in each month from <paramref name="currentMonth"/> through <paramref name="targetMonth"/>, both included, to reach
    /// <paramref name="limit"/>: what is missing divided by the number of months, rounded up to the minor unit. Zero when the limit is
    /// reached, also after the target month. <c>null</c> without a limit, or when the target month has passed and the limit is not reached.
    /// </summary>
    public static Money? RequiredMonthly(Money? limit, Money netContributed, YearMonth targetMonth, YearMonth currentMonth)
    {
        ArgumentNullException.ThrowIfNull(netContributed);
        if (limit is null)
        {
            return null;
        }

        if (netContributed >= limit)
        {
            return Money.Zero(limit.Currency);
        }

        if (targetMonth < currentMonth)
        {
            return null;
        }

        // Exact: the rest is taken off first, so the division has nothing to round.
        var remaining = (limit - netContributed).Amount;
        var months = YearMonth.MonthsBetween(currentMonth, targetMonth) + 1;
        var unit = new decimal(1, 0, 0, false, (byte)limit.Currency.DecimalPlaces);
        var rest = remaining % (months * unit);
        var share = (remaining - rest) / months;
        return Money.From(rest > 0m ? share + unit : share, limit.Currency);
    }
}
