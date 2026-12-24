using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Plans;

/// <summary>
/// The period engine of contribution plans (ARCHITECTURE 4.5, 4.6, plan 1b B7, B8, B10, B11, B12). Pure: a function of the plan
/// (with what its limit cap needs, <see cref="Plan.Cap"/>) and the current month.
/// </summary>
/// <remarks>
/// <para>
/// Periods are calendar months. A month accrues on its first day, so the current month is due during the month. Month M accrues
/// the amount of the version in force (<see cref="Plan.AmountIn"/>) when M lies between <c>ValidFrom</c> and the effective end
/// (<see cref="EffectiveEnd"/>) and no pause covers it; nothing otherwise. That is the month's uncapped accrual.
/// </para>
/// <para>
/// The limit cap (B12) is applied here, in <see cref="Accrual"/>, and every figure below uses the capped amount: month M accrues
/// min(uncapped, max(0, room - the uncapped accruals in M of the bucket's plans created before this one)), where room =
/// max(0, the limit in force on M's first day - the bucket's <c>NetContributed</c> at the end of the month before). No limit in force
/// on that day, no cap. So the bucket's plans share the room in the order they were created, without recursion. The cap changes only
/// the amount: a capped month still uses up one of the plan's months and never moves the end (<see cref="EffectiveEnd"/> ignores it).
/// </para>
/// <para>
/// Pauses (B10): a plan with an end accrues as many months as <c>ValidFrom</c>..<c>ValidTo</c> holds. A month of a
/// <see cref="PauseMode.Skip"/> pause uses up one of them and accrues nothing, so the end stays; a month of a
/// <see cref="PauseMode.Shift"/> pause uses up none, so the end moves later by the paused months. A shift pause without a last month
/// leaves the end unknown (<c>null</c>). A plan without an end has no end to move.
/// </para>
/// <para>
/// Credit settles the oldest accrued month first, whatever the dates, so the current month is the last to be paid. It is the
/// linked contributions plus the effective part of the waivers (B11): each waiver, in replay order, settles at most what the months
/// before its own month still lack after the contributions before it in replay order (<see cref="PlanWaiver.ContributedBefore"/>)
/// and the waivers before it; the rest is void. So a waiver never covers its own month or a later one, a later contribution never
/// voids it, and a contribution backdated before it voids what is no longer needed. When it is written a waiver adds no
/// prepayment; money paid later beyond what is still due is a prepayment by that payment.
/// <c>DueNow</c> = accrued through the current month - credit (never below zero); <c>Shortfall</c> = the part of it from months
/// before the current one; <c>Prepaid</c> = credit beyond everything accrued, which settles later months as they accrue. 4.5's
/// example: 500 a month, 300 paid in month 1, so month 2 has 700 due, 200 of it a shortfall.
/// </para>
/// </remarks>
public static class PlanSchedule
{
    /// <summary>How far ahead of the current month <see cref="FirstMonthReaching"/> looks: a bound on the work, so a tiny plan cannot slow a read.</summary>
    public const int ProjectionMonths = 1200;

