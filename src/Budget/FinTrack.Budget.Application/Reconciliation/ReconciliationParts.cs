using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Application.Reconciliation;

/// <summary>A bucket that counts in a reconciliation, with its <c>Available</c> on the day asked; its home accounts are today's.</summary>
/// <param name="Bucket">The bucket.</param>
/// <param name="Available">Its <c>Available</c> on the day, in the bucket's currency.</param>
public sealed record CountedBucket(Bucket Bucket, Money Available);

/// <summary>One group of linked buckets and accounts, or the rest.</summary>
/// <param name="Buckets">The part's buckets, by ID (creation order).</param>
/// <param name="Accounts">The part's accounts, in the order given.</param>
/// <param name="BucketsAvailable">The sum of the buckets' <c>Available</c>.</param>
/// <param name="Difference">What is wrong: accounts minus buckets, without the unbudgeted money; <c>null</c> exactly when there is a reason.</param>
/// <param name="Unbudgeted">What a part with a spending account holds beyond its buckets; zero otherwise, and when there is a reason.</param>
/// <param name="Reason">Why there is no difference: a stable error code, or <c>null</c>.</param>
public sealed record ReconciliationPart(
    IReadOnlyList<Bucket> Buckets,
    IReadOnlyList<AccountBalanceOnDto> Accounts,
    Money BucketsAvailable,
    Money? Difference,
    Money Unbudgeted,
    string? Reason);

/// <summary>The parts of one currency and the currency row's totals.</summary>
/// <param name="Groups">The groups, by their oldest bucket.</param>
/// <param name="Rest">
/// The buckets without a counted home account and the savings accounts no counted bucket names; possibly empty, with difference zero.
/// Empty buckets without an account are settled too when the currency has an account: there is nothing to compare.
/// </param>
/// <param name="UnlinkedSpending">The spending accounts no counted bucket names, in the order given: wholly unbudgeted.</param>
/// <param name="Difference">The sum of the parts' differences; <c>null</c> exactly when there is a reason (all or nothing, C4).</param>
/// <param name="Reason">A missing balance anywhere, otherwise a rest with nothing to compare its buckets with, otherwise <c>null</c>.</param>
/// <param name="Unbudgeted">The groups' unbudgeted money and the unlinked spending balances that are known; partial when a balance is missing.</param>
public sealed record ReconciliationSplit(
    IReadOnlyList<ReconciliationPart> Groups,
    ReconciliationPart Rest,
    IReadOnlyList<AccountBalanceOnDto> UnlinkedSpending,
    Money? Difference,
    string? Reason,
    Money Unbudgeted);

