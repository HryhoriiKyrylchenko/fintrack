using FluentResults;
using Mediator;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>
/// How the owner's money is spread over the buckets today, converted to the reporting currency (plan 2 step 23, C5). Read only.
/// <c>GET /api/v1/reports/allocation</c>. Fails with <c>NotFound</c> <c>settings.not_found</c> before the owner's settings are saved.
/// </summary>
public sealed record GetAllocationShares : IQuery<Result<AllocationSharesDto>>;
