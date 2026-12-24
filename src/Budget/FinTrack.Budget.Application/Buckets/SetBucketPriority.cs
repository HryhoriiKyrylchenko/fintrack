using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using FluentValidation;
using Mediator;
using Bucket = FinTrack.Budget.Domain.Buckets.Bucket;

namespace FinTrack.Budget.Application.Buckets;

/// <summary>
/// Sets or clears a bucket's priority for the allocation preview (<c>POST /api/v1/buckets/{id}/priority</c>, plan 2 C14). A document edit
/// under Budget's ledger version, like a rename: it changes no replayed figure and needs no settings. The same priority again, or clearing
/// an absent one, succeeds and writes nothing. A value outside 1 to 99 is <c>validation.failed</c>; then it fails, in this order, with
/// <see cref="BudgetErrorCodes.BucketNotFound"/> (404) and <see cref="BudgetErrorCodes.BucketArchived"/> (422).
/// </summary>
/// <param name="Id">The bucket's ID.</param>
/// <param name="Priority">1 (first) to 99, or <c>null</c> to clear it.</param>
public sealed record SetBucketPriority(Guid Id, int? Priority) : ICommand<Result>, ILedgerCommand;

/// <summary>Shape checks: the priority's bounds.</summary>
public sealed class SetBucketPriorityValidator : AbstractValidator<SetBucketPriority>
{
    /// <summary>Creates the rules.</summary>
    public SetBucketPriorityValidator() =>
        RuleFor(command => command.Priority).InclusiveBetween(Bucket.MinPriority, Bucket.MaxPriority);
}

/// <summary>Reads the state (version first), checks in the documented order and commits the bucket under the version it read.</summary>
public sealed class SetBucketPriorityHandler(BudgetStateLoader loader, ILedger ledger) : ICommandHandler<SetBucketPriority, Result>
{
    /// <inheritdoc />
    public async ValueTask<Result> Handle(SetBucketPriority command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult();
        }

        var state = loaded.Value;
        if (state.FindBucket(command.Id) is not { } bucket)
        {
            return Result.Fail(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        var allowed = bucket.EnsureCanSetPriority();
        if (allowed.IsFailed)
        {
            return allowed;
        }

        var changed = bucket.WithPriority(command.Priority);
        if (ReferenceEquals(changed, bucket))
        {
            return Result.Ok();
        }

        var committed = await ledger.CommitAsync(new LedgerCommit(BudgetLedger.Name, state.Version, saves: [changed]), cancellationToken)
            .ConfigureAwait(false);
        return committed.ToResult();
    }
}
