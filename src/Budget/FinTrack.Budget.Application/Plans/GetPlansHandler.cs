using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Application.Plans;

/// <summary>
/// Answers <see cref="GetPlans"/> from the replayed state for today (<see cref="BudgetStateLoader"/>, <c>BudgetState</c>): the plans of
/// every effective <c>PlanCreated</c> in the replay order of their creation, those that still count (plan 1b B17) by default and the
/// ended ones that owe nothing on request (B19).
/// </summary>
public sealed class GetPlansHandler(BudgetStateLoader loader, IClock clock) : IQueryHandler<GetPlans, Result<IReadOnlyList<PlanDto>>>
{
    /// <inheritdoc />
    public async ValueTask<Result<IReadOnlyList<PlanDto>>> Handle(GetPlans query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<IReadOnlyList<PlanDto>>();
        }

        var snapshot = loaded.Value;
        if (snapshot.Settings is not { } settings)
        {
            // The plans are for today in the owner's time zone (plan 1b B20), which needs the settings.
            return Result.Fail<IReadOnlyList<PlanDto>>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        if (query.BucketId is { } bucketId && snapshot.FindBucket(bucketId) is null)
        {
            // An archived bucket may be named: its plans (ended, maybe with a shortfall) stay readable.
            return Result.Fail<IReadOnlyList<PlanDto>>(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        var state = snapshot.StateAsOf(settings.Today(clock.UtcNow));
        IReadOnlyList<PlanDto> plans =
        [
            .. state.Plans
                .Where(plan => query.BucketId is null || plan.BucketId.Value == query.BucketId)
                .Where(plan => query.IncludeEnded || state.StandingOf(plan).IsActive)
                .Select(plan => PlanReadMapping.ToDto(plan, state)),
        ];

        return Result.Ok(plans);
    }
}
