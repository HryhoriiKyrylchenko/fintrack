using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Reconcile;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Entries;

/// <summary>
/// What the address of the adjustment form asks for when it comes from "Resolve with an adjustment" (<c>entries/new?kind=adjust&amp;reconcile=&lt;day&gt;&amp;currency=&lt;code&gt;</c>):
/// only the day, the currency and, for a group (plan 2 C24), <c>group=&lt;its first bucket's ID&gt;</c>. The amount and the direction are never in the address; the form asks the Api again
/// (<see cref="ReconcileAdjustment.From"/>), so a stale link never prefills an old amount.
/// </summary>
/// <param name="AsOf">The day of the reconciliation, also the date of the adjustment.</param>
/// <param name="Currency">The currency whose difference is to be settled.</param>
/// <param name="GroupBucketId">A bucket of the group whose difference is to be settled, or <c>null</c> for the rest.</param>
public sealed record ReconcileRequest(DateOnly AsOf, Currency Currency, Guid? GroupBucketId = null)
{
    /// <summary>
    /// The request in an address, or <c>null</c> when it is not one: the kind must be <c>adjust</c>, the day a <c>yyyy-MM-dd</c> day not
    /// after <paramref name="today"/>, the currency a known code, the group absent or a bucket ID. Otherwise the ordinary form is shown.
    /// </summary>
    public static ReconcileRequest? FromQuery(string? kind, string? reconcile, string? currency, DateOnly today, string? group)
    {
        if (!string.Equals(kind, "adjust", StringComparison.OrdinalIgnoreCase)
            || !DateOnly.TryParseExact(reconcile, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var asOf)
            || asOf > today)
        {
            return null;
        }

        var parsed = Currency.FromCode(currency);
        if (parsed.IsFailed)
        {
            return null;
        }

        if (group is null)
        {
            return new ReconcileRequest(asOf, parsed.Value);
        }

        return Guid.TryParse(group, out var bucketId) ? new ReconcileRequest(asOf, parsed.Value, bucketId) : null;
    }
}

/// <summary>
/// The adjustment the Api proposes for one part of a currency on one day (plan 2 step 5, C24): the amount, direction and date are fixed,
/// the bucket is chosen among the part's active savings buckets (the rest also offers <c>Unallocated</c> while it is in no group), preselected
/// when the Api names it, and the note is prefilled. Built from the Api's own answer, never from the address.
/// </summary>
public sealed class ReconcileAdjustment
{
    private readonly IReadOnlySet<string> offered;
    private readonly bool leftOutArchived;
    private readonly IReadOnlyList<Guid>? groupBucketIds;
    private readonly IReadOnlyDictionary<Guid, BucketDto> bucketsById;
    private readonly bool restBesideGroups;

    private ReconcileAdjustment(
        DateOnly asOf,
        ProposedAdjustmentDto proposal,
        Currency currency,
        IReadOnlySet<string> offered,
        bool leftOutArchived,
        IReadOnlyList<Guid>? groupBucketIds,
        bool restBesideGroups,
        IReadOnlyDictionary<Guid, BucketDto> bucketsById)
    {
        this.groupBucketIds = groupBucketIds;
        this.restBesideGroups = restBesideGroups;
        this.bucketsById = bucketsById;
        AsOf = asOf;
        Currency = currency;
        Amount = proposal.Amount;
        Direction = proposal.Direction;
        this.offered = offered;
        this.leftOutArchived = leftOutArchived;

        var named = proposal.Unallocated is { } unallocated ? EntryTarget.UnallocatedOf(unallocated).Key : proposal.BucketId?.ToString();
        PreselectedKey = named is not null && offered.Contains(named) ? named : null;
    }

    /// <summary>The day of the reconciliation, and the adjustment's date.</summary>
    public DateOnly AsOf { get; }

    /// <summary>The currency of the buckets that may be chosen.</summary>
    public Currency Currency { get; }

    /// <summary>The absolute difference, above zero.</summary>
    public Money Amount { get; }

    /// <summary>Whether the adjustment raises or lowers the bucket.</summary>
    public AdjustmentDirection Direction { get; }

    /// <summary>The <see cref="EntryTarget.Key"/> of the bucket the Api preselects, or <c>null</c> when the owner must choose.</summary>
    public string? PreselectedKey { get; }

