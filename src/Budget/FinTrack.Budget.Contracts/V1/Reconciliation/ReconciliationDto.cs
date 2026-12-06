using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Contracts.V1.Reconciliation;

/// <summary>
/// The reconciliation of one currency on one day (<see cref="GetReconciliation"/>), version 1 of the contract. All amounts are in
/// <paramref name="Currency"/>; currencies are never added to one another.
/// </summary>
/// <remarks>
/// <para>
/// What counts on the buckets side: savings buckets (the <c>Unallocated</c> bucket of the currency included) that are active, and archived
/// ones that held a non-zero amount on the day (a bucket archived after a past day could have held money then). Investment buckets are
/// left out until phase 3: they hold what was invested, not what a broker shows, so the difference would only be market movement.
/// </para>
/// <para>
/// What counts on the accounts side: accounts that are active, and archived ones whose balance on the day was non-zero. An archived
/// account never makes a balance missing.
/// </para>
/// </remarks>
/// <param name="Currency">The currency of this row; JSON: its code. One row per currency of the buckets and accounts that count, ordered by code.</param>
/// <param name="BucketsAvailable">
/// The sum of <c>Available</c> (net contributed minus outstanding principal of loans lent out) of the savings buckets that count, after every
/// entry dated on or before the day, as known today. Zero when no bucket of this currency counts. <c>Available</c> and not net contributed,
/// because a borrow into another bucket would otherwise count twice and money lent to the outside is in no account.
/// </param>
/// <param name="Accounts">
/// The accounts that count in this currency, as created (oldest first, ties by ID), each with its balance on the day. Empty when none
/// counts, which gives <see cref="Reason"/> <c>reconciliation.no_accounts</c>. An account whose <see cref="ReconciliationAccountDto.Balance"/>
/// is <c>null</c> has no recorded balance on or before the day: these are the accounts that make <see cref="Reason"/>
/// <c>reconciliation.balance_missing</c>.
/// </param>
/// <param name="Difference">
/// The sum of the accounts' balances minus <paramref name="BucketsAvailable"/>: positive when the accounts hold more than the buckets
/// account for. <c>null</c> exactly when <paramref name="Reason"/> is set (all or nothing: a total without one of its accounts would be wrong).
/// </param>
/// <param name="Reason">
/// Why <paramref name="Difference"/> is missing, as an error code, or <c>null</c> when it is given. The first that applies:
/// <c>reconciliation.no_accounts</c> (no account of this currency counts) or <c>reconciliation.balance_missing</c> (an active account has
/// no balance on or before the day; see <paramref name="Accounts"/>). These two are reasons in a successful answer, not errors.
/// </param>
/// <param name="MixedDates">
/// Whether the accounts' balances were recorded on different days: <c>false</c> when all of them share one day, or when fewer than two
/// accounts have a balance. Computed over the accounts that have a balance, also when <paramref name="Reason"/> is set. The difference is
/// still given; the flag only tells that the figures are not from one moment.
/// </param>
/// <param name="ProposedAdjustment">
/// The adjustment that would make the buckets agree with the accounts, or <c>null</c> when there is no difference (<paramref name="Difference"/>
/// is zero) or none can be given (<paramref name="Reason"/> is set: with <c>reconciliation.balance_missing</c> the accounts' total is partial, with
/// <c>reconciliation.no_accounts</c> there is no accounts' total; either way no adjustment is proposed).
/// </param>
public sealed record ReconciliationDto(
    Currency Currency,
    Money BucketsAvailable,
    IReadOnlyList<ReconciliationAccountDto> Accounts,
    Money? Difference,
    string? Reason,
    bool MixedDates,
    ProposedAdjustmentDto? ProposedAdjustment);

/// <summary>One account of a currency's reconciliation, with the balance it had on the day.</summary>
/// <param name="AccountId">The account's ID (a GUID string in JSON).</param>
/// <param name="Balance">
/// The account's latest recorded balance dated on or before the day (a reversed one does not count; of several on one day, the one recorded
/// last), zero or above, in the row's currency; <c>null</c> when none was recorded by then.
/// </param>
/// <param name="ObservedOn">The day <paramref name="Balance"/> was recorded for (<c>yyyy-MM-dd</c>); <c>null</c> exactly when it is <c>null</c>.</param>
public sealed record ReconciliationAccountDto(Guid AccountId, Money? Balance, DateOnly? ObservedOn);

/// <summary>
/// The one adjustment that would settle a difference, to be confirmed by the owner with <c>AddAdjustment</c>
/// (<c>POST /api/v1/journal/adjustments</c>); nothing has been written. It is dated the day of the reconciliation, and its note is the
/// owner's to give. The amount is the absolute difference and is never zero: with no difference there is no proposal.
/// </summary>
/// <param name="Unallocated">
/// The currency of the <c>Unallocated</c> bucket to send as <c>AddAdjustmentRequest.Unallocated</c> (the bucket is created when the
/// adjustment is written, if it does not exist yet), or <c>null</c> when no bucket is preselected. An increase always names it. A decrease
/// names it only when that adjustment, dated the day of the reconciliation, would be accepted: <c>Unallocated</c> would stay at zero or
/// above on every day from then on (not only on that day), so a decrease of exactly what it holds is proposed. Otherwise the owner must
/// choose a bucket that can bear it.
/// </param>
/// <param name="Amount">The absolute difference, strictly positive, in the row's currency.</param>
/// <param name="Direction">Increase when the accounts hold more than the buckets, decrease when they hold less.</param>
public sealed record ProposedAdjustmentDto(Currency? Unallocated, Money Amount, AdjustmentDirection Direction);
