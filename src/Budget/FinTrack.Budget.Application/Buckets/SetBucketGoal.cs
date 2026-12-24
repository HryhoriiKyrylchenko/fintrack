using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Application.Buckets;

/// <summary>
/// Sets or clears the month by which a bucket's limit is to be reached (<c>POST /api/v1/buckets/{id}/goal</c>, plan 2 C16). A document
/// edit under Budget's ledger version, like a rename: it changes no replayed figure. The same month again, or clearing an absent goal,
/// succeeds and writes nothing. Fails, in this order, with <see cref="BudgetErrorCodes.BucketNotFound"/> (404),
/// <see cref="BudgetErrorCodes.SettingsNotFound"/> (404), <see cref="BudgetErrorCodes.BucketArchived"/> (422) and then, only when
/// setting, <see cref="BudgetErrorCodes.GoalMonthPast"/> and <see cref="BudgetErrorCodes.GoalLimitRequired"/> (422).
/// </summary>
/// <param name="Id">The bucket's ID.</param>
/// <param name="TargetMonth">The target month, or <c>null</c> to clear the goal.</param>
public sealed record SetBucketGoal(Guid Id, YearMonth? TargetMonth) : ICommand<Result>, ILedgerCommand;

/// <summary>Reads the state (version first), checks in the documented order and commits the bucket under the version it read.</summary>
public sealed class SetBucketGoalHandler(BudgetStateLoader loader, ILedger ledger, IClock clock) : ICommandHandler<SetBucketGoal, Result>
{
    /// <inheritdoc />
    public async ValueTask<Result> Handle(SetBucketGoal command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult();
        }

        var snapshot = loaded.Value;
        if (snapshot.FindBucket(command.Id) is not { } bucket)
        {
            return Result.Fail(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        if (snapshot.Settings is not { } settings)
        {
            return Result.Fail(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        // The journal is replayed only when a goal is set: clearing one needs no limit.
        var today = settings.Today(clock.UtcNow);
        var hasLimit = command.TargetMonth is not null && snapshot.StateAsOf(today).LimitOn(bucket.BucketId, today) is not null;
        var allowed = bucket.EnsureCanSetGoal(command.TargetMonth, YearMonth.FromDate(today), hasLimit);
        if (allowed.IsFailed)
        {
            return allowed;
        }

        var changed = bucket.WithTargetMonth(command.TargetMonth);
        if (ReferenceEquals(changed, bucket))
        {
            return Result.Ok();
        }

        var committed = await ledger.CommitAsync(new LedgerCommit(BudgetLedger.Name, snapshot.Version, saves: [changed]), cancellationToken)
            .ConfigureAwait(false);
        return committed.ToResult();
    }
}
