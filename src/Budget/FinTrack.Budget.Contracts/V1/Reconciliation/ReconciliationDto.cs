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
/// <para>
/// What counts is split along the buckets' home accounts into parts, each compared on its own (plan 2 C24): the groups of linked buckets
/// and accounts (<see cref="Groups"/>); the rest, which is the buckets without a counted home account and the savings accounts no counted
/// bucket names; and the spending accounts no counted bucket names, which are wholly unbudgeted. The figures of this row are the totals
/// over everything counted. A past day uses today's home accounts and today's purposes of the accounts: no history of either is kept.
/// Without home accounts and spending accounts the rest is everything. The rest's own sides are <see cref="Rest"/>.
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
/// counts. An account whose <see cref="ReconciliationAccountDto.Balance"/> is <c>null</c> has no recorded balance on or before the day:
/// these are the accounts that make <see cref="Reason"/> <c>reconciliation.balance_missing</c>.
/// </param>
/// <param name="Difference">
/// The sum of the parts' differences: positive when the accounts hold more than the buckets account for, without the money reported as
/// <see cref="Unbudgeted"/>. So, when it is given, the accounts' balances minus <paramref name="BucketsAvailable"/> is this plus
/// <see cref="Unbudgeted"/>. It can be zero because the differences of the parts cancel out. <c>null</c> exactly when <paramref name="Reason"/>
/// is set (all or nothing: a total without one of its parts would be wrong).
/// </param>
/// <param name="Reason">
/// Why <paramref name="Difference"/> is missing, as an error code, or <c>null</c> when it is given. The first that applies:
/// <c>reconciliation.balance_missing</c> (an active account that counts has no balance on or before the day; see
/// <paramref name="Accounts"/>) or <c>reconciliation.no_accounts</c> (the rest has buckets but no account, and
/// one of them holds money or the currency has no account at all). These two are
/// reasons in a successful answer, not errors.
/// </param>
/// <param name="MixedDates">
/// Whether the accounts' balances were recorded on different days: <c>false</c> when all of them share one day, or when fewer than two
/// accounts have a balance. Computed over the accounts that have a balance, also when <paramref name="Reason"/> is set. The difference is
/// still given; the flag only tells that the figures are not from one moment.
/// </param>
/// <param name="ProposedAdjustment">
/// The adjustment that would settle the difference of the rest, <see cref="Rest"/> (the groups carry their own, <see cref="ReconciliationGroupDto.ProposedAdjustment"/>).
/// <c>null</c> when the rest has no difference or none can be computed (a balance of the rest is missing, or
/// <c>reconciliation.no_accounts</c> applies to it). It can be given while <paramref name="Difference"/> is
/// <c>null</c> because of another part, or zero because the parts cancel out.
/// </param>
public sealed record ReconciliationDto(
    Currency Currency,
    Money BucketsAvailable,
    IReadOnlyList<ReconciliationAccountDto> Accounts,
    Money? Difference,
    string? Reason,
    bool MixedDates,
    ProposedAdjustmentDto? ProposedAdjustment)
{
    /// <summary>
    /// The money of this currency that no bucket accounts for and that is no error: what the groups with a spending account hold beyond their
    /// buckets, plus the balances of the spending accounts no counted bucket names. Zero when there is none, never <c>null</c>. It sums what
    /// is known: with <see cref="Reason"/> <c>reconciliation.balance_missing</c> it may be partial.
    /// </summary>
    public required Money Unbudgeted { get; init; }

    /// <summary>
    /// The groups of linked buckets and accounts, ordered by their oldest bucket; empty when no counted bucket has a counted home account.
    /// </summary>
    public IReadOnlyList<ReconciliationGroupDto> Groups { get; init; } = [];

    /// <summary>
    /// The rest (plan 2 C24): what counts and is in no group, without the unlinked spending accounts. Always given; it may have neither a
    /// bucket nor an account, and its difference is then zero. Its proposal is the row's <see cref="ProposedAdjustment"/>.
    /// </summary>
    public required ReconciliationRestDto Rest { get; init; }
}

/// <summary>
/// One group of a currency's reconciliation (plan 2 C24): the buckets and accounts connected by the buckets' home accounts, compared on
/// their own. It has at least one bucket and one account. All amounts are in the row's currency.
/// </summary>
/// <param name="BucketIds">The group's buckets, in creation order (by ID); archived ones that count included.</param>
/// <param name="Accounts">The group's accounts, in the order of <see cref="ReconciliationDto.Accounts"/>, each with its balance on the day.</param>
/// <param name="BucketsAvailable">The sum of the buckets' <c>Available</c> on the day.</param>
/// <param name="Difference">
/// The accounts' balances minus <paramref name="BucketsAvailable"/>, except that in a group with a spending account a surplus is
/// <paramref name="Unbudgeted"/> and the difference is then zero: a negative difference means that money of the buckets is missing.
/// <c>null</c> exactly when <paramref name="Reason"/> is set.
/// </param>
/// <param name="Unbudgeted">What a group with a spending account holds beyond its buckets; zero otherwise, and when <paramref name="Reason"/> is set.</param>
/// <param name="Reason">
/// <c>reconciliation.balance_missing</c> when an active account of the group has no balance on or before the day, otherwise <c>null</c>.
/// </param>
/// <param name="ProposedAdjustment">
/// The adjustment that would settle the group's difference, or <c>null</c> when there is none (<paramref name="Difference"/> is zero or
/// <c>null</c>). It targets the group's <c>Unallocated</c> bucket when that is in the group, otherwise the group's only bucket
/// (<see cref="ProposedAdjustmentDto.BucketId"/>), otherwise no bucket: the owner picks one of the group's. An archived bucket is never named,
/// and a decrease only where it would be accepted.
/// </param>
public sealed record ReconciliationGroupDto(
    IReadOnlyList<Guid> BucketIds,
    IReadOnlyList<ReconciliationAccountDto> Accounts,
    Money BucketsAvailable,
    Money? Difference,
    Money Unbudgeted,
    string? Reason,
    ProposedAdjustmentDto? ProposedAdjustment);

