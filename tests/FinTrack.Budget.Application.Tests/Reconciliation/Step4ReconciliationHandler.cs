using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;
using Contract = FinTrack.Budget.Contracts.V1.Journal;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>
/// Step 4's <c>GetReconciliation</c> handler, as it was before home accounts and purposes (plan 2 step 21): the oracle of property 1 in
/// <see cref="ReconciliationPropertyTests"/>, which holds today's handler to it when there are neither. Do not change its rules. The only
/// edits to the original are its name, its visibility, the zero <c>Unbudgeted</c> and the <c>Rest</c> (everything) the contract now requires.
/// </summary>
internal sealed class Step4ReconciliationHandler(BudgetStateLoader loader, IClock clock, ISender sender)
    : IQueryHandler<GetReconciliation, Result<IReadOnlyList<ReconciliationDto>>>
{
    /// <inheritdoc />
    public async ValueTask<Result<IReadOnlyList<ReconciliationDto>>> Handle(GetReconciliation query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<IReadOnlyList<ReconciliationDto>>();
        }

        var snapshot = loaded.Value;
        if (snapshot.Settings is not { } settings)
        {
            return Result.Fail<IReadOnlyList<ReconciliationDto>>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        // One reading of the clock: today, and the recording time of the trial entry, are the same instant.
        var now = clock.UtcNow;
        var today = settings.Today(now);
        var asOf = query.AsOf ?? today;
        if (asOf > today)
        {
            return Result.Fail<IReadOnlyList<ReconciliationDto>>(AppError.BusinessRule(BudgetErrorCodes.EntryDateInFuture));
        }

        var state = snapshot.StateOn(asOf);
        var buckets = snapshot.Buckets
            .Where(bucket => bucket.Kind == BucketKind.Savings && (bucket.Status == BucketStatus.Active || state.BalanceOf(bucket.BucketId).Available.Amount != 0m))
            .ToList();
        var balances = await sender.Send(new GetAccountBalancesOn(asOf), cancellationToken).ConfigureAwait(false);
        if (balances.IsFailed)
        {
            return balances.ToResult<IReadOnlyList<ReconciliationDto>>();
        }

        // The query answers every account as created (by creation time, then ID), which is the order of the rows.
        var accounts = balances.Value
            .Where(account => account.Status == AccountStatus.Active || account.Balance is { Amount: not 0m })
            .ToList();

        IReadOnlyList<ReconciliationDto> rows =
        [
            .. buckets.Select(bucket => bucket.Currency)
                .Concat(accounts.Select(account => account.Currency))
                .Distinct()
                .OrderBy(currency => currency.Code, StringComparer.Ordinal)
                .Select(currency => Row(
                    currency,
                    [.. buckets.Where(bucket => bucket.Currency == currency)],
                    [.. accounts.Where(account => account.Currency == currency)],
                    state,
                    snapshot,
                    new Trial(settings.OwnerId, asOf, today, now))),
        ];

        return Result.Ok(rows);
    }

    private static ReconciliationDto Row(
        Currency currency,
        IReadOnlyList<Bucket> buckets,
        IReadOnlyList<AccountBalanceOnDto> accounts,
        BudgetState state,
        BudgetSnapshot snapshot,
        Trial trial)
    {
        var bucketsAvailable = buckets.Aggregate(Money.Zero(currency), (sum, bucket) => sum + state.BalanceOf(bucket.BucketId).Available);
        IReadOnlyList<ReconciliationAccountDto> rows =
        [
            .. accounts.Select(account => new ReconciliationAccountDto(account.AccountId, account.Balance, account.ObservedOn)),
        ];

        var mixedDates = accounts.Select(account => account.ObservedOn).OfType<DateOnly>().Distinct().Count() > 1;
        var reason = accounts.Count == 0
            ? BudgetErrorCodes.ReconciliationNoAccounts
            : accounts.Any(account => account.Balance is null && account.Status == AccountStatus.Active)
                ? BudgetErrorCodes.ReconciliationBalanceMissing
                : null;
        // Without home accounts and spending accounts the rest (plan 2 step 22) is everything.
        IReadOnlyList<Guid> bucketIds = [.. buckets.Select(bucket => bucket.Id).Order()];
        if (reason is not null)
        {
            return new ReconciliationDto(currency, bucketsAvailable, rows, Difference: null, reason, mixedDates, ProposedAdjustment: null)
            {
                Unbudgeted = Money.Zero(currency),
                Rest = new(bucketIds, rows, bucketsAvailable, Difference: null, reason),
            };
        }

        // Every account that counts has a balance here: an active one without it gave the reason, an archived one counts only with one.
        var difference = accounts.Aggregate(Money.Zero(currency), (sum, account) => sum + account.Balance!) - bucketsAvailable;
        return new ReconciliationDto(currency, bucketsAvailable, rows, difference, Reason: null, mixedDates, Propose(currency, difference, snapshot, trial))
        {
            Unbudgeted = Money.Zero(currency),
            Rest = new(bucketIds, rows, bucketsAvailable, difference, Reason: null),
        };
    }

    private static ProposedAdjustmentDto? Propose(Currency currency, Money difference, BudgetSnapshot snapshot, Trial trial)
    {
        if (difference.Amount == 0m)
        {
            return null;
        }

        if (difference.Amount > 0m)
        {
            return new ProposedAdjustmentDto(currency, difference, Contract.AdjustmentDirection.Increase);
        }

        var amount = -difference;
        return new ProposedAdjustmentDto(DecreaseFits(currency, amount, snapshot, trial) ? currency : null, amount, Contract.AdjustmentDirection.Decrease);
    }

    // Whether AddAdjustment (decrease, Unallocated of the currency, dated the day, recorded now) would pass invariant 1 and invariant 4.
    // Without an Unallocated bucket nothing is held there, and the decrease cannot fit.
    private static bool DecreaseFits(Currency currency, Money amount, BudgetSnapshot snapshot, Trial trial)
    {
        if (snapshot.FindUnallocated(currency) is not { } unallocated)
        {
            return false;
        }

        var entry = Adjustment.Create(
            JournalEntryId.From(Guid.CreateVersion7(trial.Now)),
            trial.Owner,
            unallocated.BucketId,
            amount,
            AdjustmentDirection.Decrease,
            trial.AsOf,
            trial.Today,
            new EntryInfo("Reconciliation", [], EntrySource.Manual),
            trial.Now).Value;

        var replayed = BudgetState.Replay(snapshot.Buckets, [.. snapshot.Journal, entry], trial.Today);
        return replayed.FirstOverdraft is null && replayed.FirstOverRepayment is null;
    }

    private sealed record Trial(OwnerId Owner, DateOnly AsOf, DateOnly Today, DateTimeOffset Now);
}
