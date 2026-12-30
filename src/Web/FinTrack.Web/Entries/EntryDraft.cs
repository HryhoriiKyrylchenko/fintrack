using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;

namespace FinTrack.Web.Entries;

/// <summary>
/// A checked entry, shown for confirmation before it is written (DESIGN 1.6) and then sent as its request.
/// Either <see cref="Target"/> and <see cref="Amount"/> are set (opening balance, deposit, spend, adjustment with its
/// <see cref="Direction"/>), or the transfer fields; a borrow has its lender in <see cref="From"/>, its destination in
/// <see cref="To"/> (<c>null</c>: outside the app) and its principal in <see cref="Amount"/>; a repayment has its
/// <see cref="Loan"/>, its source in <see cref="From"/> (<c>null</c>: outside the app), the lender in <see cref="To"/>
/// and its amount in <see cref="Amount"/>.
/// </summary>
/// <param name="Kind">What the entry does.</param>
/// <param name="Id">The client-generated ID; the same for every submit of one form.</param>
/// <param name="Target">The bucket of an opening balance, deposit or spend.</param>
/// <param name="Amount">Its amount, in the target's currency.</param>
/// <param name="From">The source of a transfer.</param>
/// <param name="To">The destination of a transfer.</param>
/// <param name="FromAmount">Everything that leaves the source, fee included.</param>
/// <param name="Fee">The transfer's fee, or <c>null</c>.</param>
/// <param name="ToAmount">What arrives at the destination.</param>
/// <param name="Rate">The rate the server will derive and store: <c>ToAmount ÷ (FromAmount − Fee)</c>, 12 places, banker's rounding.</param>
/// <param name="OccurredOn">The business date.</param>
/// <param name="Note">The note, or <c>null</c>.</param>
/// <param name="Tags">The tags, possibly none.</param>
/// <param name="Loan">The loan a repayment pays, as the Api listed it when the form was filled.</param>
/// <param name="Direction">Whether an adjustment raises or lowers its bucket.</param>
/// <param name="Plan">The plan a deposit or transfer pays, or <c>null</c> for a one-time one.</param>
/// <param name="Raise">The confirmed raise of the limit that goes with a deposit, or <c>null</c>.</param>
public sealed record EntryDraft(
    EntryKind Kind,
    Guid Id,
    EntryTarget? Target,
    Money? Amount,
    EntryTarget? From,
    EntryTarget? To,
    Money? FromAmount,
    Money? Fee,
    Money? ToAmount,
    decimal? Rate,
    DateOnly OccurredOn,
    string? Note,
    IReadOnlyList<string> Tags,
    LoanDto? Loan = null,
    AdjustmentDirection? Direction = null,
    PlanDto? Plan = null,
    LimitRaise? Raise = null)
{
    /// <summary>The Api route and body that write this entry.</summary>
    public EntryRequest ToRequest() => Kind switch
    {
        EntryKind.OpeningBalance => new("v1/journal/opening-balances",
            new AddOpeningBalanceRequest(Id, Amount!, OccurredOn, Target!.BucketId, UnallocatedCurrency(Target), Note, Tags)),
        EntryKind.Deposit => new("v1/journal/deposits",
            new AddDepositRequest(Id, Amount!, OccurredOn, Target!.BucketId, UnallocatedCurrency(Target), Note, Tags, Plan?.Id,
                Raise is null ? null : new RaiseLimitRequest(Raise.Id, Raise.Limit), Raise?.GroupId)),
        EntryKind.Spend => new("v1/journal/spends",
            new AddSpendRequest(Id, Amount!, OccurredOn, Target!.BucketId, UnallocatedCurrency(Target), Note, Tags)),
        EntryKind.Transfer => new("v1/journal/transfers",
            new AddTransferRequest(Id, FromAmount!, ToAmount!, OccurredOn, From!.BucketId, UnallocatedCurrency(From), To!.BucketId, UnallocatedCurrency(To), Fee, Note, Tags, Plan?.Id)),
        EntryKind.Borrow => new("v1/journal/borrows",
            new AddBorrowRequest(Id, From!.BucketId!.Value, Amount!, OccurredOn, To?.BucketId, To is { } to ? UnallocatedCurrency(to) : null, Note, Tags)),
        EntryKind.Repay => new("v1/journal/repayments",
            new AddRepaymentRequest(Id, Loan!.Id, Amount!, OccurredOn, From?.BucketId, From is { } from ? UnallocatedCurrency(from) : null, Note, Tags)),
        EntryKind.Adjust => new("v1/journal/adjustments",
            new AddAdjustmentRequest(Id, Amount!, Direction!.Value, OccurredOn, Note, Target!.BucketId, UnallocatedCurrency(Target), Tags)),
        _ => throw new InvalidOperationException($"Unknown entry kind {Kind}."),
    };

    /// <summary>
    /// The resource key of the line under an error that says the entry may be saved already and that saving it again is safe, or
    /// <c>null</c>. It needs a lost answer (<paramref name="errorCode"/>) and a form that sends the same request again after "Back": a
    /// deposit with a raise does not, because "Back" declines the raise.
    /// </summary>
    public string? LostAnswerHintKey(string? errorCode) => Raise is null && ApiClient.IsAnswerLost(errorCode) ? "Entries.MaybeSaved" : null;

    private static Currency? UnallocatedCurrency(EntryTarget target) => target.IsUnallocated ? target.Currency : null;
}

