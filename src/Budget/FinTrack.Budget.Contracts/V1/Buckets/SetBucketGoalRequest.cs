using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Contracts.V1.Buckets;

/// <summary>
/// Body of <c>POST /api/v1/buckets/{id}/goal</c>: the month by which the bucket's limit is to be reached (plan 2 C16), or no goal when
/// <paramref name="TargetMonth"/> is absent. Answers 204. The goal has no amount of its own: it is the limit, so setting one needs a limit
/// in force today. Removing or reaching the limit, renaming and archiving keep the target month. The same month again, or clearing an
/// absent goal, writes nothing.
/// </summary>
/// <remarks>
/// Failures: 400 <c>validation.failed</c> (rule <c>RouteFormat</c> at <c>id</c>, or <c>JsonFormat</c>); 404 <c>bucket.not_found</c>,
/// <c>settings.not_found</c>; 422 <c>bucket.archived</c>, and only when setting <c>goal.month_past</c> (before the current month) and
/// <c>goal.limit_required</c> (<c>Unallocated</c> never has a limit).
/// </remarks>
/// <param name="TargetMonth">The target month (<c>yyyy-MM</c>), the current one or later; absent (or <c>null</c>) to clear the goal.</param>
public sealed record SetBucketGoalRequest(YearMonth? TargetMonth = null);