    /// <summary>What <paramref name="plan"/> accrues in <paramref name="month"/>, after pauses and the limit cap: the one place they meet.</summary>
    public static Money Accrual(Plan plan, YearMonth month)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return AccrualUntil(plan, month, EffectiveEnd(plan));
    }

    /// <summary>
    /// The last month <paramref name="plan"/> accrues in, after shift pauses (B10): <c>ValidTo</c> moved later by the months of shift
    /// pauses inside the plan's months; <c>null</c> without an end, or while a shift pause inside them has no last month.
    /// </summary>
    public static YearMonth? EffectiveEnd(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.ValidTo is not { } end)
        {
            return null;
        }

        if (end < plan.ValidFrom)
        {
            return end;
        }

        var months = YearMonth.MonthsBetween(plan.ValidFrom, end) + 1;
        var month = plan.ValidFrom;
        while (true)
        {
            if (plan.PauseIn(month) is { Mode: PauseMode.Shift } shift)
            {
                if (shift.To is not { } last || last == YearMonth.MaxValue)
                {
                    return null;
                }

                month = last.Next();
                continue;
            }

            months--;
            if (months == 0 || month == YearMonth.MaxValue)
            {
                return month;
            }

            month = month.Next();
        }
    }

    /// <summary>
    /// Whether <paramref name="plan"/> accrues in some month after <paramref name="month"/> under today's definitions, before the limit cap:
    /// it has a later month (it has not started yet, has no end, or ends later) that no pause covers. A plan paused until further notice
    /// does not.
    /// </summary>
    public static bool AccruesAfter(Plan plan, YearMonth month)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (month == YearMonth.MaxValue)
        {
            return false;
        }

        var end = EffectiveEnd(plan) ?? YearMonth.MaxValue;
        var next = month.Next() > plan.ValidFrom ? month.Next() : plan.ValidFrom;
        while (next <= end)
        {
            if (plan.PauseIn(next) is not { } pause)
            {
                return true;
            }

            if (pause.To is not { } last || last == YearMonth.MaxValue)
            {
                return false;
            }

            next = last.Next();
        }

        return false;
    }

    /// <summary>
    /// The most that <paramref name="plan"/> can still settle after its credit: what it accrued through <paramref name="currentMonth"/> and will
    /// accrue in the later months through its effective end under today's definitions, less the credit, never below zero. More than that would
    /// settle nothing. <c>null</c> without a known end (<see cref="EffectiveEnd"/>): there is no such bound.
    /// </summary>
    /// <remarks>The later months count before the limit cap: the caller holds the money to the bucket's room.</remarks>
    public static Money? LeftToSettle(Plan plan, YearMonth currentMonth)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (EffectiveEnd(plan) is not { } end)
        {
            return null;
        }

        var standing = Standing(plan, currentMonth);
        var left = standing.Accrued - standing.Credit;
        var month = currentMonth;
        while (month < end)
        {
            month = month.Next();
            left += UncappedUntil(plan, month, end);
        }

        return Max(left, Money.Zero(plan.Currency));
    }

    /// <summary>
    /// The first month in which a bucket holds at least <paramref name="limit"/> when the owner pays exactly what its plans ask for and
    /// nothing else changes (plan 2 C16, a goal's forecast); <c>null</c> when the plans never get there, or not within
    /// <see cref="ProjectionMonths"/> months after the current one.
    /// </summary>
    /// <remarks>
    /// The current month brings <paramref name="netContributed"/> plus what every plan has due (<see cref="PlanStanding.DueNow"/>). Each
    /// later month adds each plan's accrual under today's definitions less what its prepayment (<see cref="PlanStanding.Prepaid"/>) still
    /// settles: the prepayment is in <paramref name="netContributed"/> already. The limit cap of a later month uses the projected
    /// <c>NetContributed</c> at the end of the month before and the limit in force today.
    /// </remarks>
    /// <param name="plans">All the plans of one bucket, ended and future ones included, in the order they were created (they share the room in it).</param>
    /// <param name="netContributed">The bucket's <c>NetContributed</c> today.</param>
    /// <param name="limit">The bucket's limit in force today.</param>
    /// <param name="currentMonth">The month of the owner's today.</param>
    public static YearMonth? FirstMonthReaching(IReadOnlyList<Plan> plans, Money netContributed, Money limit, YearMonth currentMonth)
    {
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(netContributed);
        ArgumentNullException.ThrowIfNull(limit);

        if (netContributed >= limit)
        {
            return currentMonth;
        }

        // Each plan's standing is read once: its effective end does not change, and its prepayment is used up month by month below.
        var standings = plans.Select(plan => Standing(plan, currentMonth)).ToList();
        var prepaid = standings.Select(standing => standing.Prepaid).ToArray();
        var projected = standings.Aggregate(netContributed, (sum, standing) => sum + standing.DueNow);
        if (projected >= limit)
        {
            return currentMonth;
        }

        var month = currentMonth;
        for (var ahead = 1; ahead <= ProjectionMonths && month < YearMonth.MaxValue; ahead++)
        {
            month = month.Next();
            var room = limit - projected;
            for (var index = 0; index < plans.Count; index++)
            {
                var uncapped = UncappedUntil(plans[index], month, standings[index].EffectiveEnd);
                var accrual = Fit(uncapped, room);
                room -= uncapped;

                var settled = prepaid[index] < accrual ? prepaid[index] : accrual;
                prepaid[index] -= settled;
                projected += accrual - settled;
            }

            if (projected >= limit)
            {
                return month;
            }
        }

        return null;
    }

    /// <summary>Where <paramref name="plan"/> stands in <paramref name="currentMonth"/> (the month of the owner's today).</summary>
    public static PlanStanding Standing(Plan plan, YearMonth currentMonth)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var zero = Money.Zero(plan.Currency);
        var end = EffectiveEnd(plan);
        var waived = EffectiveWaivers(plan, end);
        var credit = plan.Contributed + waived;
        var remaining = credit;
        var periods = new List<PlanPeriod>();
        var accrued = zero;
        var accruedBefore = zero;

        var last = end is { } effective && effective < currentMonth ? effective : currentMonth;
        for (var month = plan.ValidFrom; month <= last; month = month.Next())
        {
            var uncapped = UncappedUntil(plan, month, end);
            var accrual = Capped(plan, month, uncapped);
            var settled = remaining < accrual ? remaining : accrual;
            remaining -= settled;
            periods.Add(new PlanPeriod(month, accrual, settled, plan.PauseIn(month)?.Mode, CappedByLimit: accrual < uncapped));

            accrued += accrual;
            if (month < currentMonth)
            {
                accruedBefore += accrual;
            }

            if (month == YearMonth.MaxValue)
            {
                break;
            }
        }

        var dueNow = Max(accrued - credit, zero);
        var status = end < currentMonth ? PlanStatus.Ended
            : plan.PauseIn(currentMonth) is not null ? PlanStatus.Paused
            : IsCappedToZero(plan, currentMonth, end) ? PlanStatus.LimitReached
            : PlanStatus.Active;

        return new PlanStanding(
            plan.PlanId,
            currentMonth,
            accrued,
            credit,
            waived,
            dueNow,
            Shortfall: Max(accruedBefore - credit, zero),
            Prepaid: Max(credit - accrued, zero),
            status,
            IsActive: status != PlanStatus.Ended || dueNow.Amount > 0m,
            end,
            periods);
    }

    /// <summary>
    /// The period table of <paramref name="plan"/> in <paramref name="currentMonth"/> (plan 1b B19, step 13): one row per month from
    /// <c>ValidFrom</c> through the effective end (<see cref="EffectiveEnd"/>) when it is known, otherwise through the current month,
    /// oldest first; empty when the plan starts after the current month without a known end, or its end is before its start.
    /// </summary>
    /// <remarks>
    /// Each row's accrual is <see cref="Accrual"/>'s (pauses and the limit cap included); months after the current one are a projection
    /// under today's definitions. The credit (contributions plus the effective waivers) settles the rows oldest first, so the rows
    /// through the current month agree with <see cref="Standing"/> and a later row is settled only by the prepayment. The credit is
    /// attributed in replay order: a waiver's effective part lies in the credit after the contributions before it and the waivers
    /// before it, and a row's <see cref="PlanPeriodRow.Waived"/> is the part of its settled range that waivers occupy. So a waiver
    /// never settles its own month or a later one (B11).
    /// </remarks>
    public static IReadOnlyList<PlanPeriodRow> Periods(Plan plan, YearMonth currentMonth)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var zero = Money.Zero(plan.Currency);
        var end = EffectiveEnd(plan);
        // Where each waiver's effective part lies in the credit: after the contributions and the effective waivers before it.
        var ranges = new List<(Money From, Money To)>(plan.Waivers.Count);
        var waivedTotal = zero;
        var amounts = EffectiveWaiverAmounts(plan, end);
        for (var index = 0; index < amounts.Count; index++)
        {
            var from = plan.Waivers[index].ContributedBefore + waivedTotal;
            ranges.Add((from, from + amounts[index]));
            waivedTotal += amounts[index];
        }

        var credit = plan.Contributed + waivedTotal;
        var used = zero;
        var rows = new List<PlanPeriodRow>();

        var last = end ?? currentMonth;
        for (var month = plan.ValidFrom; month <= last; month = month.Next())
        {
            var uncapped = UncappedUntil(plan, month, end);
            var accrual = Capped(plan, month, uncapped);
            var left = credit - used;
            var settled = left < accrual ? left : accrual;

            // The waivers' part of the row is what their ranges share with its credit range [used, used + settled].
            var waived = zero;
            foreach (var (from, to) in ranges)
            {
                var upper = to < used + settled ? to : used + settled;
                waived += Max(upper - Max(used, from), zero);
            }

            used += settled;

            rows.Add(new PlanPeriodRow(month, accrual, settled, waived, StateOf(plan.PauseIn(month)?.Mode, month > currentMonth, uncapped, accrual, settled, waived)));

            if (month == YearMonth.MaxValue)
            {
                break;
            }
        }

        return rows;
    }

    /// <summary>
    /// What <paramref name="plan"/> did in <paramref name="month"/>, from today's definitions, as known today (plan 2 C6; invariant 6 keeps
    /// them what they were at the time, except a plan created with a past start and, in a bucket with a limit, a money entry dated in the past or the reversal of one): what it accrued (<see cref="Accrual"/>, pauses and the limit cap included), what was contributed in the month
    /// (its <see cref="Plan.Contributions"/> dated in it), the effective part of the waivers dated in it, and the shortfall carried out of it.
    /// </summary>
    /// <remarks>
    /// Each waiver is effective by <see cref="Standing"/>'s rule, one by one: at most what the months before its own month still lack after
    /// the contributions before it in replay order and the waivers before it, so a later payment never changes it. The
    /// shortfall carried out is the accrual from the plan's first month through <paramref name="month"/>, less the contributions dated through the end of <paramref name="month"/> and the effective waivers of
    /// <paramref name="month"/> and the months before it, never below zero. A month before the plan's start or after its end accrues
    /// nothing and carries its shortfall on. For the current month it equals <see cref="PlanStanding.DueNow"/> of <see cref="Standing"/>
    /// (nothing is dated after today). Summed over months, the contributions and waivers equal <see cref="Plan.Contributed"/> and
    /// <see cref="PlanStanding.Waived"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The plan's contributions do not add up to its <see cref="Plan.Contributed"/> (a bug).</exception>
    public static PlanMonth StandingAt(Plan plan, YearMonth month)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var zero = Money.Zero(plan.Currency);
        var contributedThrough = zero;
        var contributedIn = zero;
        foreach (var contribution in plan.Contributions)
        {
            var when = YearMonth.FromDate(contribution.OccurredOn);
            if (when <= month)
            {
                contributedThrough += contribution.Amount;
            }

            if (when == month)
            {
                contributedIn += contribution.Amount;
            }
        }

        CheckContributions(plan);

        var end = EffectiveEnd(plan);
        var waivedThrough = zero;
        var waivedIn = zero;
        var amounts = EffectiveWaiverAmounts(plan, end);
        for (var index = 0; index < amounts.Count; index++)
        {
            var waiverMonth = plan.Waivers[index].Month;
            if (waiverMonth <= month)
            {
                waivedThrough += amounts[index];
            }

            if (waiverMonth == month)
            {
                waivedIn += amounts[index];
            }
        }

        var accruedThrough = zero;
        for (var current = plan.ValidFrom; current <= month; current = current.Next())
        {
            accruedThrough += AccrualUntil(plan, current, end);
            if (current == YearMonth.MaxValue)
            {
                break;
            }
        }

        return new PlanMonth(month, AccrualUntil(plan, month, end), contributedIn, waivedIn, Max(accruedThrough - contributedThrough - waivedThrough, zero));
    }

    /// <summary>
    /// What <paramref name="plan"/> accrued and what was contributed to it in each of <paramref name="months"/>, in the order given: the
    /// same two figures as <see cref="StandingAt"/> gives month by month, for a report over many months (plan 2 step 23). It reads the
    /// contributions and finds the plan's end once, and leaves out the waivers and the carried shortfall, which need every month since
    /// the plan's start.
    /// </summary>
    /// <exception cref="InvalidOperationException">The plan's contributions do not add up to its <see cref="Plan.Contributed"/> (a bug).</exception>
    public static IReadOnlyList<PlanMonthActivity> ActivityIn(Plan plan, IReadOnlyList<YearMonth> months)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(months);
        CheckContributions(plan);

        var zero = Money.Zero(plan.Currency);
        var contributed = new Dictionary<YearMonth, Money>();
        foreach (var contribution in plan.Contributions)
        {
            var month = YearMonth.FromDate(contribution.OccurredOn);
            contributed[month] = contributed.GetValueOrDefault(month, zero) + contribution.Amount;
        }

        var end = EffectiveEnd(plan);
        return [.. months.Select(month => new PlanMonthActivity(month, AccrualUntil(plan, month, end), contributed.GetValueOrDefault(month, zero)))];
    }

    /// <summary>
    /// What a new waiver dated in <paramref name="month"/> may write off at most (B11): what the months before it still lack after the
    /// contributions and the effective part of the existing waivers.
    /// </summary>
    /// <remarks>
    /// It counts all contributions, also those after the new waiver in replay order, so it is never looser than the rule that
    /// decides the effective part: an accepted waiver is fully effective when written, and a backdated one cannot turn a payment
    /// that already settled those months into a prepayment.
    /// </remarks>
    public static Money ShortfallAt(Plan plan, YearMonth month)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var end = EffectiveEnd(plan);
        return Max(AccruedBefore(plan, month, end) - plan.Contributed - EffectiveWaivers(plan, end), Money.Zero(plan.Currency));
    }

    /// <summary>
    /// The first month before <paramref name="currentMonth"/> in which a plan of <paramref name="before"/> accrues
    /// differently in <paramref name="after"/> (a plan missing there accrues nothing), or <c>null</c> when none does
    /// (invariant 6, plan 1b B8). Plans only in <paramref name="after"/> are new: they have no periods yet to change.
    /// </summary>
    public static YearMonth? FirstChangedPastMonth(IEnumerable<Plan> before, IReadOnlyCollection<Plan> after, YearMonth currentMonth)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        YearMonth? first = null;
        foreach (var earlier in before)
        {
            var later = after.FirstOrDefault(plan => plan.PlanId == earlier.PlanId);
            var earlierEnd = EffectiveEnd(earlier);
            var laterEnd = later is null ? null : EffectiveEnd(later);
            for (var month = earlier.ValidFrom; month < currentMonth && (first is null || month < first); month = month.Next())
            {
                var was = AccrualUntil(earlier, month, earlierEnd).Amount;
                var now = later is null ? 0m : AccrualUntil(later, month, laterEnd).Amount;
                if (was != now)
                {
                    first = month;
                    break;
                }
            }
        }

        return first;
    }

    private static void CheckContributions(Plan plan)
    {
        var all = Money.Zero(plan.Currency);
        foreach (var contribution in plan.Contributions)
        {
            all += contribution.Amount;
        }

        if (all != plan.Contributed)
        {
            throw new InvalidOperationException($"The contributions of plan {plan.PlanId} add up to {all}, not to its contributed amount {plan.Contributed}.");
        }
    }

    private static Money AccrualUntil(Plan plan, YearMonth month, YearMonth? end) => Capped(plan, month, UncappedUntil(plan, month, end));

    // The month's accrual before the limit: the version's amount inside the plan's months, unless a pause covers the month.
    private static Money UncappedUntil(Plan plan, YearMonth month, YearMonth? end) =>
        month < plan.ValidFrom || month > end || plan.PauseIn(month) is not null
            ? Money.Zero(plan.Currency)
            : plan.AmountIn(month);

    // The limit cap (B12): at most the month's room left after the uncapped accruals of the bucket's plans created before this one.
    private static Money Capped(Plan plan, YearMonth month, Money uncapped)
    {
        if (uncapped.Amount <= 0m || plan.Cap is not { } cap || cap.RoomIn(month, plan.Currency) is not { } room)
        {
            return uncapped;
        }

        foreach (var earlier in cap.EarlierPlans)
        {
            room -= UncappedUntil(earlier, month, EffectiveEnd(earlier));
        }

        return Fit(uncapped, room);
    }

    // The cap rule (B12): a plan accrues at most the room left to it, which is the month's room less the uncapped accruals of the
    // plans created before it, and nothing when none is left.
    private static Money Fit(Money uncapped, Money room) =>
        room.Amount <= 0m ? Money.Zero(uncapped.Currency)
        : uncapped < room ? uncapped
        : room;

    // The month would accrue, but the limit cap brought it to zero (PlanStatus.LimitReached).
    private static bool IsCappedToZero(Plan plan, YearMonth month, YearMonth? end)
    {
        var uncapped = UncappedUntil(plan, month, end);
        return uncapped.Amount > 0m && Capped(plan, month, uncapped).Amount == 0m;
    }

    // Everything accrued in the months before "month".
    private static Money AccruedBefore(Plan plan, YearMonth month, YearMonth? end)
    {
        var sum = Money.Zero(plan.Currency);
        for (var current = plan.ValidFrom; current < month; current = current.Next())
        {
            sum += AccrualUntil(plan, current, end);
        }

        return sum;
    }

    // The effective part of the waivers, in total.
    private static Money EffectiveWaivers(Plan plan, YearMonth? end)
    {
        var effective = Money.Zero(plan.Currency);
        foreach (var amount in EffectiveWaiverAmounts(plan, end))
        {
            effective += amount;
        }

        return effective;
    }

    // The effective part of each waiver, in replay order (the one place of the rule): each at most what the months before its own month
    // still lack after the contributions before it in replay order and the waivers before it.
    private static List<Money> EffectiveWaiverAmounts(Plan plan, YearMonth? end)
    {
        var zero = Money.Zero(plan.Currency);
        var effective = zero;
        var amounts = new List<Money>(plan.Waivers.Count);
        foreach (var waiver in plan.Waivers)
        {
            var room = Max(AccruedBefore(plan, waiver.Month, end) - waiver.ContributedBefore - effective, zero);
            var amount = waiver.Amount < room ? waiver.Amount : room;
            effective += amount;
            amounts.Add(amount);
        }

        return amounts;
    }

    // A row's state (B19), the first that applies: pause mode, then a projected month, then the cap, then how much was settled.
    private static PlanPeriodState StateOf(PauseMode? paused, bool isFuture, Money uncapped, Money accrued, Money settled, Money waived) =>
        paused == PauseMode.Shift ? PlanPeriodState.Paused
        : paused == PauseMode.Skip ? PlanPeriodState.Skipped
        : isFuture ? PlanPeriodState.Future
        : uncapped.Amount > 0m && accrued.Amount == 0m ? PlanPeriodState.CappedByLimit
        : settled.Amount == 0m ? PlanPeriodState.Unpaid
        : settled < accrued ? PlanPeriodState.PartlyPaid
        : waived.Amount > 0m ? PlanPeriodState.Waived
        : PlanPeriodState.Paid;

    private static Money Max(Money left, Money right) => left >= right ? left : right;
}

