using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Accounts.Domain.State;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Accounts.Application.Journal;

/// <summary>
/// Cancels one recorded balance (<c>POST /api/v1/accounts/balances/reversals</c>, plan 2 C22): it then counts as if it was never recorded.
/// The checks of Budget's <c>ReverseEntry</c>, in its order: <see cref="AccountsErrorCodes.EntryNotFound"/> (404); after a repeat,
/// <see cref="AccountsErrorCodes.EntryNotReversible"/> (a reversal), <see cref="AccountsErrorCodes.EntryAlreadyReversed"/>,
/// <see cref="AccountsErrorCodes.AccountArchived"/> (an observation of an archived account, which keeps the balance it was archived with);
/// then <see cref="AccountsErrorCodes.EntryDateInFuture"/> (422 each). Repeats as for every journal command (invariant 13).
/// </summary>
/// <param name="Id">The reversal's ID, a version 7 UUID from the client.</param>
/// <param name="ReversedEntryId">The entry to cancel.</param>
/// <param name="OccurredOn">The day of the correction.</param>
/// <param name="Note">An optional note, for example why.</param>
/// <param name="Tags">Tags, possibly none.</param>
public sealed record ReverseBalanceObservation(Guid Id, Guid ReversedEntryId, DateOnly OccurredOn, string? Note, IReadOnlyList<string> Tags)
    : ICommand<Result>, ILedgerCommand;

/// <summary>Shape checks: note and tags.</summary>
public sealed class ReverseBalanceObservationValidator : AbstractValidator<ReverseBalanceObservation>
{
    /// <summary>Creates the rules.</summary>
    public ReverseBalanceObservationValidator()
    {
        RuleFor(command => command.Note).EntryNote();
        RuleFor(command => command.Tags).EntryTags();
        RuleForEach(command => command.Tags).EntryTag();
    }
}

/// <summary>Finds the entry, checks that it may be reversed, and writes the reversal through <see cref="AccountsJournalWriter"/>.</summary>
public sealed class ReverseBalanceObservationHandler(AccountsJournalWriter writer) : ICommandHandler<ReverseBalanceObservation, Result>
{
    /// <inheritdoc />
    public ValueTask<Result> Handle(ReverseBalanceObservation command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return writer.WriteAsync(
            command.Id,
            context =>
            {
                if (context.State.FindEntry(command.ReversedEntryId) is not { } target)
                {
                    return Result.Fail<AccountsDraft>(AppError.NotFound(AccountsErrorCodes.EntryNotFound));
                }

                var entry = Reversal.Create(
                        context.EntryId, context.Owner, target.EntryId, command.OccurredOn, context.Today,
                        new EntryInfo(command.Note, command.Tags, EntrySource.Manual), context.Now)
                    .Map(reversal => (AccountsJournalEntry)reversal);

                return Result.Ok(new AccountsDraft(entry, Rules(target, context.State)));
            },
            cancellationToken);
    }

    private static Result Rules(AccountsJournalEntry target, AccountsSnapshot state)
    {
        if (target is Reversal)
        {
            return Result.Fail(AppError.BusinessRule(AccountsErrorCodes.EntryNotReversible));
        }

        if (AccountsState.ReversedEntryIds(state.Journal).Contains(target.Id))
        {
            return Result.Fail(AppError.BusinessRule(AccountsErrorCodes.EntryAlreadyReversed));
        }

        // An archived account keeps the balance it was archived with (zero or none, plan 2 step 3); reversing an observation could change it.
        return target switch
        {
            BalanceObserved observed => state.FindAccount(observed.AccountId.Value) is { Status: AccountStatus.Archived }
                ? Result.Fail(AppError.BusinessRule(AccountsErrorCodes.AccountArchived))
                : Result.Ok(),
            _ => throw new InvalidOperationException($"The reversal does not know entry type {target.GetType().Name}."),
        };
    }
}
