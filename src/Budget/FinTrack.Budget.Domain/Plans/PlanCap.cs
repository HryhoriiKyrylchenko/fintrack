using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Plans;

/// <summary>
/// What the limit cap of one plan needs (ARCHITECTURE 4.6, plan 1b B12), given to it by the state builder: its bucket's limit history,
/// its bucket's <c>NetContributed</c> history, and the bucket's plans created before it (they share the room first). How the cap is
/// applied is <see cref="PlanSchedule.Accrual"/>'s.
/// </summary>
/// <param name="Limits">The bucket's effective <c>LimitChanged</c> entries, in replay order.</param>
/// <param name="NetContributed">The bucket's <c>NetContributed</c> after each entry that changed it, in replay order.</param>
/// <param name="EarlierPlans">The bucket's plans created before this one, in replay order of their creation.</param>
public sealed record PlanCap(IReadOnlyList<LimitPoint> Limits, IReadOnlyList<NetContributedPoint> NetContributed, IReadOnlyList<Plan> EarlierPlans)
{
    /// <summary>
    /// The room of <paramref name="month"/> before any plan takes from it: the limit in force on its first day minus the bucket's
    /// <c>NetContributed</c> at the end of the month before, never below zero; <c>null</c> when no limit is in force on that day
    /// (no cap).
    /// </summary>
    public Money? RoomIn(YearMonth month, Currency currency)
    {
        var firstDay = month.FirstDay;
        if (LimitHistory.LimitOn(Limits, firstDay) is not { } limit)
        {
            return null;
        }

        var room = limit - LimitHistory.NetContributedBefore(NetContributed, firstDay, currency);
        return room.Amount > 0m ? room : Money.Zero(currency);
    }
}
