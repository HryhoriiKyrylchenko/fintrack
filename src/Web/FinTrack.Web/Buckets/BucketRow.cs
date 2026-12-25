using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Buckets;

/// <summary>One bucket as the list shows it: its name, its kind, and what the owner can do with it.</summary>
/// <param name="Bucket">The bucket.</param>
/// <param name="Summary">The bucket's figures from the overview (its limit); <c>null</c> when the overview could not be read, or for an archived bucket.</param>
public sealed record BucketRow(BucketDto Bucket, BucketSummaryDto? Summary = null)
{
    /// <summary>Whether the system created the bucket (<c>Unallocated</c>): it cannot be renamed or archived.</summary>
    public bool IsSystem => Bucket.SystemRole != BucketSystemRole.None;

    /// <summary>Whether the bucket is archived.</summary>
    public bool IsArchived => Bucket.Status == BucketStatus.Archived;

    /// <summary>The bucket's priority for the allocation proposal (1 first), or <c>null</c> for none.</summary>
    public int? Priority => Bucket.Priority;

    /// <summary>Whether the bucket dialog can be opened: any active bucket, <c>Unallocated</c> included (it has the priority only).</summary>
    public bool CanEdit => !IsArchived;

    /// <summary>Whether archiving can be offered; the server still refuses a bucket that holds money (<c>bucket.not_empty</c>).</summary>
    public bool CanArchive => !IsSystem && !IsArchived;

    /// <summary>Whether unarchiving can be offered; the server still refuses a name that an active bucket now has (<c>bucket.name_taken</c>).</summary>
    public bool CanUnarchive => !IsSystem && IsArchived;

    /// <summary>Whether a limit can be set, changed or removed: the owner's own active bucket whose figures the overview gave (the dialog needs the limit in force).</summary>
    public bool CanSetLimit => !IsSystem && !IsArchived && Summary is not null;

    /// <summary>Whether home accounts can be set: an active savings bucket, <c>Unallocated</c> included.</summary>
    public bool CanSetHomeAccounts => !IsArchived && Bucket.Kind == BucketKind.Savings;

    /// <summary>The limit in force today, or <c>null</c> for none (or when it is not known).</summary>
    public Money? Limit => Summary?.Limit;

    /// <summary>Whether the bucket holds at least its limit; the Api's judgement.</summary>
    public bool LimitReached => Summary is { LimitReached: true };

    /// <summary>The rows for <paramref name="buckets"/> in their order, each with its overview figures when <paramref name="overview"/> has them.</summary>
    public static IReadOnlyList<BucketRow> From(IReadOnlyList<BucketDto> buckets, BudgetOverviewDto? overview)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        var summaries = overview?.Buckets.ToDictionary(summary => summary.Id) ?? [];
        return [.. buckets.Select(bucket => new BucketRow(bucket, summaries.GetValueOrDefault(bucket.Id)))];
    }

    /// <summary>The resource key that describes the bucket's kind and profile.</summary>
    public string KindKey => (Bucket.Kind, Bucket.Profile) switch
    {
        (BucketKind.Investment, InvestmentProfile.Crypto) => "Buckets.Kind.Crypto",
        (BucketKind.Investment, InvestmentProfile.RealValueAssets) => "Buckets.Kind.RealValueAssets",
        (BucketKind.Investment, _) => "Buckets.Kind.Investment",
        _ => "Buckets.Kind.Savings",
    };

    /// <summary>The name to show: the owner's name, or for <c>Unallocated</c> the resource text with its currency.</summary>
    public string DisplayName(IStringLocalizer<SharedResource> localizer) => BucketNames.Display(Bucket, localizer);
}

/// <summary>The one place that names a bucket for the owner, so every screen names <c>Unallocated</c> alike.</summary>
public static class BucketNames
{
    /// <summary>The owner's name of <paramref name="bucket"/>, or the resource name of a system bucket with its currency code.</summary>
    public static string Display(BucketDto bucket, IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        return Display(bucket.Name, bucket.Currency, localizer);
    }

    /// <summary>The owner's <paramref name="name"/>, or for a system bucket (no name) the resource name with <paramref name="currency"/>'s code.</summary>
    public static string Display(string? name, Currency currency, IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(localizer);

        return name ?? localizer["Buckets.Unallocated", currency.Code];
    }
}
