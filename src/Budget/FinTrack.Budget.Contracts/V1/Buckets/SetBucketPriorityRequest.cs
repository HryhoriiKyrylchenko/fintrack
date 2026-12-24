namespace FinTrack.Budget.Contracts.V1.Buckets;

/// <summary>
/// Body of <c>POST /api/v1/buckets/{id}/priority</c>: the bucket's priority for the allocation preview (plan 2 C14), or none when
/// <paramref name="Priority"/> is absent. Answers 204. It shapes only a proposal. The same value again, or clearing an absent one, writes
/// nothing. Several buckets may share a priority.
/// </summary>
/// <remarks>
/// Failures: 400 <c>validation.failed</c> (at <c>priority</c> outside 1 to 99; rule <c>RouteFormat</c> at <c>id</c>, or
/// <c>JsonFormat</c>); 404 <c>bucket.not_found</c>; 422 <c>bucket.archived</c>.
/// </remarks>
/// <param name="Priority">1 (first) to 99; absent (or <c>null</c>) to clear it.</param>
public sealed record SetBucketPriorityRequest(int? Priority = null);
