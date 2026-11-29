using Contract = FinTrack.Budget.Contracts.V1.Plans;
using Model = FinTrack.Budget.Domain.Plans;

namespace FinTrack.Budget.Application.Plans;

/// <summary>Converts the plan enums between the V1 contract and the domain, member by member (an unknown one throws, a bug).</summary>
internal static class PlanContractMapping
{
    /// <summary>The domain's copy of <paramref name="mode"/>.</summary>
    public static Model.PauseMode ToDomain(Contract.PauseMode mode) => mode switch
    {
        Contract.PauseMode.Shift => Model.PauseMode.Shift,
        Contract.PauseMode.Skip => Model.PauseMode.Skip,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown pause mode."),
    };

    /// <summary>The contract's copy of <paramref name="mode"/>.</summary>
    public static Contract.PauseMode ToContract(Model.PauseMode mode) => mode switch
    {
        Model.PauseMode.Shift => Contract.PauseMode.Shift,
        Model.PauseMode.Skip => Contract.PauseMode.Skip,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown pause mode."),
    };

    /// <summary>The contract's copy of <paramref name="status"/>.</summary>
    public static Contract.PlanStatus ToContract(Model.PlanStatus status) => status switch
    {
        Model.PlanStatus.Active => Contract.PlanStatus.Active,
        Model.PlanStatus.Paused => Contract.PlanStatus.Paused,
        Model.PlanStatus.Ended => Contract.PlanStatus.Ended,
        Model.PlanStatus.LimitReached => Contract.PlanStatus.LimitReached,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown plan status."),
    };

    /// <summary>The contract's copy of <paramref name="state"/>.</summary>
    public static Contract.PlanPeriodState ToContract(Model.PlanPeriodState state) => state switch
    {
        Model.PlanPeriodState.Paid => Contract.PlanPeriodState.Paid,
        Model.PlanPeriodState.PartlyPaid => Contract.PlanPeriodState.PartlyPaid,
        Model.PlanPeriodState.Unpaid => Contract.PlanPeriodState.Unpaid,
        Model.PlanPeriodState.Waived => Contract.PlanPeriodState.Waived,
        Model.PlanPeriodState.Paused => Contract.PlanPeriodState.Paused,
        Model.PlanPeriodState.Skipped => Contract.PlanPeriodState.Skipped,
        Model.PlanPeriodState.CappedByLimit => Contract.PlanPeriodState.CappedByLimit,
        Model.PlanPeriodState.Future => Contract.PlanPeriodState.Future,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown plan period state."),
    };
}
