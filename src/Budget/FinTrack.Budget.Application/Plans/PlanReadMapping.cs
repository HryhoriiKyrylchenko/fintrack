using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using Model = FinTrack.Budget.Domain.Plans;

namespace FinTrack.Budget.Application.Plans;

/// <summary>Builds the V1 plan DTOs (plan 1b B19) from the replayed state, field by field.</summary>
internal static class PlanReadMapping
{
    /// <summary>The summary of <paramref name="plan"/> as it stands in the state's current month.</summary>
    public static PlanDto ToDto(Model.Plan plan, BudgetState state)
    {
        var standing = state.StandingOf(plan);
        return new PlanDto(
            plan.PlanId.Value,
            plan.BucketId.Value,
            AmountNow(plan, state.CurrentMonth),
            plan.ValidFrom,
            plan.ValidTo,
            standing.EffectiveEnd,
            PlanContractMapping.ToContract(standing.Status),
            standing.DueNow,
            standing.Shortfall,
            standing.Prepaid,
            CurrentPause(plan, state.CurrentMonth));
    }

    /// <summary>The detail of <paramref name="plan"/>: its summary, versions, pauses and period table.</summary>
    public static PlanDetailDto ToDetail(Model.Plan plan, BudgetState state)
    {
        var summary = ToDto(plan, state);
        return new PlanDetailDto(
            summary.Id,
            summary.BucketId,
            summary.Amount,
            summary.ValidFrom,
            summary.ValidTo,
            summary.EffectiveEnd,
            summary.Status,
            summary.DueNow,
            summary.Shortfall,
            summary.Prepaid,
            summary.CurrentPause,
            [.. plan.Versions.Select((version, index) => new PlanVersionDto(
                version.EntryId.Value, version.From, version.Amount, IsSupersededInSameMonth(plan.Versions, index)))],
            [.. plan.Pauses.Select(ToDto)],
            [.. Model.PlanSchedule.Periods(plan, state.CurrentMonth).Select(row =>
                new PlanPeriodDto(row.Month, row.Accrued, row.Settled, PlanContractMapping.ToContract(row.State), row.Waived))]);
    }

    // The version in force in the current month, or the first one when the plan starts later (as the repayment plan of a loan).
    private static Money AmountNow(Model.Plan plan, YearMonth currentMonth) =>
        plan.AmountIn(currentMonth < plan.ValidFrom ? plan.ValidFrom : currentMonth);

    // Of versions that start in the same month, the last in replay order is in force (Plan.AmountIn); the earlier ones never apply.
    private static bool IsSupersededInSameMonth(IReadOnlyList<Model.PlanVersion> versions, int index) =>
        versions.Skip(index + 1).Any(later => later.From == versions[index].From);

    private static PlanPauseDto? CurrentPause(Model.Plan plan, YearMonth currentMonth) =>
        plan.PauseIn(currentMonth) is { } pause ? ToDto(pause) : null;

    private static PlanPauseDto ToDto(Model.PlanPause pause) =>
        new(pause.PauseId.Value, pause.From, pause.To, PlanContractMapping.ToContract(pause.Mode));
}
