using FinTrack.Accounts.Contracts.V1;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// Answers <see cref="GetAccountBalancesOn"/>: every account of the owner, archived ones included, as created (by creation time, then ID),
/// each with its latest effective observation dated on or before the day (reversals applied whatever their date: as known today, plan 2
/// C6). Needs no settings: the day is the caller's.
/// </summary>
public sealed class GetAccountBalancesOnHandler(AccountsStateLoader loader) : IQueryHandler<GetAccountBalancesOn, Result<IReadOnlyList<AccountBalanceOnDto>>>
{
    /// <inheritdoc />
    public async ValueTask<Result<IReadOnlyList<AccountBalanceOnDto>>> Handle(GetAccountBalancesOn query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<IReadOnlyList<AccountBalanceOnDto>>();
        }

        var snapshot = loaded.Value;
        IReadOnlyList<AccountBalanceOnDto> accounts =
        [
            .. snapshot.Accounts
                .OrderBy(account => account.CreatedAt)
                .ThenBy(account => account.Id)
                .Select(account => AccountContractMapping.ToBalanceOnDto(account, snapshot.State.AccountBalanceOn(account.AccountId, query.AsOf))),
        ];

        return Result.Ok(accounts);
    }
}
