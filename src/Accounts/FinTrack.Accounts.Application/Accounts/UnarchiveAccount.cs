using FinTrack.Accounts.Domain;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// Makes an archived account active again (<c>POST /api/v1/accounts/{id}/unarchive</c>, ARCHITECTURE 14.2), with its whole history.
/// Unarchiving an active account succeeds and writes nothing. Fails with <see cref="AccountsErrorCodes.AccountNotFound"/> (404) or
/// <see cref="AccountsErrorCodes.AccountNameTaken"/> (422: an active account now has its name).
/// </summary>
/// <param name="Id">The account's ID.</param>
public sealed record UnarchiveAccount(Guid Id) : ICommand<Result>, ILedgerCommand;

/// <summary>Reads the state (version first), unarchives the account and commits it under the version it read.</summary>
public sealed class UnarchiveAccountHandler(AccountsStateLoader loader, ILedger ledger) : ICommandHandler<UnarchiveAccount, Result>
{
    /// <inheritdoc />
    public async ValueTask<Result> Handle(UnarchiveAccount command, CancellationToken cancellationToken)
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

        var unarchived = account.Unarchive(state.Accounts);
        if (unarchived.IsFailed)
        {
            return unarchived.ToResult();
        }

        if (ReferenceEquals(unarchived.Value, account))
        {
            return Result.Ok();
        }

        var committed = await ledger.CommitAsync(new LedgerCommit(AccountsLedger.Name, state.Version, saves: [unarchived.Value]), cancellationToken)
            .ConfigureAwait(false);
        return committed.ToResult();
    }
}
