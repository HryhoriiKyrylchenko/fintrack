using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>The answer to <see cref="GetBucketHistory"/>, version 1 of the contract. It is "as known today" (plan 2 C6).</summary>
/// <param name="BucketId">The bucket (a GUID string in JSON).</param>
/// <param name="Currency">The bucket's currency: the currency of every amount. JSON: its code.</param>
/// <param name="KnownOn">Today in the owner's time zone: the day "as known today" refers to.</param>
/// <param name="From">The first month of the range, as resolved (the default filled in).</param>
/// <param name="To">The last month of the range, as resolved.</param>
/// <param name="Points">One point per month of the range, oldest first, months before the first entry included.</param>
public sealed record BucketHistoryDto(
    Guid BucketId,
    Currency Currency,
    DateOnly KnownOn,
    YearMonth From,
    YearMonth To,
    IReadOnlyList<BucketHistoryPointDto> Points);

/// <summary>
/// One month of a bucket: its balances at the end of the month and the movements dated in it, from the effective entries (not reversed,
/// never reversals). Every amount is in the bucket's currency and zero (never missing) when nothing of that kind happened.
/// </summary>
/// <remarks>
/// Against the previous month end: the change of <c>NetContributed</c> is <c>OpeningBalance + Deposits + TransfersIn - TransfersOut -
/// Spends + AdjustmentsUp - AdjustmentsDown + BorrowedIn - RepaidFromBucket</c>; the change of <c>Available</c> is that <c>- LentOut +
/// RepaidToBucket</c>.
/// </remarks>
/// <param name="Month">The month.</param>
/// <param name="Day">The day of the balances: the month's last day, or today for the current month.</param>
/// <param name="Available">What could be spent or moved at the end of the day: <paramref name="NetContributed"/> minus <paramref name="OutstandingPrincipal"/>.</param>
/// <param name="NetContributed">The money put into the bucket, net of what was taken out, through the end of the day (net invested for an investment bucket, so it may be negative).</param>
/// <param name="OutstandingPrincipal">Principal lent from the bucket and not repaid at the end of the day.</param>
/// <param name="OpeningBalance">The opening balance dated in the month.</param>
/// <param name="Deposits">The sum of deposits.</param>
/// <param name="Spends">The sum of spends.</param>
/// <param name="TransfersIn">What arrived through transfers (the received amounts).</param>
/// <param name="TransfersOut">What left through transfers, fees included (the sent amounts).</param>
/// <param name="AdjustmentsUp">The sum of adjustments up.</param>
/// <param name="AdjustmentsDown">The sum of adjustments down, above zero.</param>
/// <param name="LentOut">The principal lent from this bucket, to another bucket or to the outside.</param>
/// <param name="RepaidToBucket">The repayments of loans lent from this bucket, from any source.</param>
/// <param name="BorrowedIn">The principal that arrived in this bucket through loans.</param>
/// <param name="RepaidFromBucket">The repayments this bucket paid.</param>
public sealed record BucketHistoryPointDto(
    YearMonth Month,
    DateOnly Day,
    Money Available,
    Money NetContributed,
    Money OutstandingPrincipal,
    Money OpeningBalance,
    Money Deposits,
    Money Spends,
    Money TransfersIn,
    Money TransfersOut,
    Money AdjustmentsUp,
    Money AdjustmentsDown,
    Money LentOut,
    Money RepaidToBucket,
    Money BorrowedIn,
    Money RepaidFromBucket);
