using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Application.Plans;

/// <summary>
/// Answers <see cref="GetPlan"/> from the replayed state for today (<see cref="BudgetStateLoader"/>, <c>BudgetState</c>): the plan with
/// its effective versions, its pauses and its period table (plan 1b B19). An ID that is no effective plan of the owner is
/// <c>plan.not_found</c>, whether it never existed, was reversed or belongs to someone else.
/// </summary>
public sealed class GetPlanHandler(BudgetStateLoader loader, IClock clock) : IQueryHandler<GetPlan, Result<PlanDetailDto>>
{
    /// <inheritdoc />
    public async ValueTask<Result<PlanDetailDto>> Handle(GetPlan query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<PlanDetailDto>();
        }

        var snapshot = loaded.Value;
        if (snapshot.Settings is not { } settings)
        {
            return Result.Fail<PlanDetailDto>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        var state = snapshot.StateAsOf(settings.Today(clock.UtcNow));
        return state.FindPlan(PlanId.From(query.Id)) is { } plan
            ? Result.Ok(PlanReadMapping.ToDetail(plan, state))
            : Result.Fail<PlanDetailDto>(AppError.NotFound(BudgetErrorCodes.PlanNotFound));
    }
}
