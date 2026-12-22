using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// Sets an account's purpose (<c>POST /api/v1/accounts/{id}/purpose</c>, plan 2 C24). A document edit under Accounts' ledger version, like a
/// rename: it changes no replayed figure. Setting the current purpose succeeds and writes nothing. Fails with
/// <see cref="AccountsErrorCodes.AccountNotFound"/> (404) or <see cref="AccountsErrorCodes.AccountArchived"/> (422).
/// </summary>
/// <param name="Id">The account's ID.</param>
/// <param name="Purpose">Savings or spending.</param>
public sealed record SetAccountPurpose(Guid Id, AccountPurpose Purpose) : ICommand<Result>, ILedgerCommand;

/// <summary>Shape checks; which accounts may change is the domain's rule.</summary>
public sealed class SetAccountPurposeValidator : AbstractValidator<SetAccountPurpose>
{
    /// <summary>Creates the rules.</summary>
    public SetAccountPurposeValidator() => RuleFor(command => command.Purpose).IsInEnum();
}

/// <summary>Reads the state (version first), sets the purpose and commits the account under the version it read.</summary>
public sealed class SetAccountPurposeHandler(AccountsStateLoader loader, ILedger ledger) : ICommandHandler<SetAccountPurpose, Result>
{
    /// <inheritdoc />
    public async ValueTask<Result> Handle(SetAccountPurpose command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult();
        }

        var state = loaded.Value;
        if (state.FindAccount(command.Id) is not { } account)
        {
            return Result.Fail(AppError.NotFound(AccountsErrorCodes.AccountNotFound));
        }

        var changed = account.SetPurpose(AccountContractMapping.ToDomain(command.Purpose));
        if (changed.IsFailed)
        {
            return changed.ToResult();
        }

        if (ReferenceEquals(changed.Value, account))
        {
            return Result.Ok();
        }

        var committed = await ledger.CommitAsync(new LedgerCommit(AccountsLedger.Name, state.Version, saves: [changed.Value]), cancellationToken)
            .ConfigureAwait(false);
        return committed.ToResult();
    }
}