/// <summary>An entry's Api call.</summary>
/// <param name="Path">The route, relative to the Api's base address.</param>
/// <param name="Body">The request body, one of the <c>Add…Request</c> contracts.</param>
public sealed record EntryRequest(string Path, object Body);

/// <summary>Writes entries through <see cref="ApiClient"/>.</summary>
public sealed class EntriesClient(ApiClient api)
{
    /// <summary>Sends <paramref name="request"/>; a repeat with the same ID and content writes nothing and succeeds.</summary>
    public Task<ApiResult> SubmitAsync(EntryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return api.PostAsync(request.Path, request.Body, cancellationToken);
    }
}

/// <summary>
/// The owner's agreement to "Raise the limit to X?" (plan 1b B12): the new limit and the two IDs the write needs besides the
/// deposit's own, made once per form so that a repeated confirm writes once.
/// </summary>
/// <param name="Id">The ID of the limit change.</param>
/// <param name="GroupId">The ID that groups the deposit and the limit change.</param>
/// <param name="Limit">The limit the bucket is raised to, in its currency.</param>
public sealed record LimitRaise(Guid Id, Guid GroupId, Money Limit);

/// <summary>
/// What "Raise the limit to X?" offers (plan 1b B12, B21), from the draft that the Api refused with <c>bucket.limit_exceeded</c> and
/// the bucket's figures from the overview. The Web app only adds two figures of the Api: <c>NetContributed</c> and the deposit.
/// </summary>
/// <param name="Limit">The limit in force today.</param>
/// <param name="RaiseTo">The limit to raise to: what the bucket holds once the deposit is in.</param>
public sealed record LimitRaiseOffer(Money Limit, Money RaiseTo)
{
    /// <summary>
    /// The offer for a deposit into a bucket of the owner, or <c>null</c> for none: another kind of entry, <c>Unallocated</c>, no summary
    /// for the bucket, no limit in force today, or a sum that is not above the limit (for a backdated deposit today's
    /// <c>NetContributed</c> can be lower than on its date, and a "raise" would then lower the limit).
    /// </summary>
    public static LimitRaiseOffer? For(EntryDraft draft, BucketSummaryDto? bucket)
    {
        ArgumentNullException.ThrowIfNull(draft);

        if (draft.Kind != EntryKind.Deposit
            || draft.Target is not { BucketId: { } bucketId }
            || draft.Amount is not { } amount
            || bucket is not { Limit: { } limit }
            || bucket.Id != bucketId
            || bucket.NetContributed.Currency != amount.Currency
            || limit.Currency != amount.Currency)
        {
            return null;
        }

        var raiseTo = bucket.NetContributed + amount;
        return raiseTo > limit ? new LimitRaiseOffer(limit, raiseTo) : null;
    }
}
