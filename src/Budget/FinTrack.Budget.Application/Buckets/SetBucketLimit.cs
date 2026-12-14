using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Budget.Application.Buckets;

/// <summary>
/// A bucket's limit from a day on, or its removal (<c>POST /api/v1/buckets/{id}/limit</c>, ARCHITECTURE 4.6, plan 1b B12), written as
/// a <c>LimitChanged</c>. Setting a limit on a bucket without one, or removing an absent one, is allowed; lowering it below what the
/// bucket holds too. Fails with <see cref="BudgetErrorCodes.BucketNotFound"/> (404); <see cref="BudgetErrorCodes.BucketSystemBucket"/>,
/// <see cref="BudgetErrorCodes.BucketArchived"/>, <see cref="BudgetErrorCodes.BucketCurrencyMismatch"/> (422, in this order); the entry's
/// own rules (<c>money.amount_not_positive</c>, <see cref="BudgetErrorCodes.EntryDateInFuture"/>); and
/// <see cref="BudgetErrorCodes.PlanPastPeriodChanged"/> (422) when it would change what a plan accrued in a month before the current one
/// (invariant 6, checked by <see cref="JournalWriter"/>). Repeats as for <see cref="AddDeposit"/>.
/// </summary>
/// <param name="Id">The entry's ID, a version 7 UUID from the client.</param>
/// <param name="BucketId">The bucket.</param>
/// <param name="Limit">The limit, above zero, in the bucket's currency; <c>null</c> removes it.</param>
/// <param name="OccurredOn">The day the limit applies from.</param>
/// <param name="Note">An optional note.</param>
/// <param name="Tags">Tags, possibly none.</param>
public sealed record SetBucketLimit(
    Guid Id,
    Guid BucketId,
    Money? Limit,
    DateOnly OccurredOn,
    string? Note,
    IReadOnlyList<string> Tags) : ICommand<Result>, ILedgerCommand;

/// <summary>Shape checks: a bucket ID, note and tags.</summary>
public sealed class SetBucketLimitValidator : AbstractValidator<SetBucketLimit>
{
    /// <summary>Creates the rules.</summary>
    public SetBucketLimitValidator()
    {
        RuleFor(command => command.BucketId).NotEmpty();
        RuleFor(command => command.Note).EntryNote();
        RuleFor(command => command.Tags).EntryTags();
        RuleForEach(command => command.Tags).EntryTag();
    }
}

/// <summary>Finds the bucket, checks it, and writes the limit through <see cref="JournalWriter"/>, whose replay holds it to invariant 6.</summary>
public sealed class SetBucketLimitHandler(JournalWriter writer) : ICommandHandler<SetBucketLimit, Result>
{
    /// <inheritdoc />
    public ValueTask<Result> Handle(SetBucketLimit command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return writer.WriteAsync(
            command.Id,
            context => context.ResolveTarget(command.BucketId, unallocated: null).Map(bucket => new JournalDraft(
                LimitChanged.Create(
                        context.EntryId, context.Owner, bucket.BucketId, command.Limit, command.OccurredOn, context.Today,
                        new EntryInfo(command.Note, command.Tags, EntrySource.Manual), context.Now)
                    .Map(entry => (JournalEntry)entry),
                LimitRules.CheckTarget(bucket, command.Limit))),
            cancellationToken);
    }
}