/// <summary>One row of a plan's period table (<see cref="PlanSchedule.Periods"/>, plan 1b B19). Every amount is in the plan's currency.</summary>
/// <param name="Month">The month.</param>
/// <param name="Accrued">What it accrues (<see cref="PlanSchedule.Accrual"/>: after pauses and the limit cap); for a month after the current one, a projection under today's definitions.</param>
/// <param name="Settled">What the credit settles of it, oldest months first: for a month after the current one, the prepayment.</param>
/// <param name="Waived">The part of <paramref name="Settled"/> that waivers settled (credit is attributed in replay order, oldest month first); zero in the waiver's own month and later.</param>
/// <param name="State">The month's state (<see cref="PlanPeriodState"/>).</param>
public sealed record PlanPeriodRow(YearMonth Month, Money Accrued, Money Settled, Money Waived, PlanPeriodState State);

/// <summary>Where a plan stands in the current month (plan 1b B7). Every amount is in the plan's currency.</summary>
/// <param name="PlanId">The plan.</param>
/// <param name="CurrentMonth">The month it is computed for: the month of the owner's today.</param>
/// <param name="Accrued">Everything accrued from its first month through the current one (or its effective end, if earlier).</param>
/// <param name="Credit">The linked contributions plus <paramref name="Waived"/>.</param>
/// <param name="Waived">The effective part of its waivers (B11).</param>
/// <param name="DueNow"><paramref name="Accrued"/> - <paramref name="Credit"/>, never below zero: what to pay now, the current month included.</param>
/// <param name="Shortfall">The part of <paramref name="DueNow"/> from months before the current one: carried over, never a loan.</param>
/// <param name="Prepaid">Credit beyond everything accrued: it settles later months as they accrue.</param>
/// <param name="Status">Active, paused in the current month, at its bucket's limit (the current month would accrue but the cap brought it to zero), or ended once its last accruing month has passed.</param>
/// <param name="IsActive">Whether it blocks archiving its bucket (B17): it has not ended, or it has money due.</param>
/// <param name="EffectiveEnd">The last month it accrues in after shift pauses, or <c>null</c> (no end, or not known yet).</param>
/// <param name="Periods">Each month from its first through the current one (or its effective end), oldest first: what it accrued, what the credit settled, and the mode of a pause covering it.</param>
public sealed record PlanStanding(
    PlanId PlanId,
    YearMonth CurrentMonth,
    Money Accrued,
    Money Credit,
    Money Waived,
    Money DueNow,
    Money Shortfall,
    Money Prepaid,
    PlanStatus Status,
    bool IsActive,
    YearMonth? EffectiveEnd,
    IReadOnlyList<PlanPeriod> Periods)
{
    /// <summary>
    /// The oldest month before the current one that is not fully settled, or <c>null</c> without a <see cref="Shortfall"/>. Credit settles
    /// oldest first, so every accruing month from it on is unpaid.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is a shortfall but no unsettled month before the current one (a bug).</exception>
    public YearMonth? ShortfallSince => Shortfall.Amount <= 0m
        ? null
        : Periods
            .Where(row => row.Month < CurrentMonth && row.Settled < row.Accrued)
            .Select(row => (YearMonth?)row.Month)
            .FirstOrDefault()
            ?? throw new InvalidOperationException("A plan with a shortfall has no unsettled month before the current one (a bug).");
}

