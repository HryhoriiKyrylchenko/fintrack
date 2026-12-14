using System.Collections.Immutable;
using FinTrack.Budget.Domain.Accounts;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.State;

/// <summary>
/// Budget's state for one owner, derived only by replaying the journal (ARCHITECTURE 2.3, invariant
/// 10). The one state builder of the context: handlers and queries read balances from here, so a
/// stored projection can later replace the replay without touching them. Pure: no clock, no I/O; today is a
/// parameter (plan 1b B20).
/// </summary>
/// <remarks>
/// <para>
/// Balances follow 4.3: <c>NetContributed</c> = opening balance + deposits + transfers in − spends −
/// transfers out + adjustments up − adjustments down + borrowed into the bucket − repayments paid from it;
/// <c>OutstandingPrincipal</c> = borrowed from the bucket − repaid to it; <c>Available</c> = <c>NetContributed</c> −
/// <c>OutstandingPrincipal</c> (invariant 2). Every amount stays in its bucket's currency; currencies are never added
/// together (invariant 11).
/// </para>
/// <para>
/// Loans (4.4, plan 1b B2, B3) are derived here, never stored: a <see cref="Borrow"/> opens one, each
/// <see cref="Repayment"/> lowers what is outstanding. Invariant 4 holds at every point of the replay order:
/// <see cref="FirstOverRepayment"/> reports the first point at which a repayment exceeded its loan's outstanding
/// principal, including a repayment replayed before its borrow (its lender is not known there, so only the source
/// changes). A loan's repayment plan (B13) is its <see cref="RepaymentPlanChanged"/> versions, gathered by loan ID after the
/// replay like a plan's changes; what it expects is <see cref="RepaymentSchedule"/>'s, and <see cref="FirstPastPeriodChange"/>
/// compares its past months too.
/// </para>
/// <para>
/// Contribution plans (4.5, plan 1b B1, B7, B9) are derived here too: <see cref="Apply"/> records each definition entry and
/// each contribution linked to a plan, and <see cref="Plans"/> gathers them by plan ID, so a change replayed before its
/// <c>PlanCreated</c> (dated earlier) still belongs to its plan. What a plan accrues and owes in the current month is
/// <see cref="PlanSchedule"/>'s; <see cref="FirstPastPeriodChange"/> compares the past months of two states (invariant 6, B8).
/// </para>
/// <para>
/// Limits (4.6, plan 1b B12) are replayed from <see cref="LimitChanged"/> entries: per bucket a history of changes in replay order,
/// read by <see cref="LimitOn"/> (the latest change dated on or before the day, the later in replay order of one day). The state also
/// records each bucket's <c>NetContributed</c> after every entry that changed it, and each checked entry (a <see cref="Deposit"/>, the
/// receiving side of a <see cref="Transfer"/>, a <see cref="Borrow"/> into a bucket) with its <c>NetContributed</c> right after it.
/// <see cref="LimitBreaches"/> compares those with the whole limit history afterwards, never during the replay, so the order of a deposit
/// and a <c>LimitChanged</c> of the same day does not matter. Opening balances, adjustments, reversals, spends and repayments are not
/// checked. Each plan gets its bucket's histories and earlier plans (<see cref="PlanCap"/>) for its limit cap.
/// </para>
/// <para>
/// Account balances (4.8, plan 2 C2) are replayed from <see cref="BalanceObserved"/> entries, kept in replay order and keyed by
/// account ID (accounts are documents of their own and not needed here); <see cref="AccountBalanceOn"/> reads them. An observation moves
/// no money.
/// </para>
/// <para>
/// Invariant 1 holds at every point of the replay order (D2): each balance remembers the first date its
/// <c>Available</c> went below zero, and <see cref="FirstOverdraft"/> reports the earliest such date of a
/// savings bucket. A command checks it on the replay that includes its new entry; investment buckets may
/// go below zero (4.9).
/// </para>
/// <para>
/// Reversals (D3) are resolved before the replay: every reversed entry and every reversal are left out,
/// so a reversed entry counts as if it never happened at its original date (a reversed transfer voids
/// both sides). <see cref="Apply"/> is for the remaining, effective entries; a reversal applied there
/// changes nothing.
/// </para>
/// </remarks>
public sealed class BudgetState
{
    private readonly IReadOnlyList<BucketBalance> balances;
    private readonly IReadOnlyList<Loan> loans;
    private readonly IReadOnlyList<JournalEntry> planEntries;
    private readonly ImmutableList<BucketPoint<LimitPoint>> limitChanges;
    private readonly ImmutableList<BucketPoint<NetContributedPoint>> netContributedChanges;
    private readonly ImmutableList<CheckedEntry> checkedEntries;
    private readonly ImmutableList<RepaymentPlanChanged> repaymentPlanEntries;
    private readonly ImmutableList<BalanceObserved> observations;
    private IReadOnlyList<Plan>? plans;
    private IReadOnlyList<Loan>? loansWithPlans;
    private IReadOnlyList<LimitBreach>? limitBreaches;
    private Dictionary<BucketId, List<LimitPoint>>? limitsByBucket;
    private Dictionary<BucketId, List<NetContributedPoint>>? netContributedByBucket;

