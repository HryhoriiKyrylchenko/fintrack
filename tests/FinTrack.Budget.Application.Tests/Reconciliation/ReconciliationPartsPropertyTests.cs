using CsCheck;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Application.Reconciliation;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using static FinTrack.Budget.Application.Tests.Reconciliation.ReconciliationPartsFixtures;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>
/// The properties of <see cref="ReconciliationParts"/> (plan 2 step 21): the parts partition the counted nodes along the links, the order of
/// the input changes nothing, and the money adds up.
/// </summary>
public class ReconciliationPartsPropertyTests
{
    // Home accounts are drawn from more indexes than there can be accounts: an index without an account is a dangling ID.
    private const int MaxAccounts = 8;
    private const int HomeIndexes = 12;

    private sealed record AccountSpec(long Units, bool Missing, bool Spending, bool Archived, int Order);

    private sealed record BucketSpec(long Units, int[] Homes, bool Archived, int Order);

    private sealed record Spec(AccountSpec[] Accounts, BucketSpec[] Buckets);

    private static readonly Gen<AccountSpec> Accounts = Gen.Select(
        Gen.Long[1, 30_000], Gen.Int[0, 9], Gen.Bool, Gen.Int[0, 4], Gen.Int,
        (units, missing, spending, archived, order) => new AccountSpec(units, missing == 0, spending, archived == 0, order));

    private static readonly Gen<BucketSpec> Buckets = Gen.Select(
        Gen.Long[0, 30_000], Gen.Frequency((4, Gen.Int[0, 1]), (1, Gen.Int[2, 4])).SelectMany(count => Gen.Int[0, HomeIndexes - 1].Array[count]),
        Gen.Int[0, 4], Gen.Int,
        (units, homes, archived, order) => new BucketSpec(units, homes, archived == 0, order));

    private static readonly Gen<Spec> Specs = Gen.Select(Accounts.Array[0, MaxAccounts], Buckets.Array[0, 8], (accounts, buckets) => new Spec(accounts, buckets));

    [Fact]
    public void TheParts_PartitionTheCountedNodes_AlongTheLinks() =>
        Specs.Sample(spec =>
        {
            var (buckets, accounts) = Build(spec);
            var split = ReconciliationParts.Split(Currency.Pln, buckets, accounts);
            ReconciliationPart[] parts = [.. split.Groups, split.Rest];

            parts.SelectMany(part => part.Buckets).Select(bucket => bucket.Id).ShouldBe(buckets.Select(bucket => bucket.Bucket.Id), ignoreOrder: true);
            parts.SelectMany(part => part.Accounts).Concat(split.UnlinkedSpending).Select(account => account.AccountId)
                .ShouldBe(accounts.Select(account => account.AccountId), ignoreOrder: true);

            var counted = accounts.Select(account => account.AccountId).ToHashSet();
            foreach (var part in parts)
            {
                var held = part.Accounts.Select(account => account.AccountId).ToHashSet();
                foreach (var bucket in part.Buckets)
                {
                    bucket.HomeAccountIds.Where(counted.Contains).ShouldBeSubsetOf(held);
                }
            }

            foreach (var group in split.Groups)
            {
                group.Buckets.ShouldNotBeEmpty();
                group.Accounts.ShouldNotBeEmpty();
                Reached(group).ShouldBe(group.Buckets.Count + group.Accounts.Count);
            }

            split.Rest.Buckets.SelectMany(bucket => bucket.HomeAccountIds).Where(counted.Contains).ShouldBeEmpty();
            split.Rest.Accounts.ShouldAllBe(account => account.Purpose == AccountPurpose.Savings);
            split.UnlinkedSpending.ShouldAllBe(account => account.Purpose == AccountPurpose.Spending);
        });

    [Fact]
    public void TheOrderOfTheInput_ChangesNothing() =>
        Specs.Sample(spec =>
        {
            var (buckets, accounts) = Build(spec);
            var (shuffledBuckets, shuffledAccounts) = Build(spec, shuffled: true);

            Describe(ReconciliationParts.Split(Currency.Pln, shuffledBuckets, shuffledAccounts))
                .ShouldBe(Describe(ReconciliationParts.Split(Currency.Pln, buckets, accounts)));
        });

    [Fact]
    public void WithoutAReason_AccountsLessBuckets_IsTheDifferenceAndTheUnbudgetedMoney() =>
        Specs.Sample(spec =>
        {
            var (buckets, accounts) = Build(spec);
            var split = ReconciliationParts.Split(Currency.Pln, buckets, accounts);
            if (split.Reason is not null)
            {
                split.Difference.ShouldBeNull();
                return;
            }

            var held = accounts.Sum(account => account.Balance.ShouldNotBeNull().Amount);
            var budgeted = buckets.Sum(bucket => bucket.Available.Amount);
            (split.Difference.ShouldNotBeNull() + split.Unbudgeted).Amount.ShouldBe(held - budgeted);
            split.Unbudgeted.Amount.ShouldBeGreaterThanOrEqualTo(0m);
        });