    /// <summary>
    /// The resource key of the hint under the bucket choice when none is preselected (a decrease needs a bucket that holds the amount,
    /// an increase does not), or <c>null</c>.
    /// </summary>
    public string? HintKey => PreselectedKey is not null
        ? null
        : Direction == AdjustmentDirection.Decrease ? "Reconcile.ChooseBucket" : "Reconcile.ChooseBucket.Increase";

    /// <summary>
    /// The resource key of what to do when no bucket can take the adjustment, or <c>null</c> while one can. An archived bucket is empty, so
    /// unarchiving it allows an increase on a past day but never a decrease.
    /// </summary>
    public string? NoBucketKey => offered.Count > 0
        ? null
        : !leftOutArchived ? "Reconcile.Adjust.NoBucket.Linked"
        : Direction == AdjustmentDirection.Increase ? "Reconcile.Adjust.NoBucket.Archived" : "Reconcile.Adjust.NoBucket.ArchivedDecrease";

    /// <summary>The address of the reconciliation this adjustment settles (to go back to, and to go to after the write).</summary>
    public string BackHref => ReconcileLinks.Reconcile(AsOf);

    /// <summary>
    /// Which part of the currency is settled: a group's buckets by name, "Not linked" for the rest beside groups, or <c>null</c> for a
    /// currency without groups.
    /// </summary>
    public string? PartName(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return groupBucketIds is not null ? ReconciliationRow.BucketNamesOf(groupBucketIds, bucketsById, localizer)
            : restBesideGroups ? localizer["Reconcile.Rest.Title"].Value
            : null;
    }

    /// <summary>Whether the bucket with <paramref name="key"/> may be chosen.</summary>
    public bool Offers(string key) => offered.Contains(key);

    /// <summary>
    /// The proposal for <paramref name="request"/> in <paramref name="answer"/> (the Api's reading on that day), or <c>null</c> when the
    /// currency has no row, the group is gone, or the part has no proposal any more (settled, or a reason now set).
    /// </summary>
    /// <param name="request">What the address asks for.</param>
    /// <param name="answer">The Api's reconciliation of that day.</param>
    /// <param name="buckets">The owner's buckets, archived ones included.</param>
    public static ReconcileAdjustment? From(ReconcileRequest request, IReadOnlyList<ReconciliationDto> answer, IReadOnlyList<BucketDto> buckets)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(buckets);

        if (answer.FirstOrDefault(row => row.Currency == request.Currency) is not { } row)
        {
            return null;
        }

        var group = request.GroupBucketId is { } id ? row.Groups.FirstOrDefault(candidate => candidate.BucketIds.Contains(id)) : null;
        var proposal = request.GroupBucketId is null ? row.ProposedAdjustment : group?.ProposedAdjustment;
        if (proposal is null)
        {
            return null;
        }

        var part = (group?.BucketIds ?? row.Rest.BucketIds).ToHashSet();
        var members = buckets.Where(bucket => part.Contains(bucket.Id) && bucket.Currency == request.Currency && bucket.Kind == BucketKind.Savings).ToList();
        var offered = members
            .Where(bucket => bucket.Status == BucketStatus.Active)
            .Select(bucket => bucket.SystemRole == BucketSystemRole.Unallocated ? EntryTarget.UnallocatedOf(request.Currency).Key : bucket.Id.ToString())
            .ToHashSet(StringComparer.Ordinal);

        // The rest may also use an Unallocated that does not exist yet (the adjustment creates it), unless it is in a group.
        if (group is null && !buckets.Any(bucket => bucket.SystemRole == BucketSystemRole.Unallocated && bucket.Currency == request.Currency
            && row.Groups.Any(candidate => candidate.BucketIds.Contains(bucket.Id))))
        {
            offered.Add(EntryTarget.UnallocatedOf(request.Currency).Key);
        }

        return new ReconcileAdjustment(
            request.AsOf, proposal, request.Currency, offered, members.Exists(bucket => bucket.Status == BucketStatus.Archived),
            group?.BucketIds, group is null && row.Groups.Count > 0, buckets.ToDictionary(bucket => bucket.Id));
    }

    /// <summary>The note the form starts with: "Reconciliation on 11/29/2026"; the owner may change it.</summary>
    public string NoteText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Reconcile.AdjustNote", AsOf.ToString("d", culture)];
    }
}