    private BudgetState(
        IReadOnlyList<BucketBalance> balances,
        IReadOnlyList<Loan> loans,
        IReadOnlyList<JournalEntry> planEntries,
        ImmutableList<BucketPoint<LimitPoint>> limitChanges,
        ImmutableList<BucketPoint<NetContributedPoint>> netContributedChanges,
        ImmutableList<CheckedEntry> checkedEntries,
        ImmutableList<RepaymentPlanChanged> repaymentPlanEntries,
        ImmutableList<BalanceObserved> observations,
        OverRepayment? firstOverRepayment,
        DateOnly today)
    {
        this.balances = balances;
        this.loans = loans;
        this.planEntries = planEntries;
        this.limitChanges = limitChanges;
        this.netContributedChanges = netContributedChanges;
        this.checkedEntries = checkedEntries;
        this.repaymentPlanEntries = repaymentPlanEntries;
        this.observations = observations;
        FirstOverRepayment = firstOverRepayment;
        Today = today;
    }

    /// <summary>One balance per bucket, in the order the buckets were given.</summary>
    public IReadOnlyList<BucketBalance> Balances => balances;

    /// <summary>
    /// Every loan opened by an effective borrow, open and closed, in the replay order of their borrows, each with its effective
    /// repayment-plan versions (whatever their dates, B13).
    /// </summary>
    public IReadOnlyList<Loan> Loans => loansWithPlans ??= WithRepaymentPlans(loans, repaymentPlanEntries);

    /// <summary>
    /// Every plan created by an effective <c>PlanCreated</c>, in the replay order of their creation, with its effective
    /// changes and linked contributions (whatever their dates).
    /// </summary>
    public IReadOnlyList<Plan> Plans => plans ??= BuildPlans(planEntries, LimitsByBucket, NetContributedByBucket);

    /// <summary>
    /// The checked entries (a deposit, the receiving side of a transfer, a borrow into a bucket; plan 1b B12) after which their bucket's
    /// <c>NetContributed</c> was above the limit in force at their date, judged against the whole limit history, in replay order. A
    /// writer refuses a command when one of its own entries is among them (<see cref="BudgetErrorCodes.BucketLimitExceeded"/>).
    /// </summary>
    public IReadOnlyList<LimitBreach> LimitBreaches => limitBreaches ??= [.. checkedEntries
        .Where(entry => LimitOn(entry.BucketId, entry.Date) is { } limit && entry.NetContributed > limit)
        .Select(entry => new LimitBreach(entry.EntryId, entry.BucketId, entry.Date))];

    private Dictionary<BucketId, List<LimitPoint>> LimitsByBucket => limitsByBucket ??= limitChanges
        .GroupBy(change => change.BucketId)
        .ToDictionary(group => group.Key, group => group.Select(change => change.Point).ToList());

    /// <summary>The month of <see cref="Today"/>: the current month of every plan (plan 1b B6).</summary>
    public YearMonth CurrentMonth => YearMonth.FromDate(Today);

    /// <summary>
    /// The first point in replay order at which a repayment exceeded its loan's outstanding principal, or was replayed
    /// before its borrow (invariant 4), or <c>null</c>. A journal that respects invariant 4 has none.
    /// </summary>
    public OverRepayment? FirstOverRepayment { get; }

    /// <summary>
    /// Today in the owner's time zone: the day this state is for (plan 1b B20). It gives the current month that
    /// plan dues need (<see cref="CurrentMonth"/>); no balance depends on it.
    /// </summary>
    public DateOnly Today { get; }

    /// <summary>
    /// The earliest point at which a savings bucket was below zero (the earliest date, then the first
    /// bucket in order), or <c>null</c> when none ever was. A journal that respects invariant 1 has none.
    /// </summary>
    public Overdraft? FirstOverdraft => balances
        .Where(balance => balance.Kind == BucketKind.Savings && balance.FirstNegativeOn is not null)
        .OrderBy(balance => balance.FirstNegativeOn)
        .Select(balance => new Overdraft(balance.BucketId, balance.FirstNegativeOn!.Value))
        .FirstOrDefault();

