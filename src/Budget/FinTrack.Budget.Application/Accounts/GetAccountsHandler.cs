using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;
using DomainStatus = FinTrack.Budget.Domain.Accounts.AccountStatus;

namespace FinTrack.Budget.Application.Accounts;

/// <summary>
/// Answers <see cref="GetAccounts"/>: the owner's accounts as created (by creation time, then ID, so accounts created in one commit keep a
/// stable order), archived ones only on request, each with its balance today (<c>BudgetState.AccountBalanceOn</c>). Before the owner's
/// settings exist there is no "today", and nothing can have been recorded yet (a balance needs the settings), so every balance is
/// <c>null</c>.
/// </summary>
public sealed class GetAccountsHandler(BudgetStateLoader loader, IClock clock) : IQueryHandler<GetAccounts, Result<IReadOnlyList<AccountDto>>>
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

        var snapshot = loaded.Value;
        var state = snapshot.Settings is { } settings ? snapshot.StateAsOf(settings.Today(clock.UtcNow)) : null;

        IReadOnlyList<AccountDto> accounts =
        [
            .. snapshot.Accounts
                .Where(account => query.IncludeArchived || account.Status == DomainStatus.Active)
                .OrderBy(account => account.CreatedAt)
                .ThenBy(account => account.Id)
                .Select(account => AccountContractMapping.ToDto(account, state?.AccountBalanceOn(account.AccountId, state.Today))),
        ];

        return Result.Ok(accounts);
    }
}
