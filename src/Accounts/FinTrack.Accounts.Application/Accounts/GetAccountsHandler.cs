using FinTrack.Accounts.Application.Settings;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;
using DomainStatus = FinTrack.Accounts.Domain.Accounts.AccountStatus;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// Answers <see cref="GetAccounts"/>: the owner's accounts as created (by creation time, then ID, so accounts created in one commit keep a
/// stable order), archived ones only on request, each with its balance today (<c>AccountsState.AccountBalanceOn</c>). Before the owner's
/// settings exist (Budget answers <c>settings.not_found</c>) there is no "today", and nothing can have been recorded yet (a balance needs the
/// settings), so every balance is <c>null</c>; any other failure of the settings query is passed on.
/// </summary>
public sealed class GetAccountsHandler(AccountsStateLoader loader, ISender sender, IClock clock) : IQueryHandler<GetAccounts, Result<IReadOnlyList<AccountDto>>>
{
    /// <inheritdoc />
    public async ValueTask<Result<IReadOnlyList<AccountDto>>> Handle(GetAccounts query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<IReadOnlyList<AccountDto>>();
        }

        var today = await OwnerToday.ReadAsync(sender, clock, cancellationToken).ConfigureAwait(false);
        if (today.IsFailed && !today.Errors.OfType<AppError>().Any(error => error.Code == AccountsErrorCodes.SettingsNotFound))
        {
            return today.ToResult<IReadOnlyList<AccountDto>>();
        }

        var snapshot = loaded.Value;
        IReadOnlyList<AccountDto> accounts =
        [
            .. snapshot.Accounts
                .Where(account => query.IncludeArchived || account.Status == DomainStatus.Active)
                .OrderBy(account => account.CreatedAt)
                .ThenBy(account => account.Id)
                .Select(account => AccountContractMapping.ToDto(
                    account, today.IsSuccess ? snapshot.State.AccountBalanceOn(account.AccountId, today.Value) : null)),
        ];

        return Result.Ok(accounts);
    }
}