    /// <summary>
    /// The state after every entry of <paramref name="journal"/>, applied in replay order (the order
    /// they are given in does not matter), for <paramref name="today"/>.
    /// </summary>
    /// <param name="buckets">The owner's buckets, archived and system ones included.</param>
    /// <param name="journal">The owner's journal, in any order.</param>
    /// <param name="today">Today in the owner's time zone (from the clock and the settings, in Application).</param>
    /// <exception cref="InvalidOperationException">An entry refers to a bucket that is not among <paramref name="buckets"/> (a bug).</exception>
    public static BudgetState Replay(IEnumerable<Bucket> buckets, IEnumerable<JournalEntry> journal, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        ArgumentNullException.ThrowIfNull(journal);

        return ReplayOrder.Sort(Effective(journal.ToList())).Aggregate(Empty(buckets, today), (current, entry) => current.Apply(entry));
    }

    /// <summary>
    /// The state at the end of every month from <paramref name="from"/> through <paramref name="to"/>, oldest first, from one replay
    /// (ARCHITECTURE 4.2, plan 2 C6): the journal is resolved and ordered exactly as <see cref="Replay"/> does, applied once with the same
    /// <see cref="Apply"/>, and the state after the last entry dated on or before a month's day is kept as that month's point. A
    /// checkpoint is therefore the state <see cref="Replay"/> gives for the entries dated through its day plus every reversal, whatever
    /// the reversal's date: as known today, so a reversal dated after a month end of an entry dated before it leaves the entry out of
    /// that month too (4.2), and a backdated entry changes the figures of past months.
    /// </summary>
    /// <remarks>
    /// A month's day is its last day, or <paramref name="today"/> for the month of today ("the current month's point is today's"); the
    /// state's <see cref="Today"/> is that day. Every month in the range has a point: a month without entries repeats the previous
    /// state with its own day, and a month before the first entry has the state without entries (every bucket at zero). The states
    /// are immutable and share their lists, so a point is a reference to a state the replay builds anyway. Entries after the end of
    /// <paramref name="to"/> are never applied.
    /// </remarks>
    /// <param name="buckets">The owner's buckets, archived and system ones included.</param>
    /// <param name="journal">The owner's journal, in any order.</param>
    /// <param name="today">Today in the owner's time zone: the day of the point of its month.</param>
    /// <param name="from">The first month of the range.</param>
    /// <param name="to">The last month of the range, not after the month of <paramref name="today"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="from"/> is after <paramref name="to"/>, or <paramref name="to"/> is after the month of <paramref name="today"/> (bugs: callers refuse a future month first).</exception>
    /// <exception cref="InvalidOperationException">An entry applied refers to a bucket that is not among <paramref name="buckets"/> (a bug).</exception>
    public static IReadOnlyList<MonthEnd> ReplayMonthEnds(IEnumerable<Bucket> buckets, IEnumerable<JournalEntry> journal, DateOnly today, YearMonth from, YearMonth to)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        ArgumentNullException.ThrowIfNull(journal);
        if (from > to)
        {
            throw new ArgumentOutOfRangeException(nameof(from), from, "The first month is after the last.");
        }

        var current = YearMonth.FromDate(today);
        if (to > current)
        {
            throw new ArgumentOutOfRangeException(nameof(to), to, "The last month is after the month of today.");
        }

        var ordered = ReplayOrder.Sort(Effective(journal.ToList()));
        var state = Empty(buckets, today);
        var count = YearMonth.MonthsBetween(from, to) + 1;
        var points = new List<MonthEnd>(count);
        var next = 0;
        for (var offset = 0; offset < count; offset++)
        {
            var month = from.AddMonths(offset);
            var day = month == current ? today : new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
            while (next < ordered.Count && ordered[next].OccurredOn <= day)
            {
                state = state.Apply(ordered[next++]);
            }

            points.Add(new MonthEnd(month, day, state.OnDay(day)));
        }

