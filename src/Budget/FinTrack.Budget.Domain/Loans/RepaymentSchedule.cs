using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Loans;

/// <summary>
/// What a loan's repayment plan expects (ARCHITECTURE 4.4, plan 1b B8, B13). Pure: a function of the loan (with its versions,
/// <see cref="Loan.RepaymentPlan"/>) and a month.
/// </summary>
/// <remarks>
/// <para>
/// The amount of month M is the version with the latest <c>from</c> at or before M, the later in replay order on a tie (as a plan's
/// versions); zero before every version. The schedule starts at the earliest <c>from</c>. Expected by month M = min(principal, the sum
/// of the monthly amounts from the start through M): the month itself included, so the current month counts in expected by now.
/// <c>Behind</c> = max(0, expected by now - repaid), repaid being every effective repayment. A closed loan is never behind (repaid is
/// the principal); a reversed repayment brings it back through the replay. No end, no pause, no waiver: the principal is the
/// obligation, the plan only says how fast.
/// </para>
/// <para>
/// Invariant 6 (B8): a schedule's past periods are its expected-by-month figures for every month before the current one; amounts
/// beyond the principal change nothing anyone sees. A loan without a schedule has none, so its first version may start in the past.
/// </para>
/// </remarks>
public static class RepaymentSchedule
{
    /// <summary>The month <paramref name="loan"/>'s schedule starts: its earliest version's <c>from</c>; <c>null</c> without a schedule.</summary>
    public static YearMonth? Start(Loan loan)
    {
        ArgumentNullException.ThrowIfNull(loan);
        return loan.RepaymentPlan.Count == 0 ? null : loan.RepaymentPlan.Min(version => version.From);
    }

    /// <summary>
    /// The monthly amount in force in <paramref name="month"/>: the version with the latest <c>from</c> at or before it, the later in
    /// replay order on a tie; zero before every version.
    /// </summary>
    public static Money AmountIn(Loan loan, YearMonth month)
    {
        ArgumentNullException.ThrowIfNull(loan);

        RepaymentVersion? inForce = null;
        foreach (var version in loan.RepaymentPlan)
        {
            if (version.From <= month && (inForce is null || version.From >= inForce.From))
            {
                inForce = version;
            }
        }

        return inForce?.Amount ?? Money.Zero(loan.Principal.Currency);
    }

    /// <summary>
    /// What the schedule expects repaid by the end of <paramref name="month"/>: the monthly amounts from the start through it, never
    /// above the principal; zero before the start and without a schedule.
    /// </summary>
    public static Money ExpectedBy(Loan loan, YearMonth month)
    {
        ArgumentNullException.ThrowIfNull(loan);

        var expected = Money.Zero(loan.Principal.Currency);
        if (Start(loan) is not { } start)
        {
            return expected;
        }

        for (var current = start; current <= month; current = current.Next())
        {
            expected += AmountIn(loan, current);
            if (expected >= loan.Principal)
            {
                return loan.Principal;
            }

            if (current == month)
            {
                break;
            }
        }

        return expected;
    }

    /// <summary>
    /// Where <paramref name="loan"/>'s schedule stands in <paramref name="currentMonth"/>, or <c>null</c> without a schedule.
    /// </summary>
    public static RepaymentStanding? Standing(Loan loan, YearMonth currentMonth)
    {
        ArgumentNullException.ThrowIfNull(loan);
        if (Start(loan) is not { } start)
        {
            return null;
        }

        var expected = ExpectedBy(loan, currentMonth);
        var behind = expected > loan.Repaid ? expected - loan.Repaid : Money.Zero(loan.Principal.Currency);
        return new RepaymentStanding(AmountIn(loan, currentMonth < start ? start : currentMonth), start, expected, behind);
    }

