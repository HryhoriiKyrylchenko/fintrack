using Contract = FinTrack.Budget.Contracts.V1.Allocations;
using Model = FinTrack.Budget.Domain.Allocations;

namespace FinTrack.Budget.Application.Allocations;

/// <summary>Converts the allocation enums from the domain to the V1 contract, member by member (an unknown one throws, a bug).</summary>
internal static class AllocationContractMapping
{
    /// <summary>The contract's copy of <paramref name="cap"/>.</summary>
    public static Contract.AllocationCap ToContract(Model.AllocationCap cap) => cap switch
    {
        Model.AllocationCap.PlanDue => Contract.AllocationCap.PlanDue,
        Model.AllocationCap.LoanOutstanding => Contract.AllocationCap.LoanOutstanding,
        Model.AllocationCap.LimitRoom => Contract.AllocationCap.LimitRoom,
        Model.AllocationCap.PaymentUsedUp => Contract.AllocationCap.PaymentUsedUp,
        _ => throw new ArgumentOutOfRangeException(nameof(cap), cap, "Unknown allocation cap."),
    };

    /// <summary>The contract's copy of <paramref name="stage"/>.</summary>
    public static Contract.AllocationStage ToContract(Model.AllocationStage stage) => stage switch
    {
        Model.AllocationStage.Shortfall => Contract.AllocationStage.Shortfall,
        Model.AllocationStage.Loan => Contract.AllocationStage.Loan,
        Model.AllocationStage.Due => Contract.AllocationStage.Due,
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown allocation stage."),
    };

    /// <summary>The contract's shape of <paramref name="ask"/>.</summary>
    public static Contract.AllocationAskDto ToContract(Model.AllocationAsk ask) => new(
        ask.Priority,
        ToContract(ask.Stage),
        [.. ask.Targets.Select(target => new Contract.AllocationAskTargetDto(target.PlanId?.Value, target.LoanId?.Value, target.BucketId.Value, target.Amount))]);

    /// <summary>The contract's shape of <paramref name="preselected"/>.</summary>
    public static Contract.AllocationPreselectedDto ToContract(Model.PreselectedRemainder preselected) =>
        new(preselected.PlanId?.Value, preselected.LoanId?.Value, preselected.BucketId?.Value, preselected.Amount);
}