        return points;
    }

    // The entries that count: not a reversal and not reversed.
    private static IEnumerable<JournalEntry> Effective(List<JournalEntry> entries)
    {
        var reversed = ReversedEntryIds(entries);
        return entries.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id));
    }

    private static BudgetState Empty(IEnumerable<Bucket> buckets, DateOnly today) =>
        new([.. buckets.Select(BucketBalance.Empty)], [], [], [], [], [], [], [], firstOverRepayment: null, today);

    // The same state for another day: only Today changes (a checkpoint's day is not the replay's today).
    private BudgetState OnDay(DateOnly day) =>
        day == Today
            ? this
            : new BudgetState(balances, loans, planEntries, limitChanges, netContributedChanges, checkedEntries, repaymentPlanEntries, observations, FirstOverRepayment, day);

    /// <summary>The IDs of the entries that a reversal in <paramref name="journal"/> cancels.</summary>
    public static IReadOnlySet<Guid> ReversedEntryIds(IEnumerable<JournalEntry> journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        return journal.OfType<Reversal>().Select(reversal => reversal.ReversedEntryId.Value).ToHashSet();
    }

    /// <summary>The state after one more entry. Apply entries in replay order; <see cref="Replay"/> does that.</summary>
    /// <exception cref="InvalidOperationException">The entry refers to an unknown bucket, or its type is not known here (bugs).</exception>
    public BudgetState Apply(JournalEntry entry) => entry switch
    {
        OpeningBalance opening => With(opening.BucketId, opening.OccurredOn, balance => balance with
        {
            NetContributed = balance.NetContributed + opening.Amount,
            HasOpeningBalance = true,
        }),
        Deposit deposit => With(deposit.BucketId, deposit.OccurredOn, balance => balance with
            {
                NetContributed = balance.NetContributed + deposit.Amount,
                Deposited = balance.Deposited + deposit.Amount,
            })
            .Checked(deposit, deposit.BucketId)
            .WithPlanEntry(deposit.PlanId is null ? null : deposit),
        Spend spend => With(spend.BucketId, spend.OccurredOn, balance => balance with
        {
            NetContributed = balance.NetContributed - spend.Amount,
        }),
        Adjustment { Direction: AdjustmentDirection.Increase } increase => With(increase.BucketId, increase.OccurredOn, balance => balance with
        {
            NetContributed = balance.NetContributed + increase.Amount,
            AdjustedIn = balance.AdjustedIn + increase.Amount,
        }),
        Adjustment { Direction: AdjustmentDirection.Decrease } decrease => With(decrease.BucketId, decrease.OccurredOn, balance => balance with
        {
            NetContributed = balance.NetContributed - decrease.Amount,
            AdjustedOut = balance.AdjustedOut + decrease.Amount,
        }),
        Transfer transfer => With(transfer.FromBucketId, transfer.OccurredOn, balance => balance with
            {
                NetContributed = balance.NetContributed - transfer.FromAmount,
            })
            .With(transfer.ToBucketId, transfer.OccurredOn, balance => balance with
            {
                NetContributed = balance.NetContributed + transfer.ToAmount,
            })
            .Checked(transfer, transfer.ToBucketId)
            .WithPlanEntry(transfer.PlanId is null ? null : transfer),
        Borrow borrow => Borrowed(borrow),
        Repayment repayment => Repaid(repayment),
        PlanCreated or PlanAmountChanged or PlanEndChanged or PlanPaused or PlanPauseChanged or ShortfallWaived => WithPlanEntry(entry),
        LimitChanged changed => WithLimit(changed),
        RepaymentPlanChanged changed => Copy(repaymentPlanEntries: repaymentPlanEntries.Add(changed)),
        BalanceObserved observed => Copy(observations: observations.Add(observed)),
        Reversal => this,
        _ => throw new InvalidOperationException($"The state builder does not know the entry type {entry?.GetType().Name}."),
    };

    /// <summary>The balance of <paramref name="bucketId"/>.</summary>
    /// <exception cref="InvalidOperationException">The bucket is unknown (a bug).</exception>
    public BucketBalance BalanceOf(BucketId bucketId) =>
        balances.FirstOrDefault(balance => balance.BucketId == bucketId)
        ?? throw new InvalidOperationException($"Bucket {bucketId} is not part of this state.");

    /// <summary>
    /// The limit of <paramref name="bucketId"/> in force on <paramref name="day"/> (plan 1b B12): the latest effective
    /// <c>LimitChanged</c> dated on or before it, the later in replay order of several dated that day; <c>null</c> without a limit.
    /// </summary>
    public Money? LimitOn(BucketId bucketId, DateOnly day) => LimitHistory.LimitOn(LimitsOf(bucketId), day);

    /// <summary>The effective <c>LimitChanged</c> entries of <paramref name="bucketId"/>, in replay order (by date, oldest first).</summary>
    public IReadOnlyList<LimitPoint> LimitsOf(BucketId bucketId) =>
        LimitsByBucket.TryGetValue(bucketId, out var history) ? history : [];

    /// <summary>
    /// The <c>NetContributed</c> of <paramref name="bucketId"/> after each effective entry that changed it, in replay order (by date,
    /// oldest first); empty when nothing changed it.
    /// </summary>
    public IReadOnlyList<NetContributedPoint> NetContributedOf(BucketId bucketId) =>
        NetContributedByBucket.TryGetValue(bucketId, out var history) ? history : [];

    /// <summary>
    /// The day from which <paramref name="bucketId"/> has been at its limit without a break through <see cref="Today"/>
    /// (<see cref="LimitHistory.ReachedSince"/>; attention kind <c>LimitReached</c>, plan 1b B19), or <c>null</c> when no limit is in
    /// force today or its <c>NetContributed</c> today is below it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The bucket is unknown (a bug).</exception>
    public DateOnly? LimitReachedSince(BucketId bucketId) =>
        LimitHistory.ReachedSince(LimitsOf(bucketId), NetContributedOf(bucketId), Today, BalanceOf(bucketId).NetContributed.Currency);

    /// <summary>
    /// The balance of <paramref name="accountId"/> on <paramref name="day"/> (ARCHITECTURE 4.8, plan 2 C2): its latest effective
    /// <see cref="BalanceObserved"/> dated on or before the day, the later in replay order of several dated that day; <c>null</c> when it has
    /// none by then. Observations are kept in replay order, so the last one dated on or before the day is it.
    /// </summary>
    public ObservedBalance? AccountBalanceOn(AccountId accountId, DateOnly day) =>
        observations.LastOrDefault(observed => observed.AccountId == accountId && observed.OccurredOn <= day) is { } latest
            ? new ObservedBalance(latest.AccountId, latest.Balance, latest.OccurredOn)
            : null;

    /// <summary>The loan <paramref name="loanId"/>, or <c>null</c> when no effective borrow opened it (yet, in replay order).</summary>
    public Loan? FindLoan(LoanId loanId) => Loans.FirstOrDefault(loan => loan.LoanId == loanId);

    /// <summary>Where <paramref name="loan"/>'s repayment plan stands in <see cref="CurrentMonth"/>, or <c>null</c> without one (B13).</summary>
    public RepaymentStanding? RepaymentStandingOf(Loan loan) => RepaymentSchedule.Standing(loan, CurrentMonth);

    /// <summary>The plan <paramref name="planId"/>, or <c>null</c> when no effective <c>PlanCreated</c> created it.</summary>
    public Plan? FindPlan(PlanId planId) => Plans.FirstOrDefault(plan => plan.PlanId == planId);

    /// <summary>Where <paramref name="plan"/> stands in <see cref="CurrentMonth"/>.</summary>
    public PlanStanding StandingOf(Plan plan) => PlanSchedule.Standing(plan, CurrentMonth);

    /// <summary>
    /// The first month before <see cref="CurrentMonth"/> in which a plan of this state accrues differently in
    /// <paramref name="after"/>, or a loan's repayment plan expects a different figure by its end, or <c>null</c> (invariant 6,
    /// plan 1b B8, B13). A plan only in <paramref name="after"/> is new and has no periods to change; a plan missing there accrues
    /// nothing. Likewise a loan without a repayment plan here has no past periods, and one missing or without a plan there expects
    /// nothing.
    /// </summary>
    public YearMonth? FirstPastPeriodChange(BudgetState after)
    {
        ArgumentNullException.ThrowIfNull(after);
        var plan = PlanSchedule.FirstChangedPastMonth(Plans, after.Plans, CurrentMonth);
        var schedule = RepaymentSchedule.FirstChangedPastMonth(Loans, after.Loans, CurrentMonth);
        if (plan is null || schedule is null)
        {
            return plan ?? schedule;
        }

        return schedule < plan ? schedule : plan;
    }

    // A plan's creation, versions, end, pauses and waivers, and its contributions, gathered by plan ID. Creations and pauses come
    // first, so a change replayed before what it changes (dated earlier) still belongs to it; the rest are in replay order, so the
    // latest end, the latest change of a pause and the later of two versions from the same month win. An entry of a plan or a pause
    // that no effective entry created is left out: the handlers never write one, and an entry with dependents cannot be reversed (B5).
    // Last, each plan of a bucket that ever had a limit gets what its cap needs: the bucket's histories and the bucket's plans created
    // before it (B12).
    private static List<Plan> BuildPlans(
        IReadOnlyList<JournalEntry> entries,
        Dictionary<BucketId, List<LimitPoint>> limits,
        Dictionary<BucketId, List<NetContributedPoint>> netContributed)
    {
        var built = entries.OfType<PlanCreated>()
            .Select(created => new Plan(
                created.PlanId,
                created.BucketId,
                created.ValidFrom,
                created.ValidTo,
                created.OccurredOn,
                [new PlanVersion(created.EntryId, created.ValidFrom, created.Amount)],
                Money.Zero(created.Amount.Currency)))
            .ToList();

        var contributions = new Dictionary<PlanId, List<PlanContribution>>();
        foreach (var paused in entries.OfType<PlanPaused>())
        {
            Change(built, paused.PlanId, plan => plan with { Pauses = [.. plan.Pauses, new PlanPause(paused.PauseId, paused.From, paused.To, paused.Mode)] });
        }

        foreach (var entry in entries)
        {
            switch (entry)
            {
                case PlanAmountChanged changed:
                    Change(built, changed.PlanId, plan => plan with { Versions = [.. plan.Versions, new PlanVersion(changed.EntryId, changed.From, changed.Amount)] });
                    break;
                case PlanEndChanged ended:
                    Change(built, ended.PlanId, plan => plan with { ValidTo = ended.ValidTo });
                    break;
                case PlanPauseChanged pauseChanged when built.Find(plan => plan.Pauses.Any(pause => pause.PauseId == pauseChanged.PauseId)) is { } owner:
                    Change(built, owner.PlanId, plan => plan with
                    {
                        Pauses = [.. plan.Pauses.Select(pause => pause.PauseId == pauseChanged.PauseId
                            ? pause with { From = pauseChanged.From, To = pauseChanged.To, Mode = pauseChanged.Mode }
                            : pause)],
                    });
                    break;
                case ShortfallWaived waived:
                    Change(built, waived.PlanId, plan => plan with { Waivers = [.. plan.Waivers, new PlanWaiver(YearMonth.FromDate(waived.OccurredOn), waived.Amount)] });
                    break;
                case Deposit { PlanId: { } linked } deposit:
                    Change(built, linked, plan => plan with { Contributed = plan.Contributed + deposit.Amount });
                    Contribute(contributions, linked, deposit.OccurredOn, deposit.Amount);
                    break;
                case Transfer { PlanId: { } linked } transfer:
                    Change(built, linked, plan => plan with { Contributed = plan.Contributed + transfer.ToAmount });
                    Contribute(contributions, linked, transfer.OccurredOn, transfer.ToAmount);
                    break;
            }
        }

        for (var index = 0; index < built.Count; index++)
        {
            var plan = built[index] = WithContributions(built[index], contributions);
            if (limits.TryGetValue(plan.BucketId, out var history))
            {
                var earlier = built.Take(index).Where(other => other.BucketId == plan.BucketId).ToList();
                built[index] = plan with { Cap = new PlanCap(history, netContributed.TryGetValue(plan.BucketId, out var points) ? points : [], earlier) };
            }
        }

        return built;
    }

    private Dictionary<BucketId, List<NetContributedPoint>> NetContributedByBucket => netContributedByBucket ??= netContributedChanges
        .GroupBy(change => change.BucketId)
        .ToDictionary(group => group.Key, group => group.Select(change => change.Point).ToList());

    // Notes a dated contribution of a plan, in replay order; a plan no effective entry created is dropped when they are attached.
    private static void Contribute(Dictionary<PlanId, List<PlanContribution>> contributions, PlanId planId, DateOnly occurredOn, Money amount)
    {
        if (!contributions.TryGetValue(planId, out var list))
        {
            contributions[planId] = list = [];
        }

        list.Add(new PlanContribution(occurredOn, amount));
    }

    private static Plan WithContributions(Plan plan, Dictionary<PlanId, List<PlanContribution>> contributions) =>
        contributions.TryGetValue(plan.PlanId, out var dated) ? plan with { Contributions = dated } : plan;

    // Applies a change to the plan with this ID, if there is one.
    private static void Change(List<Plan> plans, PlanId planId, Func<Plan, Plan> change)
    {
        var index = plans.FindIndex(plan => plan.PlanId == planId);
        if (index >= 0)
        {
            plans[index] = change(plans[index]);
        }
    }

    private BudgetState WithPlanEntry(JournalEntry? entry) =>
        entry is null ? this : Copy(planEntries: [.. planEntries, entry]);

    private BudgetState WithLimit(LimitChanged changed) =>
        Copy(limitChanges: limitChanges.Add(new BucketPoint<LimitPoint>(changed.BucketId, new LimitPoint(changed.OccurredOn, changed.Limit))));

    // A checked entry (B12) and its bucket's NetContributed right after it; judged against the limits only by LimitBreaches.
    private BudgetState Checked(JournalEntry entry, BucketId bucketId) =>
        Copy(checkedEntries: checkedEntries.Add(new CheckedEntry(entry.EntryId, bucketId, entry.OccurredOn, BalanceOf(bucketId).NetContributed)));

    private BudgetState Copy(
        IReadOnlyList<BucketBalance>? balances = null,
        IReadOnlyList<Loan>? loans = null,
        IReadOnlyList<JournalEntry>? planEntries = null,
        ImmutableList<BucketPoint<LimitPoint>>? limitChanges = null,
        ImmutableList<BucketPoint<NetContributedPoint>>? netContributedChanges = null,
        ImmutableList<CheckedEntry>? checkedEntries = null,
        ImmutableList<RepaymentPlanChanged>? repaymentPlanEntries = null,
        ImmutableList<BalanceObserved>? observations = null,
        OverRepayment? firstOverRepayment = null) =>
        new(
            balances ?? this.balances,
            loans ?? this.loans,
            planEntries ?? this.planEntries,
            limitChanges ?? this.limitChanges,
            netContributedChanges ?? this.netContributedChanges,
            checkedEntries ?? this.checkedEntries,
            repaymentPlanEntries ?? this.repaymentPlanEntries,
            observations ?? this.observations,
            firstOverRepayment ?? FirstOverRepayment,
            Today);

    // Each loan with the versions of its repayment plan, gathered by loan ID once the replay is complete, so a version replayed before
    // its borrow (dated earlier) still belongs to it. A version of a loan no effective borrow opened is left out: the handlers never
    // write one, and a borrow with an effective version cannot be reversed (B5).
    private static List<Loan> WithRepaymentPlans(IReadOnlyList<Loan> loans, ImmutableList<RepaymentPlanChanged> versions)
    {
        var byLoan = versions.ToLookup(version => version.LoanId);
        return [.. loans.Select(loan => byLoan[loan.LoanId] is var plan && plan.Any()
            ? loan with { RepaymentPlan = [.. plan.Select(version => new RepaymentVersion(version.From, version.Amount))] }
            : loan)];
    }

    // A borrow: the lender lends (its Available falls), the destination receives like a transfer in, a loan opens.
    private BudgetState Borrowed(Borrow borrow)
    {
        var state = With(borrow.LenderBucketId, borrow.OccurredOn, balance => balance with
        {
            OutstandingPrincipal = balance.OutstandingPrincipal + borrow.Principal,
        });
        if (borrow.ToBucketId is { } destination)
        {
            state = state.With(destination, borrow.OccurredOn, balance => balance with
            {
                NetContributed = balance.NetContributed + borrow.Principal,
            })
            .Checked(borrow, destination);
        }

        var loan = new Loan(borrow.LoanId, borrow.LenderBucketId, borrow.ToBucketId, borrow.Principal, borrow.OccurredOn, Money.Zero(borrow.Principal.Currency), ClosedOn: null);
        return state.Copy(loans: [.. state.loans, loan]);
    }

    // A repayment: the source pays like a transfer out, the lender's outstanding principal falls, the loan closes at
    // zero. A repayment of a loan not opened yet in replay order, or one that goes below zero, breaks invariant 4.
    private BudgetState Repaid(Repayment repayment)
    {
        var state = this;
        if (repayment.FromBucketId is { } source)
        {
            state = state.With(source, repayment.OccurredOn, balance => balance with
            {
                NetContributed = balance.NetContributed - repayment.Amount,
            });
        }

        var index = state.IndexOfLoan(repayment.LoanId);
        if (index < 0)
        {
            return state.WithOverRepayment(repayment.LoanId, repayment.OccurredOn);
        }

        var loan = state.loans[index];
        var repaid = loan with { Repaid = loan.Repaid + repayment.Amount };
        repaid = repaid with { ClosedOn = repaid.Status == LoanStatus.Closed ? repayment.OccurredOn : null };

        state = state.With(loan.LenderBucketId, repayment.OccurredOn, balance => balance with
        {
            OutstandingPrincipal = balance.OutstandingPrincipal - repayment.Amount,
        });
        var changedLoans = state.loans.ToArray();
        changedLoans[index] = repaid;
        state = state.Copy(loans: changedLoans);

        return repaid.Outstanding.Amount < 0m ? state.WithOverRepayment(repayment.LoanId, repayment.OccurredOn) : state;
    }

    private int IndexOfLoan(LoanId loanId)
    {
        for (var position = 0; position < loans.Count; position++)
        {
            if (loans[position].LoanId == loanId)
            {
                return position;
            }
        }

        return -1;
    }

    // Only the first break counts: entries are applied in replay order, so it is the earliest.
    private BudgetState WithOverRepayment(LoanId loanId, DateOnly date) =>
        FirstOverRepayment is null ? Copy(firstOverRepayment: new OverRepayment(loanId, date)) : this;

    // Applies a change to one bucket, records the first date its Available goes below zero, and its NetContributed when it changed.
    private BudgetState With(BucketId bucketId, DateOnly occurredOn, Func<BucketBalance, BucketBalance> change)
    {
        var index = -1;
        for (var position = 0; position < balances.Count; position++)
        {
            if (balances[position].BucketId == bucketId)
            {
                index = position;
                break;
            }
        }

        if (index < 0)
        {
            throw new InvalidOperationException($"An entry refers to bucket {bucketId}, which is not part of this state.");
        }

        var changed = balances.ToArray();
        var before = changed[index];
        var balance = change(before);
        if (balance.FirstNegativeOn is null && balance.Available.Amount < 0m)
        {
            balance = balance with { FirstNegativeOn = occurredOn };
        }

        changed[index] = balance;
        return balance.NetContributed == before.NetContributed
            ? Copy(balances: changed)
            : Copy(
                balances: changed,
                netContributedChanges: netContributedChanges.Add(new BucketPoint<NetContributedPoint>(bucketId, new NetContributedPoint(occurredOn, balance.NetContributed))));
    }
}

