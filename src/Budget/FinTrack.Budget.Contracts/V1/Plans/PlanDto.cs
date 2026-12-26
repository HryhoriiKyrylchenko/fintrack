using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Contracts.V1.Plans;

/// <summary>
/// One contribution plan as it stands in the current month (ARCHITECTURE 4.5, plan 1b B7, B19), version 1 of the contract. Derived
/// from its <c>PlanCreated</c>, its effective changes, pauses and waivers, the contributions linked to it and its bucket's limit.
/// Every amount is in the bucket's currency.
/// </summary>
/// <param name="Id">The plan's ID: the ID of the <c>PlanCreated</c> entry that created it (the journal's <c>planId</c>).</param>
/// <param name="BucketId">The bucket it saves into.</param>
/// <param name="Amount">The monthly amount in force in the current month, or, when the plan starts later, its first monthly amount.</param>
/// <param name="ValidFrom">The first month that accrues.</param>
/// <param name="ValidTo">The last month as defined, or <c>null</c> without an end; shift pauses move the effective end (<paramref name="EffectiveEnd"/>).</param>
/// <param name="EffectiveEnd">The last month it accrues in after shift pauses, or <c>null</c> (no end, or not known while a shift pause has no last month).</param>
/// <param name="Status">Active, paused in the current month, at its bucket's limit, or ended.</param>
/// <param name="DueNow">What to pay now: everything accrued through the current month minus what was contributed and waived, never below zero.</param>
/// <param name="Shortfall">The part of <paramref name="DueNow"/> from months before the current one: carried over, never a loan.</param>
/// <param name="Prepaid">What was contributed or waived beyond everything accrued so far; it settles later months as they accrue.</param>
/// <param name="CurrentPause">The pause that covers the current month, or <c>null</c>.</param>
public sealed record PlanDto(
    Guid Id,
    Guid BucketId,
    Money Amount,
    YearMonth ValidFrom,
    YearMonth? ValidTo,
    YearMonth? EffectiveEnd,
    PlanStatus Status,
    Money DueNow,
    Money Shortfall,
    Money Prepaid,
    PlanPauseDto? CurrentPause);

/// <summary>A plan with its versions, pauses and period table (plan 1b B19), version 1 of the contract; <see cref="PlanDto"/>'s fields come first.</summary>
/// <param name="Id">The plan's ID.</param>
/// <param name="BucketId">The bucket it saves into.</param>
/// <param name="Amount">The monthly amount in force in the current month, or, when the plan starts later, its first monthly amount.</param>
/// <param name="ValidFrom">The first month that accrues.</param>
/// <param name="ValidTo">The last month as defined, or <c>null</c> without an end.</param>
/// <param name="EffectiveEnd">The last month it accrues in after shift pauses, or <c>null</c>.</param>
/// <param name="Status">Active, paused in the current month, at its bucket's limit, or ended.</param>
/// <param name="DueNow">What to pay now, the current month included.</param>
/// <param name="Shortfall">The part of <paramref name="DueNow"/> from months before the current one.</param>
/// <param name="Prepaid">Credit beyond everything accrued so far.</param>
/// <param name="CurrentPause">The pause that covers the current month, or <c>null</c>.</param>
/// <param name="Versions">The monthly amounts in replay order: the first from <paramref name="ValidFrom"/> (its ID is the plan's), then each change.</param>
/// <param name="Pauses">The pauses with their latest values (their changes are in the journal under <c>planId</c>), in the replay order of their start.</param>
/// <param name="Periods">
/// One row per month from <paramref name="ValidFrom"/> through the effective end when it is known, otherwise through the current
/// month; oldest first; empty for a plan that starts after the current month without a known end. Months after the current one are
/// a projection under the current definitions.
/// </param>
public sealed record PlanDetailDto(
    Guid Id,
    Guid BucketId,
    Money Amount,
    YearMonth ValidFrom,
    YearMonth? ValidTo,
    YearMonth? EffectiveEnd,
    PlanStatus Status,
    Money DueNow,
    Money Shortfall,
    Money Prepaid,
    PlanPauseDto? CurrentPause,
    IReadOnlyList<PlanVersionDto> Versions,
    IReadOnlyList<PlanPauseDto> Pauses,
    IReadOnlyList<PlanPeriodDto> Periods);

/// <summary>One monthly amount of a plan (plan 1b B7), in the bucket's currency.</summary>
/// <param name="Id">The ID of the entry that wrote it: the plan's own ID for the first version, a <c>PlanAmountChanged</c>'s for a later one.</param>
/// <param name="From">The first month the amount applies to.</param>
/// <param name="Amount">The monthly amount, above zero.</param>
/// <param name="SupersededInSameMonth">
/// Whether a later version of the plan, in replay order, starts in the same month: that one wins, so this amount applies to no
/// month. Added in plan 2 step 31.
/// </param>
public sealed record PlanVersionDto(Guid Id, YearMonth From, Money Amount, bool SupersededInSameMonth = false);

/// <summary>A pause of a plan with its latest values (plan 1b B10).</summary>
/// <param name="Id">The pause's ID: the ID of its <c>PlanPaused</c> entry.</param>
/// <param name="From">The first paused month.</param>
/// <param name="To">The last paused month, or <c>null</c> while it lasts until changed.</param>
/// <param name="Mode">Shift (the plan's end moves) or skip (the end stays).</param>
public sealed record PlanPauseDto(Guid Id, YearMonth From, YearMonth? To, PauseMode Mode);

/// <summary>One month of a plan's period table (plan 1b B19). Every amount is in the bucket's currency.</summary>
/// <param name="Month">The month.</param>
/// <param name="Accrued">What it accrues, after pauses and the bucket's limit; for a month after the current one, a projection.</param>
/// <param name="Settled">What contributions and waivers settled of it, oldest months first; for a month after the current one, the prepayment.</param>
/// <param name="State">The month's state.</param>
/// <param name="Waived">The part of <paramref name="Settled"/> that a waiver settled; zero in a waiver's own month and later.</param>
public sealed record PlanPeriodDto(YearMonth Month, Money Accrued, Money Settled, PlanPeriodState State, Money Waived);
