using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>
/// Per month of a range, what the contribution plans accrued and what was contributed to them (plan 2 step 23, C6). Read only.
/// <c>GET /api/v1/reports/plan-versus-actual[?from=yyyy-MM&amp;to=yyyy-MM&amp;bucketId=...]</c>.
/// </summary>
/// <remarks>
/// The range and its failures are those of <see cref="GetNetWorthHistory"/>. After them, a <paramref name="BucketId"/> that is not the
/// owner's bucket fails with <c>NotFound</c> <c>bucket.not_found</c>; a bucket without plans gives empty lists.
/// </remarks>
/// <param name="From">The first month of the range (<c>yyyy-MM</c>), or <c>null</c> for the default.</param>
/// <param name="To">The last month of the range (<c>yyyy-MM</c>), or <c>null</c> for the current month.</param>
/// <param name="BucketId">Limits both lists to the plans of this bucket, or <c>null</c> for all.</param>
public sealed record GetPlanVersusActual(YearMonth? From = null, YearMonth? To = null, Guid? BucketId = null)
    : IQuery<Result<PlanVersusActualDto>>;
