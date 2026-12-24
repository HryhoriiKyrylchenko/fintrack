namespace FinTrack.Budget.Domain.Settings;

/// <summary>
/// What an automatic allocation preselects for the rest of a payment (plan 2 C14). It shapes only a proposal. The names are stored
/// (<see cref="Ask"/> as an absent element), so they never change.
/// </summary>
public enum RemainderPolicy
{
    /// <summary>Nothing is preselected: the owner chooses.</summary>
    Ask,

    /// <summary>An extra deposit to the bucket with the best priority and room left.</summary>
    ExtraDeposit,

    /// <summary>A repayment of the oldest open loan.</summary>
    RepayLoan,

    /// <summary>A prepayment of the plan with the best priority.</summary>
    Prepay,
}
