namespace FinTrack.Budget.Contracts.V1.Plans;

/// <summary>
/// The state of one month of a plan's period table (plan 1b B19). JSON: the member's name. A copy of the domain's enum with the
/// same member names and order. Of several that apply, the first of <c>Paused</c>, <c>Skipped</c>, <c>Future</c>,
/// <c>CappedByLimit</c>, <c>Unpaid</c>, <c>PartlyPaid</c>, <c>Waived</c>, <c>Paid</c> wins.
/// </summary>
public enum PlanPeriodState
{
    /// <summary>The month is fully settled, by contributions only.</summary>
    Paid,

    /// <summary>Part of the month is settled, not all of it.</summary>
    PartlyPaid,

    /// <summary>Nothing of the month is settled.</summary>
    Unpaid,

    /// <summary>The month is fully settled and a waiver settled some or all of it (plan 1b B11).</summary>
    Waived,

    /// <summary>A shift pause covers the month: it accrues nothing and the plan's end moves later (plan 1b B10).</summary>
    Paused,

    /// <summary>A skip pause covers the month: it accrues nothing, uses up one of the plan's months and the end stays (plan 1b B10).</summary>
    Skipped,

    /// <summary>The month would accrue, but its bucket's limit left no room for it, so it accrues zero (plan 1b B12).</summary>
    CappedByLimit,

    /// <summary>A month after the current one: a projection under the current definitions, settled only by a prepayment.</summary>
    Future,
}
