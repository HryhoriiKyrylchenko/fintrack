using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Application.Plans;

/// <summary>
/// The rules about plans that several commands share. Each runs among a command's rules, after the repeat check: a
/// repeated command must succeed even when its plan has changed since (invariant 13).
/// </summary>
internal static class PlanRules
{
    /// <summary>
    /// A contribution's plan (plan 1b B9): none, or an effective plan (<see cref="BudgetErrorCodes.PlanNotFound"/>) of the
    /// receiving bucket (<see cref="BudgetErrorCodes.PlanBucketMismatch"/>).
    /// </summary>
    public static Result CheckContribution(Guid? planId, Bucket receiving, BudgetState state)
    {
        if (planId is not { } id)
        {
            return Result.Ok();
        }

        if (state.FindPlan(PlanId.From(id)) is not { } plan)
        {
            return Result.Fail(AppError.NotFound(BudgetErrorCodes.PlanNotFound));
        }

        return plan.BucketId == receiving.BucketId
            ? Result.Ok()
            : Result.Fail(AppError.BusinessRule(BudgetErrorCodes.PlanBucketMismatch));
    }

    /// <summary>
    /// A pause (new, or new values of an existing one) shares no month with another pause of <paramref name="plan"/>
    /// (<see cref="BudgetErrorCodes.PlanPauseOverlaps"/>, B10); a pause is not compared with itself.
    /// </summary>
    public static Result CheckOverlap(Plan plan, PlanPause pause) =>
        plan.Pauses.Any(other => other.PauseId != pause.PauseId && other.Overlaps(pause))
            ? Result.Fail(AppError.BusinessRule(BudgetErrorCodes.PlanPauseOverlaps))
            : Result.Ok();

    /// <summary>
    /// The rules of a new pause (shared by <see cref="PausePlanHandler"/> and <see cref="PausePlansHandler"/>): the plan and its bucket
    /// (<see cref="FindChangeable"/>), the plan not ended (<see cref="BudgetErrorCodes.PlanEnded"/>), and no other pause of it sharing
    /// a month (<see cref="CheckOverlap"/>).
    /// </summary>
    public static Result CheckNewPause(PlanId planId, BudgetSnapshot snapshot, BudgetState state, PlanPause pause)
    {
        var found = FindChangeable(planId, snapshot, state);
        if (found.IsFailed)
        {
            return found.ToResult();
        }

        if (state.StandingOf(found.Value).Status == PlanStatus.Ended)
        {
            return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.PlanEnded));
        }

        return CheckOverlap(found.Value, pause);
    }

    /// <summary>The name of the error parameter that says which plan of a bulk command a refusal is about (plan 2 C12), the plan's ID in the standard form.</summary>
    public static (string Name, object Value) PlanParameter(Guid planId) => ("planId", planId.ToString("D"));

    /// <summary><paramref name="result"/> with the <c>planId</c> parameter added to each of its errors; a success is returned as it is.</summary>
    public static Result WithPlan(Result result, Guid planId) =>
        result.IsSuccess ? result : Result.Fail(result.Errors.Select(error => WithPlan(error, planId)));

    /// <summary><paramref name="error"/> with the <c>planId</c> parameter added; an error that is not an <see cref="AppError"/> is returned as it is.</summary>
    public static IError WithPlan(IError error, Guid planId)
    {
        if (error is not AppError appError)
        {
            return error;
        }

        (string Name, object Value)[] parameters = [.. appError.Parameters.Select(pair => (pair.Key, pair.Value)), PlanParameter(planId)];
        return appError.Kind switch
        {
            ErrorKind.Validation => AppError.Validation(appError.Code, parameters),
            ErrorKind.NotFound => AppError.NotFound(appError.Code, parameters),
            ErrorKind.Conflict => AppError.Conflict(appError.Code, parameters),
            ErrorKind.BusinessRule => AppError.BusinessRule(appError.Code, parameters),
            ErrorKind.Unavailable => AppError.Unavailable(appError.Code, parameters),
            _ => throw new ArgumentOutOfRangeException(nameof(error), appError.Kind, "Unknown error kind."),
        };
    }

    /// <summary>
    /// The plan a change names: an effective plan (<see cref="BudgetErrorCodes.PlanNotFound"/>) whose bucket is not archived
    /// (<see cref="BudgetErrorCodes.BucketArchived"/>: an archived bucket accepts no change).
    /// </summary>
    public static Result<Plan> FindChangeable(PlanId planId, BudgetSnapshot snapshot, BudgetState state)
    {
        if (state.FindPlan(planId) is not { } plan)
        {
            return Result.Fail<Plan>(AppError.NotFound(BudgetErrorCodes.PlanNotFound));
        }

        return snapshot.FindBucket(plan.BucketId.Value) is { Status: BucketStatus.Archived }
            ? Result.Fail<Plan>(AppError.BusinessRule(BudgetErrorCodes.BucketArchived))
            : Result.Ok(plan);
    }
}
