using FinTrack.Accounts.Application.Settings;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// Archives an account (<c>POST /api/v1/accounts/{id}/archive</c>, ARCHITECTURE 14.2): it frees its name and takes no new balance. Only
/// when its balance today is zero or it has none: its latest effective observation dated on or before today, so when the latest one is
/// reversed and an earlier one that is not zero counts again, archiving is refused. Archiving an archived account succeeds and writes
/// nothing. Fails with <see cref="AccountsErrorCodes.SettingsNotFound"/> (404, before the first run: "today" is in the owner's time zone,
/// from Budget's <c>GetOwnerSettings</c>), <see cref="AccountsErrorCodes.AccountNotFound"/> (404) or <see cref="AccountsErrorCodes.AccountNotEmpty"/> (422).
/// </summary>
/// <param name="Id">The account's ID.</param>
public sealed record ArchiveAccount(Guid Id) : ICommand<Result>, ILedgerCommand;

/// <summary>Reads the state (version first) and today, archives the account by its replayed balance today and commits it under the version it read.</summary>
public sealed class ArchiveAccountHandler(AccountsStateLoader loader, ILedger ledger, ISender sender, IClock clock) : ICommandHandler<ArchiveAccount, Result>
{
    /// <inheritdoc />
    public async ValueTask<Result> Handle(ArchiveAccount command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult();
        }

        // The balance is the one of today in the owner's time zone, which needs the settings (as for ArchiveBucket, plan 1b B20).
        var today = await OwnerToday.ReadAsync(sender, clock, cancellationToken).ConfigureAwait(false);
        if (today.IsFailed)
        {
            return today.ToResult();
        }

        var state = loaded.Value;
        if (state.FindAccount(command.Id) is not { } account)
        {
            return Result.Fail(AppError.NotFound(AccountsErrorCodes.AccountNotFound));
        }

        if (account.Status == AccountStatus.Archived)
        {
            return Result.Ok();
        }

        var archived = account.Archive(state.State.AccountBalanceOn(account.AccountId, today.Value)?.Balance);
        if (archived.IsFailed)
        {
            return archived.ToResult();
        }

        var committed = await ledger.CommitAsync(new LedgerCommit(AccountsLedger.Name, state.Version, saves: [archived.Value]), cancellationToken)
            .ConfigureAwait(false);
        return committed.ToResult();
    }
}
