using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Application.Reports;

/// <summary>Which months a plan is listed for in the reports.</summary>
internal static class PlanMonths
{
    /// <summary>Whether the plan covers the month: from its first month through its effective end (open without an end), paused months included.</summary>
    public static bool Covers(Plan plan, YearMonth month) => CoversAny(plan, month, month);

    /// <summary>Whether the plan covers at least one month from <paramref name="from"/> through <paramref name="to"/>.</summary>
    public static bool CoversAny(Plan plan, YearMonth from, YearMonth to)
    {
        var first = from > plan.ValidFrom ? from : plan.ValidFrom;
        return first <= to && (PlanSchedule.EffectiveEnd(plan) is not { } last || first <= last);
    }
}