    /// <summary>
    /// What <paramref name="loan"/> is overdue in <paramref name="currentMonth"/> (attention kind <c>RepaymentBehind</c>, plan 1b B19,
    /// step 13), or <c>null</c> when nothing is: no schedule, a closed loan, or everything expected by the end of the month before the
    /// current one repaid. The current month is due during the month (as B7 for plans), so a loan behind only in the current month is
    /// not overdue.
    /// </summary>
    /// <remarks>
    /// Overdue = max(0, <see cref="ExpectedBy"/> the month before <paramref name="currentMonth"/> - repaid). Since = the first month M
    /// from the schedule's start with expected by M above repaid: the oldest installment not covered, never after the month before the
    /// current one.
    /// </remarks>
    public static RepaymentOverdue? Overdue(Loan loan, YearMonth currentMonth)
    {
        ArgumentNullException.ThrowIfNull(loan);
        if (Start(loan) is not { } start || currentMonth == YearMonth.MinValue)
        {
            return null;
        }

        var previous = currentMonth.Previous();
        var expected = Money.Zero(loan.Principal.Currency);
        for (var month = start; month <= previous; month = month.Next())
        {
            expected += AmountIn(loan, month);
            if (expected > loan.Principal)
            {
                expected = loan.Principal;
            }

            if (expected > loan.Repaid)
            {
                return new RepaymentOverdue(ExpectedBy(loan, previous) - loan.Repaid, month);
            }

            // Expected never rises above the principal, so a loan repaid up to it is never overdue later.
            if (expected == loan.Principal)
            {
                break;
            }
        }

        return null;
    }

    /// <summary>
    /// The first month before <paramref name="currentMonth"/> in which a loan of <paramref name="before"/> that has a schedule there
    /// expects a different figure in <paramref name="after"/>, or <c>null</c> (invariant 6, plan 1b B8). A loan without a schedule in
    /// <paramref name="before"/> has no past periods; a loan missing in <paramref name="after"/>, or without a schedule there, expects
    /// nothing.
    /// </summary>
    public static YearMonth? FirstChangedPastMonth(IEnumerable<Loan> before, IReadOnlyCollection<Loan> after, YearMonth currentMonth)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        YearMonth? first = null;
        foreach (var earlier in before)
        {
            if (Start(earlier) is not { } earlierStart)
            {
                continue;
            }

            var later = after.FirstOrDefault(loan => loan.LoanId == earlier.LoanId);
            var laterStart = later is null ? null : Start(later);
            var month = laterStart < earlierStart ? laterStart.Value : earlierStart;

            // Running sums, both capped at the principal, compared month by month from the earlier of the two starts.
            var was = 0m;
            var now = 0m;
            var principal = earlier.Principal.Amount;
            for (; month < currentMonth && (first is null || month < first); month = month.Next())
            {
                was = Math.Min(principal, was + AmountIn(earlier, month).Amount);
                now = later is null ? 0m : Math.Min(later.Principal.Amount, now + AmountIn(later, month).Amount);
                if (was != now)
                {
                    first = month;
                    break;
                }
            }
        }

        return first;
    }
}

/// <summary>Where a loan's repayment plan stands in the current month (plan 1b B13, B19). Every amount is in the lender's currency.</summary>
/// <param name="Amount">The monthly amount in force in the current month, or the first version's when the schedule starts later.</param>
/// <param name="From">The month the schedule starts: its earliest version.</param>
/// <param name="ExpectedByNow">Expected repaid by the end of the current month (zero before the start), never above the principal.</param>
/// <param name="Behind">max(0, <paramref name="ExpectedByNow"/> - repaid).</param>
public sealed record RepaymentStanding(Money Amount, YearMonth From, Money ExpectedByNow, Money Behind);

/// <summary>What a loan's schedule is overdue (plan 1b B19, step 13: attention kind <c>RepaymentBehind</c>). In the lender's currency.</summary>
/// <param name="Amount">Expected by the end of the month before the current one - repaid; above zero.</param>
/// <param name="Since">The first month from the schedule's start whose expected-by figure is above everything repaid.</param>
public sealed record RepaymentOverdue(Money Amount, YearMonth Since);