/// <summary>One month-end checkpoint of <see cref="BudgetState.ReplayMonthEnds"/> (plan 2 C6).</summary>
/// <param name="Month">The month.</param>
/// <param name="Day">The day the state is for: the month's last day, or today for the month of today. It is the state's <see cref="BudgetState.Today"/>.</param>
/// <param name="State">The state after every entry dated on or before <paramref name="Day"/> plus every reversal, as known today.</param>
public sealed record MonthEnd(YearMonth Month, DateOnly Day, BudgetState State);

/// <summary>One bucket's balances (ARCHITECTURE 4.3), all in the bucket's currency.</summary>
/// <param name="BucketId">The bucket.</param>
/// <param name="Kind">Savings or investment (only savings buckets must never go below zero).</param>
/// <param name="NetContributed">Opening balance + deposits + transfers in − spends − transfers out + adjustments up − adjustments down + borrowed into the bucket − repayments paid from it.</param>
/// <param name="OutstandingPrincipal">Principal lent from this bucket and not repaid yet (plan 1b B3).</param>
/// <param name="Deposited">The sum of deposits: the only income (invariant 5).</param>
/// <param name="AdjustedIn">The sum of adjustments up (plan 1b B14): never income, kept apart for the reports.</param>
/// <param name="AdjustedOut">The sum of adjustments down, above zero.</param>
/// <param name="HasOpeningBalance">Whether the bucket has an opening balance (D13: at most one).</param>
/// <param name="FirstNegativeOn">The first date in replay order on which <see cref="Available"/> was below zero, or <c>null</c>.</param>
public sealed record BucketBalance(
    BucketId BucketId,
    BucketKind Kind,
    Money NetContributed,
    Money OutstandingPrincipal,
    Money Deposited,
    Money AdjustedIn,
    Money AdjustedOut,
    bool HasOpeningBalance,
    DateOnly? FirstNegativeOn)
{
    /// <summary><c>NetContributed</c> − <c>OutstandingPrincipal</c>: what can be spent or moved.</summary>
    public Money Available => NetContributed - OutstandingPrincipal;

    /// <summary>All zero, in the bucket's currency.</summary>
    public static BucketBalance Empty(Bucket bucket)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        var zero = Money.Zero(bucket.Currency);
        return new BucketBalance(bucket.BucketId, bucket.Kind, zero, zero, zero, zero, zero, HasOpeningBalance: false, FirstNegativeOn: null);
    }
}

