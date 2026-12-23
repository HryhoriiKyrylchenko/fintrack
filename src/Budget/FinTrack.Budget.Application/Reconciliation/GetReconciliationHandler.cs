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
/// Answers <see cref="GetReconciliation"/> (ARCHITECTURE 4.8, plan 2 C4 and C24): per currency, the <c>Available</c> of the savings buckets
/// that count against the balances of the accounts that count, on one day, as known today (<see cref="BudgetSnapshot.StateOn"/>), split
/// into groups of linked accounts, the rest and the unlinked spending accounts (<see cref="ReconciliationParts"/>), and the adjustments
/// that would settle the differences. Read only: nothing is written and nothing is logged (no amounts reach a log).
/// </summary>
/// <remarks>
/// <para>
/// "Active" is the status today, so for a past day an archived bucket or account counts when it held a non-zero amount on that day.
/// Archiving needs zero, so for today nothing changes. Investment buckets never count (phase 3). A past day also uses today's home
/// accounts and today's purposes of the accounts.
/// </para>
/// <para>
/// The accounts side comes from the Accounts context (plan 2 C22): once Budget's own checks pass (settings, a day not after today), the
/// handler sends <see cref="GetAccountBalancesOn"/> through the mediator and never reads Accounts' collections (rule 3). Each ledger is read
/// at its own version and no transaction spans the two, so a write to either that lands between the reads shows on the next read. The
/// answer is advisory: its proposals are confirmed through <c>AddAdjustment</c>, which checks Budget's own invariants. A failure of the
/// query (a conflict of Accounts' loader) is passed on as it is.
/// </para>
/// <para>
/// A proposal is made per part: for a group on its <c>Unallocated</c>, or else on its only bucket; for the rest on <c>Unallocated</c> when
/// that is in no group; never on an archived bucket. A decrease names its bucket only when <c>AddAdjustment</c> dated the day would pass
/// invariant 1: a trial entry, built as that command builds it and recorded now (so it is the last of its day), is replayed with the whole
/// journal, and the proposal names the bucket only when no savings bucket goes below zero and no repayment exceeds its loan. That is the
/// writer's own check, so a preselected proposal is accepted, and a decrease that is not preselected for its only candidate is refused
/// with <c>bucket.insufficient_funds</c>.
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
        IReadOnlyList<CountedBucket> counted = [.. buckets.Select(bucket => new CountedBucket(bucket, state.BalanceOf(bucket.BucketId).Available))];
        var split = ReconciliationParts.Split(currency, counted, accounts);
        var bucketsAvailable = counted.Aggregate(Money.Zero(currency), (sum, bucket) => sum + bucket.Available);
        var mixedDates = accounts.Select(account => account.ObservedOn).OfType<DateOnly>().Distinct().Count() > 1;

        return new ReconciliationDto(
            currency,
            bucketsAvailable,
            AccountRows(accounts),
            split.Difference,
            split.Reason,
            mixedDates,
            ProposeForRest(currency, split, snapshot, trial))
        {
            Unbudgeted = split.Unbudgeted,
            Groups = [.. split.Groups.Select(group => Group(currency, group, snapshot, trial))],
            Rest = Rest(split.Rest),
        };
    }

    private static ReconciliationRestDto Rest(ReconciliationPart rest) =>
        new([.. rest.Buckets.Select(bucket => bucket.Id)], AccountRows(rest.Accounts), rest.BucketsAvailable, rest.Difference, rest.Reason);

    private static ReconciliationGroupDto Group(Currency currency, ReconciliationPart group, BudgetSnapshot snapshot, Trial trial)
    {
        // The group's Unallocated, otherwise its only bucket, otherwise the owner chooses. An archived bucket takes no entry.
        var target = group.Buckets.FirstOrDefault(bucket => bucket.SystemRole == BucketSystemRole.Unallocated)
            ?? (group.Buckets.Count == 1 ? group.Buckets[0] : null);
        if (target?.Status == BucketStatus.Archived)
        {
            target = null;
        }

        return new ReconciliationGroupDto(
            [.. group.Buckets.Select(bucket => bucket.Id)],
            AccountRows(group.Accounts),
            group.BucketsAvailable,
            group.Difference,
            group.Unbudgeted,
            group.Reason,
            Propose(currency, group.Difference, target, snapshot, trial));
    }

    // The rest preselects Unallocated only when it is not in a group: otherwise the adjustment would change that group and leave the rest's
    // difference.
    private static ProposedAdjustmentDto? ProposeForRest(Currency currency, ReconciliationSplit split, BudgetSnapshot snapshot, Trial trial)
    {
        var unallocated = snapshot.FindUnallocated(currency);
        var grouped = unallocated is not null && split.Groups.Any(group => group.Buckets.Any(bucket => bucket.Id == unallocated.Id));
        var proposal = Propose(currency, split.Rest.Difference, grouped ? null : unallocated, snapshot, trial);

        // An increase creates a missing Unallocated, so it is preselected without one.
        return unallocated is null && proposal is { Direction: Contract.AdjustmentDirection.Increase }
            ? proposal with { Unallocated = currency }
            : proposal;
    }

    // The proposal that settles a part's difference on the target bucket. No bucket is named without a target, or for a decrease the target
    // cannot bear. Unallocated is named by its currency, any other bucket by its ID.
    private static ProposedAdjustmentDto? Propose(Currency currency, Money? difference, Bucket? target, BudgetSnapshot snapshot, Trial trial)
    {
        if (difference is null || difference.Amount == 0m)
        {
            return null;
        }

        var increase = difference.Amount > 0m;
        var amount = increase ? difference : -difference;
        var direction = increase ? Contract.AdjustmentDirection.Increase : Contract.AdjustmentDirection.Decrease;
        var named = target is not null && (increase || DecreaseFits(target, amount, snapshot, trial)) ? target : null;

        return named?.SystemRole == BucketSystemRole.Unallocated
            ? new ProposedAdjustmentDto(currency, amount, direction)
            : new ProposedAdjustmentDto(null, amount, direction, named?.Id);
    }

    // Whether AddAdjustment (decrease of the bucket, dated the day, recorded now) would pass invariant 1 and invariant 4.
    private static bool DecreaseFits(Bucket bucket, Money amount, BudgetSnapshot snapshot, Trial trial)
    {
        var entry = Adjustment.Create(
            JournalEntryId.From(Guid.CreateVersion7(trial.Now)),
            trial.Owner,
            bucket.BucketId,
            amount,
            AdjustmentDirection.Decrease,
            trial.AsOf,
            trial.Today,
            new EntryInfo("Reconciliation", [], EntrySource.Manual),
            trial.Now).Value;

        var replayed = BudgetState.Replay(snapshot.Buckets, [.. snapshot.Journal, entry], trial.Today);
        return replayed.FirstOverdraft is null && replayed.FirstOverRepayment is null;
    }

    private static IReadOnlyList<ReconciliationAccountDto> AccountRows(IReadOnlyList<AccountBalanceOnDto> accounts) =>
        [.. accounts.Select(account => new ReconciliationAccountDto(account.AccountId, account.Balance, account.ObservedOn, Purpose(account.Purpose)))];

    private static ReconciliationAccountPurpose Purpose(AccountPurpose purpose) => purpose switch
    {
        AccountPurpose.Savings => ReconciliationAccountPurpose.Savings,
        AccountPurpose.Spending => ReconciliationAccountPurpose.Spending,
        _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown account purpose."),
    };

    private sealed record Trial(OwnerId Owner, DateOnly AsOf, DateOnly Today, DateTimeOffset Now);
}
