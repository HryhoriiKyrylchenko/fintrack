namespace FinTrack.Budget.Contracts.V1.Plans;

/// <summary>
/// A plan's status in the current month (plan 1b B7). JSON: the member's name. A copy of the domain's enum with the same member
/// names and order (Contracts never references Domain). Of several that apply, the first of <c>Ended</c>, <c>Paused</c>,
/// <c>LimitReached</c>, <c>Active</c> wins; what is due and what is a shortfall are separate figures, so an ended plan with a
/// shortfall stays visible.
/// </summary>
public enum PlanStatus
{
    /// <summary>The plan accrues in the current month (also partly, under its bucket's limit), or will from a later month.</summary>
    Active,

    /// <summary>A pause covers the current month (plan 1b B10).</summary>
    Paused,

    /// <summary>The plan's last accruing month has passed; it may still have a shortfall.</summary>
    Ended,

    /// <summary>The current month would accrue, but its bucket's limit left no room for it (plan 1b B12): the goal is reached.</summary>
    LimitReached,
}
