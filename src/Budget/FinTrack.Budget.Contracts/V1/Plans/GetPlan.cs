using FluentResults;
using Mediator;

namespace FinTrack.Budget.Contracts.V1.Plans;

/// <summary>
/// One contribution plan with its versions, pauses and period table (ARCHITECTURE 4.5, plan 1b B19).
/// <c>GET /api/v1/plans/{id}</c>.
/// </summary>
/// <remarks>
/// Every figure is replayed from the journal for today in the owner's time zone; nothing is stored. Failures:
/// <c>settings.not_found</c> (404) before the owner's first setup; <c>plan.not_found</c> (404) for an ID that is no effective plan of
/// the owner (unknown, reversed, or another owner's: no hint which); <c>validation.failed</c> (400) at <c>id</c> (rule
/// <c>RouteFormat</c>) for an ID that is not a GUID.
/// </remarks>
/// <param name="Id">The plan's ID: the ID of the <c>PlanCreated</c> entry that created it.</param>
public sealed record GetPlan(Guid Id) : IQuery<Result<PlanDetailDto>>;
