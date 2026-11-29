namespace FinTrack.Budget.Domain.Plans;

/// <summary>
/// The state of one month of a plan's period table (plan 1b B19, <see cref="PlanSchedule.Periods"/>), derived. Of several that
/// apply, the first in this order wins: <c>Paused</c>, <c>Skipped</c>, <c>Future</c>, <c>CappedByLimit</c>, <c>Unpaid</c>,
/// <c>PartlyPaid</c>, <c>Waived</c>, <c>Paid</c>. The member order is B19's and is mirrored by the contract copy.
/// </summary>
public enum PlanPeriodState
{
    /// <summary>The month is fully settled, by contributions only.</summary>
    Paid,

    /// <summary>Part of the month is settled, not all of it.</summary>
    PartlyPaid,

    /// <summary>Nothing of the month is settled.</summary>
    Unpaid,

    /// <summary>The month is fully settled and a waiver settled some or all of it (B11).</summary>
    Waived,

    /// <summary>A shift pause covers the month: it accrues nothing and the plan's end moves later (B10).</summary>
    Paused,

    /// <summary>A skip pause covers the month: it accrues nothing, uses up one of the plan's months and the end stays (B10).</summary>
    Skipped,

    /// <summary>
    /// The month would accrue, but its bucket's limit left no room for it, so it accrues zero (B12). A partly capped month gets its
    /// payment state instead.
    /// </summary>
    CappedByLimit,

    /// <summary>A month after the current one: a projection under today's definitions, settled only by a prepayment.</summary>
    Future,
}
