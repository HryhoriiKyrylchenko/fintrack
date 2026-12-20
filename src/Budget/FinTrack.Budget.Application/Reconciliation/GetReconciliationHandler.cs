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

namespace FinTrack.Budget.Application.Reconciliation;

/// <summary>
/// Answers <see cref="GetReconciliation"/> (ARCHITECTURE 4.8, plan 2 C4): per currency, the <c>Available</c> of the savings buckets that
/// count against the balances of the accounts that count, on one day, as known today (<see cref="BudgetSnapshot.StateOn"/>), and the
/// adjustment that would settle the difference. Read only: nothing is written and nothing is logged (no amounts reach a log).
/// </summary>
/// <remarks>
/// <para>
/// "Active" is the status today, so for a past day an archived bucket or account counts when it held a non-zero amount on that day.
/// Archiving needs zero, so for today nothing changes. Investment buckets never count (phase 3).
/// </para>
/// <para>
/// The accounts side comes from the Accounts context (plan 2 C22): once Budget's own checks pass (settings, a day not after today), the
/// handler sends <see cref="GetAccountBalancesOn"/> through the mediator and never reads Accounts' collections (rule 3). Each ledger is read
/// at its own version and no transaction spans the two, so a write to either that lands between the reads shows on the next read. The
/// answer is advisory: its proposal is confirmed through <c>AddAdjustment</c>, which checks Budget's own invariants. A failure of the query
/// (a conflict of Accounts' loader) is passed on as it is.
/// </para>
/// <para>
/// A decrease is proposed on <c>Unallocated</c> only when <c>AddAdjustment</c> dated the day would pass invariant 1: a trial entry, built
/// as that command builds it and recorded now (so it is the last of its day), is replayed with the whole journal, and the proposal names
/// the bucket only when no savings bucket goes below zero and no repayment exceeds its loan. That is the writer's own check, so a
/// preselected proposal is accepted and one that is not preselected is refused with <c>bucket.insufficient_funds</c>.
/// </para>
/// </remarks>
public sealed class GetReconciliationHandler(BudgetStateLoader loader, IClock clock, ISender sender)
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
        if (reason is not null)
        {
            return new ReconciliationDto(currency, bucketsAvailable, rows, Difference: null, reason, mixedDates, ProposedAdjustment: null);
        }

        // Every account that counts has a balance here: an active one without it gave the reason, an archived one counts only with one.
        var difference = accounts.Aggregate(Money.Zero(currency), (sum, account) => sum + account.Balance!) - bucketsAvailable;
        return new ReconciliationDto(currency, bucketsAvailable, rows, difference, Reason: null, mixedDates, Propose(currency, difference, snapshot, trial));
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
