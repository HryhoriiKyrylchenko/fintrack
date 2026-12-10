namespace FinTrack.Web.Plans;

/// <summary>
/// The scope of a bulk pause or resume: every plan, or the plans of one bucket. It is kept in the address as <c>?bucket=&lt;id&gt;</c>
/// (plan 2 step 11), so a reload or a shared link opens the same selection.
/// </summary>
public static class BulkScope
{
    /// <summary>The bulk pause page.</summary>
    public const string PausePage = "plans/pause";

    /// <summary>The bulk resume page.</summary>
    public const string ResumePage = "plans/resume";

    /// <summary>
    /// The bucket the address names, when it is the ID of a bucket that has plans among <paramref name="groups"/>; otherwise <c>null</c>,
    /// which is every plan (an unreadable ID or a bucket without plans is not an error: the page shows all plans).
    /// </summary>
    public static Guid? Parse(string? bucketQuery, IReadOnlyList<PlanGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        return Guid.TryParse(bucketQuery, out var id) && groups.Any(group => group.BucketId == id) ? id : null;
    }

    /// <summary>The address of <paramref name="page"/> for a scope, relative to the base address.</summary>
    public static string Href(string page, Guid? scope)
    {
        ArgumentNullException.ThrowIfNull(page);
        return scope is { } id ? $"{page}?bucket={id:D}" : page;
    }
}
