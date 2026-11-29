using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Budget.Application.Journal;

/// <summary>
/// New money into one bucket (<c>POST /api/v1/journal/deposits</c>). The target is a bucket by ID or the
/// <c>Unallocated</c> bucket of a currency, created in the same commit when it does not exist yet (D5).
/// A repeat with the same ID and content writes nothing; with other content it fails with
/// <see cref="BudgetErrorCodes.EntryIdReused"/> (invariant 13, D4). A deposit that would leave a limited bucket's
/// <c>NetContributed</c> above the limit of its date fails with <see cref="BudgetErrorCodes.BucketLimitExceeded"/> (422, plan 1b
/// B12), unless it carries a raise high enough.
/// </summary>
/// <param name="Id">The entry's ID, a version 7 UUID from the client.</param>
/// <param name="Amount">Strictly positive, in the target's currency.</param>
/// <param name="OccurredOn">The business date.</param>
/// <param name="BucketId">The target bucket, or <c>null</c> when <paramref name="Unallocated"/> is set.</param>
/// <param name="Unallocated">The currency of the target <c>Unallocated</c> bucket, or <c>null</c>.</param>
/// <param name="Note">An optional note.</param>
/// <param name="Tags">Tags, possibly none.</param>
/// <param name="PlanId">
/// The contribution plan of the receiving bucket that the deposit pays (plan 1b B9), or <c>null</c> for a one-time deposit; fails with
/// <see cref="BudgetErrorCodes.PlanNotFound"/> (404) or <see cref="BudgetErrorCodes.PlanBucketMismatch"/> (422).
/// </param>
/// <param name="RaiseLimit">
/// The confirmed raise of the receiving bucket's limit (plan 1b B12), written as a <c>LimitChanged</c> dated like the deposit in the same
/// commit, or <c>null</c>. Not on <c>Unallocated</c> (<see cref="BudgetErrorCodes.BucketSystemBucket"/>).
/// </param>
/// <param name="GroupId">The group of the deposit and its raise (B15): required with <paramref name="RaiseLimit"/>, <c>null</c> without.</param>
public sealed record AddDeposit(
    Guid Id,
    Money Amount,
    DateOnly OccurredOn,
    Guid? BucketId,
    Currency? Unallocated,
    string? Note,
    IReadOnlyList<string> Tags,
    Guid? PlanId = null,
    RaiseLimit? RaiseLimit = null,
    Guid? GroupId = null) : ICommand<Result>, ILedgerCommand, IBucketEntryCommand;

/// <summary>
/// Shape checks (<see cref="BucketEntryValidator{TCommand}"/>), a plan ID that is not empty when set, and a raise: with a group ID
/// (and none without a raise), an ID and a limit, and every ID of the command different. A limit not above zero is the entry's own
/// rule (<c>money.amount_not_positive</c>) and one in another currency than the bucket's is <c>bucket.currency_mismatch</c>, as for
/// <c>SetBucketLimit</c>: one code per fault.
/// </summary>
public sealed class AddDepositValidator : BucketEntryValidator<AddDeposit>
{
    /// <summary>Creates the rules.</summary>
    public AddDepositValidator()
    {
        RuleFor(command => command.PlanId).NotEqual(Guid.Empty);
        RuleFor(command => command.GroupId).NotNull().When(command => command.RaiseLimit is not null);
        RuleFor(command => command.GroupId).Null().When(command => command.RaiseLimit is null);
        When(command => command.RaiseLimit is not null, () =>
        {
            RuleFor(command => command.RaiseLimit!.Id).NotEmpty()
                .Must((command, id) => id != command.Id && id != command.GroupId).WithErrorCode(Buckets.RaiseLimit.DistinctIds);
            RuleFor(command => command.RaiseLimit!.Limit).NotNull();
            RuleFor(command => command.GroupId)
                .Must((command, group) => group != command.Id).WithErrorCode(Buckets.RaiseLimit.DistinctIds);
        });
    }
}

/// <summary>Writes the deposit, and its limit raise when it has one, through <see cref="BucketEntryWriter"/>; its own rule is its plan's (B9).</summary>
public sealed class AddDepositHandler(BucketEntryWriter writer) : ICommandHandler<AddDeposit, Result>
{
    /// <inheritdoc />
    public ValueTask<Result> Handle(AddDeposit command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return writer.WriteAsync(
            command,
            command.RaiseLimit,
            command.GroupId,
            arguments => Deposit.Create(
                    arguments.Id, arguments.OwnerId, arguments.BucketId, command.Amount, command.OccurredOn, arguments.Today, arguments.Info, arguments.RecordedAt,
                    command.PlanId is { } planId ? Domain.Plans.PlanId.From(planId) : null)
                .Map(entry => (JournalEntry)entry),
            (bucket, context) => PlanRules.CheckContribution(command.PlanId, bucket, context.Balances),
            cancellationToken);
    }
}