    [Fact]
    public void TheGenerators_ReachEveryShape()
    {
        var seen = new HashSet<string>();

        Specs.Sample(
            spec =>
            {
                var (buckets, accounts) = Build(spec);
                var split = ReconciliationParts.Split(Currency.Pln, buckets, accounts);
                var counted = accounts.Select(account => account.AccountId).ToHashSet();
                var shapes = new HashSet<string>();

                Add(shapes, buckets.Any(bucket => bucket.Bucket.HomeAccountIds.Any(id => !counted.Contains(id))), "Dangling");
                Add(shapes, accounts.Any(account => account.Balance is null), "MissingBalance");
                Add(shapes, buckets.Any(bucket => bucket.Bucket.Status == BucketStatus.Archived), "ArchivedBucket");
                Add(shapes, accounts.Any(account => account.Status == AccountStatus.Archived), "ArchivedAccount");
                Add(shapes, split.Groups.Any(group => group.Accounts.Any(account => account.Purpose == AccountPurpose.Spending)), "SpendingInAGroup");
                Add(shapes, split.UnlinkedSpending.Count > 0, "UnlinkedSpending");
                Add(shapes, split.Groups.Count > 1, "SeveralGroups");
                Add(shapes, split.Groups.Any(group => group.Buckets.Count > 1 && group.Accounts.Count > 1), "LargeGroup");
                Add(shapes, split.Reason is null && split.Unbudgeted.Amount > 0m, "UnbudgetedWithoutAReason");
                Add(shapes, split.Reason is null && split.Groups.Count > 0, "DifferenceWithGroups");

                // CsCheck runs samples on several threads.
                lock (seen)
                {
                    seen.UnionWith(shapes);
                }
            },
            iter: 2000);

        seen.ShouldBe(
            [
                "Dangling", "MissingBalance", "ArchivedBucket", "ArchivedAccount", "SpendingInAGroup", "UnlinkedSpending", "SeveralGroups",
                "LargeGroup", "UnbudgetedWithoutAReason", "DifferenceWithGroups",
            ],
            ignoreOrder: true);
    }

    private static void Add(HashSet<string> shapes, bool reached, string name)
    {
        if (reached)
        {
            shapes.Add(name);
        }
    }

    // The nodes of a group reached from its first bucket over the links.
    private static int Reached(ReconciliationPart group)
    {
        var held = group.Accounts.Select(account => account.AccountId).ToHashSet();
        var buckets = new HashSet<Guid> { group.Buckets[0].Id };
        var accounts = new HashSet<Guid>();
        int before;
        do
        {
            before = buckets.Count + accounts.Count;
            accounts.UnionWith(group.Buckets.Where(bucket => buckets.Contains(bucket.Id)).SelectMany(bucket => bucket.HomeAccountIds).Where(held.Contains));
            buckets.UnionWith(group.Buckets.Where(bucket => bucket.HomeAccountIds.Any(accounts.Contains)).Select(bucket => bucket.Id));
        }
        while (buckets.Count + accounts.Count != before);

        return before;
    }

    // Everything the split says, as text. A part's accounts keep the input's order, so they are compared as a set.
    private static string Describe(ReconciliationSplit split)
    {
        static string Ids(IEnumerable<AccountBalanceOnDto> accounts) => string.Join(",", accounts.Select(account => account.AccountId).Order());

        static string Part(ReconciliationPart part) =>
            $"[{string.Join(",", part.Buckets.Select(bucket => bucket.Id))}|{Ids(part.Accounts)}|{part.BucketsAvailable}|{part.Difference}|{part.Unbudgeted}|{part.Reason}]";

        return $"{string.Join("", split.Groups.Select(Part))} rest {Part(split.Rest)} spending {Ids(split.UnlinkedSpending)} " +
            $"totals {split.Difference}|{split.Unbudgeted}|{split.Reason}";
    }

    // The same nodes with the same IDs on every call; shuffled, in another order of buckets and accounts.
    private static (CountedBucket[] Buckets, AccountBalanceOnDto[] Accounts) Build(Spec spec, bool shuffled = false)
    {
        var ids = Enumerable.Range(0, HomeIndexes).Select(index => new Guid(index + 1, 0, 0, new byte[8])).ToArray();

        // An archived account counts only while it holds money, so it always has a balance.
        var accounts = spec.Accounts.Select((account, index) => (
            account.Order,
            Row: Account(
                account.Missing && !account.Archived ? null : account.Units / 100m,
                account.Spending ? AccountPurpose.Spending : AccountPurpose.Savings,
                account.Archived ? AccountStatus.Archived : AccountStatus.Active,
                ids[index])));
        var built = spec.Buckets.Select((bucket, index) =>
        {
            return (bucket.Order, Row: Savings(BucketGuid(index), bucket.Units / 100m, bucket.Homes.Select(home => ids[home]), bucket.Archived));
        }).ToArray();

        return shuffled
            ? ([.. built.OrderBy(bucket => bucket.Order).Select(bucket => bucket.Row)], [.. accounts.OrderBy(account => account.Order).Select(account => account.Row)])
            : ([.. built.Select(bucket => bucket.Row)], [.. accounts.Select(account => account.Row)]);
    }
}
