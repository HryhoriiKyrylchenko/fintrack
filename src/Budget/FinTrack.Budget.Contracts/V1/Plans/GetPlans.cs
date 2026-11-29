using FluentResults;
using Mediator;

namespace FinTrack.Budget.Contracts.V1.Plans;

/// <summary>
/// The owner's contribution plans (ARCHITECTURE 4.5, plan 1b B19), in the order they were created (replay order of their
/// <c>PlanCreated</c>). By default the plans that still count (plan 1b B17: not ended, or with money due), so an ended plan with a
/// shortfall is listed; <paramref name="IncludeEnded"/> adds the plans that ended and owe nothing. A reversed <c>PlanCreated</c>
/// is no plan. <c>GET /api/v1/plans[?bucketId=&amp;includeEnded=true]</c>.
/// </summary>
/// <remarks>
/// Every figure is replayed from the journal for today in the owner's time zone; nothing is stored. Failures:
/// <c>settings.not_found</c> (404) before the owner's first setup; <c>bucket.not_found</c> (404) for a bucket the owner does not
/// have (an archived one may be named); <c>validation.failed</c> (400) at <c>bucketId</c> or <c>includeEnded</c> (rule
/// <c>QueryFormat</c>) for a value that cannot be read.
/// </remarks>
/// <param name="BucketId">Only the plans of this bucket; <c>null</c> for all.</param>
/// <param name="IncludeEnded">Whether ended plans that owe nothing are listed too.</param>
public sealed record GetPlans(Guid? BucketId = null, bool IncludeEnded = false) : IQuery<Result<IReadOnlyList<PlanDto>>>;