/// <summary>
/// Splits one currency's reconciliation into groups of linked buckets and accounts, the rest and the unlinked spending accounts, and
/// computes each part's figures and the row's totals (plan 2 C24). Pure: the caller decides what counts.
/// </summary>
public static class ReconciliationParts
{
    /// <summary>The split of one currency.</summary>
    /// <param name="currency">The currency of every bucket and account given.</param>
    /// <param name="buckets">The buckets that count. A home account that is not among <paramref name="accounts"/> links nothing.</param>
    /// <param name="accounts">The accounts that count, in creation order; an archived one has a balance.</param>
    public static ReconciliationSplit Split(Currency currency, IReadOnlyList<CountedBucket> buckets, IReadOnlyList<AccountBalanceOnDto> accounts)
    {
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(buckets);
        ArgumentNullException.ThrowIfNull(accounts);

        var counted = accounts.Select(account => account.AccountId).ToHashSet();
        var oldestFirst = buckets.OrderBy(bucket => bucket.Bucket.Id).ToList();
        var waiting = oldestFirst.Where(bucket => bucket.Bucket.HomeAccountIds.Any(counted.Contains)).ToList();
        var rest = oldestFirst.Except(waiting).ToList();

        // A group starts with the oldest bucket not yet in one, so the groups come out in that order. A bucket that names one of the
        // group's accounts joins and brings its own, until no waiting bucket does.
        var groups = new List<ReconciliationPart>();
        var grouped = new HashSet<Guid>();
        while (waiting.Count > 0)
        {
            var members = new List<CountedBucket>();
            var linked = new HashSet<Guid>();
            for (var next = waiting[0]; next is not null; next = waiting.Find(bucket => bucket.Bucket.HomeAccountIds.Any(linked.Contains)))
            {
                waiting.Remove(next);
                members.Add(next);
                linked.UnionWith(next.Bucket.HomeAccountIds.Where(counted.Contains));
            }

            grouped.UnionWith(linked);
            groups.Add(Part(
                currency,
                [.. members.OrderBy(bucket => bucket.Bucket.Id)],
                [.. accounts.Where(account => linked.Contains(account.AccountId))],
                noAccounts: false));
        }

        var unlinked = accounts.Where(account => !grouped.Contains(account.AccountId)).ToList();
        IReadOnlyList<AccountBalanceOnDto> savings = [.. unlinked.Where(account => account.Purpose != AccountPurpose.Spending)];

        // Empty buckets need no account, or an old empty Unallocated would hide the total of settled groups. A currency without any
        // account keeps the reason (step 4).
        var noAccounts = savings.Count == 0 && rest.Count > 0 && (accounts.Count == 0 || rest.Exists(bucket => bucket.Available.Amount != 0m));
        var restPart = Part(currency, rest, savings, noAccounts);
        IReadOnlyList<AccountBalanceOnDto> spending = [.. unlinked.Where(account => account.Purpose == AccountPurpose.Spending)];

        var reason = accounts.Any(IsMissing) ? BudgetErrorCodes.ReconciliationBalanceMissing : restPart.Reason;
        ReconciliationPart[] parts = [.. groups, restPart];
        var difference = reason is null ? Sum(currency, parts.Select(part => part.Difference).OfType<Money>()) : null;
        var unbudgeted = Sum(currency, groups.Select(group => group.Unbudgeted).Concat(spending.Select(account => account.Balance).OfType<Money>()));

        return new ReconciliationSplit(groups, restPart, spending, difference, reason, unbudgeted);
    }

    // A group or the rest. Only a group can hold a spending account.
    private static ReconciliationPart Part(
        Currency currency,
        IReadOnlyList<CountedBucket> buckets,
        IReadOnlyList<AccountBalanceOnDto> accounts,
        bool noAccounts)
    {
        IReadOnlyList<Bucket> members = [.. buckets.Select(bucket => bucket.Bucket)];
        var available = Sum(currency, buckets.Select(bucket => bucket.Available));
        var zero = Money.Zero(currency);

        var reason = noAccounts
            ? BudgetErrorCodes.ReconciliationNoAccounts
            : accounts.Any(IsMissing)
                ? BudgetErrorCodes.ReconciliationBalanceMissing
                : null;
        if (reason is not null)
        {
            return new ReconciliationPart(members, accounts, available, Difference: null, zero, reason);
        }

        var raw = Sum(currency, accounts.Select(account => account.Balance).OfType<Money>()) - available;
        var surplusIsUnbudgeted = raw.Amount > 0m && accounts.Any(account => account.Purpose == AccountPurpose.Spending);

        return surplusIsUnbudgeted
            ? new ReconciliationPart(members, accounts, available, Difference: zero, raw, Reason: null)
            : new ReconciliationPart(members, accounts, available, raw, zero, Reason: null);
    }

    // An archived account without a balance does not count, so the caller does not give one.
    private static bool IsMissing(AccountBalanceOnDto account) => account.Balance is null && account.Status == AccountStatus.Active;

    private static Money Sum(Currency currency, IEnumerable<Money> amounts) =>
        amounts.Aggregate(Money.Zero(currency), (sum, amount) => sum + amount);
}