/// <summary>An account's balance as last observed (plan 2 C2): what it held, in its currency, and the day it was read.</summary>
/// <param name="AccountId">The account.</param>
/// <param name="Balance">The observed balance, zero or above, in the account's currency.</param>
/// <param name="ObservedOn">The day of the observation (its <c>OccurredOn</c>).</param>
public sealed record ObservedBalance(AccountId AccountId, Money Balance, DateOnly ObservedOn);

/// <summary>A savings bucket below zero at some point of the replay order (invariant 1 broken).</summary>
/// <param name="BucketId">The bucket.</param>
/// <param name="Date">The first date on which it was below zero.</param>
public sealed record Overdraft(BucketId BucketId, DateOnly Date);

/// <summary>A checked entry that left its bucket's <c>NetContributed</c> above the limit in force at its date (plan 1b B12).</summary>
/// <param name="EntryId">The entry: a deposit, a transfer (its receiving side) or a borrow into the bucket.</param>
/// <param name="BucketId">The bucket above its limit.</param>
/// <param name="Date">The entry's date.</param>
public sealed record LimitBreach(JournalEntryId EntryId, BucketId BucketId, DateOnly Date);

// One bucket's point of a history (a limit change, a NetContributed after an entry), in replay order.
internal sealed record BucketPoint<TPoint>(BucketId BucketId, TPoint Point);

// A checked entry (B12) with its bucket's NetContributed right after it.
internal sealed record CheckedEntry(JournalEntryId EntryId, BucketId BucketId, DateOnly Date, Money NetContributed);

/// <summary>A repayment above its loan's outstanding principal at some point of the replay order (invariant 4 broken).</summary>
/// <param name="LoanId">The loan.</param>
/// <param name="Date">The first date on which it happened.</param>
public sealed record OverRepayment(LoanId LoanId, DateOnly Date);
