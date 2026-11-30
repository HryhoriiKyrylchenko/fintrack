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
}
