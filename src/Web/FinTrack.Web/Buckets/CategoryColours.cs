using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Web.Theme;

namespace FinTrack.Web.Buckets;

/// <summary>
/// The colour of each bucket on charts and overview cards (DESIGN 4, plan 2 C11): the first seven category colours go to the active user
/// buckets in creation order, so a bucket has the same colour everywhere; system buckets, archived buckets and the eighth bucket onwards
/// are grey. Asked by ID, never by a row's position.
/// </summary>
public sealed class CategoryColours
{
    private readonly Dictionary<Guid, string> colours;

    /// <summary>The assignment for <paramref name="buckets"/>, in the order of <c>GetBuckets</c> (creation, oldest first).</summary>
    public CategoryColours(IEnumerable<BucketDto> buckets)
        : this((buckets ?? throw new ArgumentNullException(nameof(buckets)))
            .Where(bucket => bucket.Status == BucketStatus.Active)
            .Select(bucket => (bucket.Id, bucket.SystemRole)))
    {
    }

    private CategoryColours(IEnumerable<(Guid Id, BucketSystemRole SystemRole)> activeBuckets)
    {
        colours = activeBuckets
            .Where(bucket => bucket.SystemRole == BucketSystemRole.None)
            .Zip(FinTrackTheme.CategoryPalette)
            .ToDictionary(pair => pair.First.Id, pair => pair.Second);
    }

    /// <summary>
    /// The same assignment from an answer that lists only active buckets, in creation order (the overview, the allocation).
    /// </summary>
    public static CategoryColours OfActive(IEnumerable<(Guid Id, BucketSystemRole SystemRole)> activeBuckets)
    {
        ArgumentNullException.ThrowIfNull(activeBuckets);
        return new CategoryColours(activeBuckets);
    }

    /// <summary>The bucket's colour; grey when it has none.</summary>
    public string Of(Guid bucketId) => colours.GetValueOrDefault(bucketId, FinTrackTheme.CategoryGrey);
}
