namespace FinTrack.Budget.Domain.Allocations;

/// <summary>
/// Why the allocation engine proposed less for a line than it asked (ARCHITECTURE 4.7, plan 1b B16). When several caps bind at the
/// same amount, the first in this order is named.
/// </summary>
public enum AllocationCap
{
    /// <summary>A plan line: the plan's <c>DueNow</c> today.</summary>
    PlanDue,

    /// <summary>A loan line: the loan's outstanding principal today.</summary>
    LoanOutstanding,

    /// <summary>A plan or bucket line: the room left under its bucket's limit today, after the earlier lines to that bucket.</summary>
    LimitRoom,

    /// <summary>What is left of the payment after the earlier lines.</summary>
    PaymentUsedUp,
}
