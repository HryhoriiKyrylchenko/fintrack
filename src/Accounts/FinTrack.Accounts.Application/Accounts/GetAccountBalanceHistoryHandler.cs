using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// Answers <see cref="GetAccountBalanceHistory"/>: the account's observations, newest first in the replay order, each with the reversal
/// that cancelled it; reversals are not rows. Fails with <see cref="AccountsErrorCodes.AccountNotFound"/> (404).
/// </summary>
public sealed class GetAccountBalanceHistoryHandler(AccountsStateLoader loader) : IQueryHandler<GetAccountBalanceHistory, Result<IReadOnlyList<BalanceObservationDto>>>
{
    /// <inheritdoc />
    public async ValueTask<Result<IReadOnlyList<BalanceObservationDto>>> Handle(GetAccountBalanceHistory query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<IReadOnlyList<BalanceObservationDto>>();
        }

        var snapshot = loaded.Value;
        if (snapshot.FindAccount(query.AccountId) is not { } account)
        {
            return Result.Fail<IReadOnlyList<BalanceObservationDto>>(AppError.NotFound(AccountsErrorCodes.AccountNotFound));
        }

        var reversedBy = snapshot.Journal.OfType<Reversal>().ToDictionary(reversal => reversal.ReversedEntryId.Value, reversal => reversal.Id);
        IReadOnlyList<BalanceObservationDto> observations =
        [
            .. ReplayOrder.Sort(snapshot.Journal.OfType<BalanceObserved>().Where(observed => observed.AccountId == account.AccountId))
                .Reverse()
                .Select(observed => new BalanceObservationDto(
                    observed.Id,
                    observed.OccurredOn,
                    observed.Balance,
                    observed.RecordedAt,
                    observed.Note,
                    observed.Tags,
                    observed.GroupId,
                    observed.Source.Value,
                    observed.ExternalId,
                    reversedBy.TryGetValue(observed.Id, out var reversal) ? reversal : null)),
        ];

        return Result.Ok(observations);
    }
}
