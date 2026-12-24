using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>
/// One bucket's balances at the end of every month of a range, and what moved them in each month, in the bucket's own currency
/// (plan 2 step 23, C6). Any bucket of the owner: archived, investment (at net invested) and <c>Unallocated</c> ones too. Read only.
/// <c>GET /api/v1/reports/buckets/{id}/history[?from=yyyy-MM&amp;to=yyyy-MM]</c>.
/// </summary>
/// <remarks>
/// The range and its failures are those of <see cref="GetNetWorthHistory"/>. After them, a bucket that is not the owner's fails with
/// <c>NotFound</c> <c>bucket.not_found</c>.
/// </remarks>
/// <param name="BucketId">The bucket.</param>
/// <param name="From">The first month of the range (<c>yyyy-MM</c>), or <c>null</c> for the default.</param>
/// <param name="To">The last month of the range (<c>yyyy-MM</c>), or <c>null</c> for the current month.</param>
public sealed record GetBucketHistory(Guid BucketId, YearMonth? From = null, YearMonth? To = null) : IQuery<Result<BucketHistoryDto>>;