/// <summary>
/// The rest of a currency's reconciliation (plan 2 C24): the counted buckets without a counted home account, and the counted savings accounts
/// no counted bucket names, compared on their own. Either side may be empty. The unlinked spending accounts are in neither a group nor the
/// rest: they are listed only in <see cref="ReconciliationDto.Accounts"/>. Without home accounts and spending accounts every member equals
/// the row's (<see cref="BucketIds"/> then names every bucket that counts). The rest has no proposal of its own: the row's
/// <see cref="ReconciliationDto.ProposedAdjustment"/> is the rest's. All amounts are in the row's currency.
/// </summary>
/// <param name="BucketIds">The rest's buckets, in creation order (by ID); archived ones that count included.</param>
/// <param name="Accounts">The rest's accounts, all savings accounts, in the order of <see cref="ReconciliationDto.Accounts"/>, each with its balance on the day.</param>
/// <param name="BucketsAvailable">The sum of the buckets' <c>Available</c> on the day; zero without a bucket.</param>
/// <param name="Difference">
/// The accounts' balances minus <paramref name="BucketsAvailable"/> (a surplus is a difference here, never unbudgeted money). <c>null</c>
/// exactly when <paramref name="Reason"/> is set. Zero also when the rest has no account and all its buckets are empty, while the currency
/// has an account that counts: there is nothing to compare.
/// </param>
/// <param name="Reason">
/// Why <paramref name="Difference"/> is missing, as an error code, or <c>null</c> when it is given:
/// <c>reconciliation.no_accounts</c> (the rest has buckets but no account, and one of them holds money or the currency has no account that
/// counts at all) or <c>reconciliation.balance_missing</c> (an active account of the rest has no balance on or before the day). Only the
/// rest's own buckets and accounts decide, so it can differ from <see cref="ReconciliationDto.Reason"/>: a missing balance in a group or of
/// an unlinked spending account leaves the rest's difference in place.
/// </param>
public sealed record ReconciliationRestDto(
    IReadOnlyList<Guid> BucketIds,
    IReadOnlyList<ReconciliationAccountDto> Accounts,
    Money BucketsAvailable,
    Money? Difference,
    string? Reason);

/// <summary>One account of a currency's reconciliation, with the balance it had on the day.</summary>
/// <param name="AccountId">The account's ID (a GUID string in JSON).</param>
/// <param name="Balance">
/// The account's latest recorded balance dated on or before the day (a reversed one does not count; of several on one day, the one recorded
/// last), zero or above, in the row's currency; <c>null</c> when none was recorded by then.
/// </param>
/// <param name="ObservedOn">The day <paramref name="Balance"/> was recorded for (<c>yyyy-MM-dd</c>); <c>null</c> exactly when it is <c>null</c>.</param>
/// <param name="Purpose">The account's purpose today, also for a past day (no history of it is kept).</param>
public sealed record ReconciliationAccountDto(
    Guid AccountId,
    Money? Balance,
    DateOnly? ObservedOn,
    ReconciliationAccountPurpose Purpose = ReconciliationAccountPurpose.Savings);

/// <summary>
/// What an account is for, as reconciliation reports it: this contract's copy of the Accounts context's purpose, with the same member names.
/// JSON: the member's name.
/// </summary>
public enum ReconciliationAccountPurpose
{
    /// <summary>Money kept for the owner's buckets. The default.</summary>
    Savings,

    /// <summary>Day-to-day money: what it holds beyond its buckets is unbudgeted money.</summary>
    Spending,
}

/// <summary>
/// The one adjustment that would settle a part's difference (the rest's or a group's), to be confirmed by the owner with
/// <c>AddAdjustment</c> (<c>POST /api/v1/journal/adjustments</c>); nothing has been written. It is dated the day of the reconciliation, and
/// its note is the owner's to give. The amount is the absolute difference and is never zero: with no difference there is no proposal. At most
/// one of <paramref name="Unallocated"/> and <paramref name="BucketId"/> is set; when neither is, the owner must choose a bucket.
/// </summary>
/// <param name="Unallocated">
/// The currency of the <c>Unallocated</c> bucket to send as <c>AddAdjustmentRequest.Unallocated</c> (the bucket is created when the
/// adjustment is written, if it does not exist yet), or <c>null</c> when that bucket is not preselected. The rest names it only when it is not
/// in a group, a group only when it is in that group. A decrease names it only when that adjustment, dated the day of the reconciliation,
/// would be accepted: <c>Unallocated</c> would stay at zero or above on every day from then on (not only on that day), so a decrease of
/// exactly what it holds is proposed.
/// </param>
/// <param name="Amount">The absolute difference, strictly positive, in the row's currency.</param>
/// <param name="Direction">Increase when the accounts hold more than the buckets, decrease when they hold less.</param>
/// <param name="BucketId">
/// A group's only bucket, to send as <c>AddAdjustmentRequest.BucketId</c>, or <c>null</c>. Never set for the rest, never an archived bucket,
/// and for a decrease only when the adjustment would be accepted, as for <paramref name="Unallocated"/>.
/// </param>
public sealed record ProposedAdjustmentDto(Currency? Unallocated, Money Amount, AdjustmentDirection Direction, Guid? BucketId = null);