/// <summary>What a plan did in one month (<see cref="PlanSchedule.StandingAt"/>, plan 2 C6). Every amount is in the plan's currency.</summary>
/// <param name="Month">The month.</param>
/// <param name="Accrued">What the plan accrued in it (<see cref="PlanSchedule.Accrual"/>: after pauses and the limit cap); zero before the plan's start and after its end.</param>
/// <param name="Contributed">The deposits and transfers in linked to the plan and dated in the month.</param>
/// <param name="Waived">The effective part of the waivers dated in the month (B11).</param>
/// <param name="ShortfallCarriedOut">What accrued through the month exceeds the contributions dated through its end and the effective waivers through it; never below zero.</param>
public sealed record PlanMonth(YearMonth Month, Money Accrued, Money Contributed, Money Waived, Money ShortfallCarriedOut);

/// <summary>What a plan accrued and received in one month (<see cref="PlanSchedule.ActivityIn"/>). Every amount is in the plan's currency.</summary>
/// <param name="Month">The month.</param>
/// <param name="Accrued">As <see cref="PlanMonth.Accrued"/>.</param>
/// <param name="Contributed">As <see cref="PlanMonth.Contributed"/>.</param>
public sealed record PlanMonthActivity(YearMonth Month, Money Accrued, Money Contributed);

/// <summary>One month of a plan.</summary>
/// <param name="Month">The month.</param>
/// <param name="Accrued">What it accrued.</param>
/// <param name="Settled">What the credit settled of it, oldest months first.</param>
/// <param name="Paused">The mode of the pause covering it, or <c>null</c>.</param>
/// <param name="CappedByLimit">Whether it accrued less than its uncapped amount because of its bucket's limit (B12).</param>
public sealed record PlanPeriod(YearMonth Month, Money Accrued, Money Settled, PauseMode? Paused = null, bool CappedByLimit = false)
{
    /// <summary>What is still unpaid of this month.</summary>
    public Money Unpaid => Accrued - Settled;
}
