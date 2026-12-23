using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Application.Reconciliation;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>Buckets and accounts as <see cref="ReconciliationParts"/> takes them, in PLN. A lower number is an older bucket (UUIDv7).</summary>
internal static class ReconciliationPartsFixtures
{
    public static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    public static Guid BucketGuid(int number) => Guid.Parse($"00000000-0000-7000-8000-{number:D12}");

    public static AccountBalanceOnDto Account(
        decimal? balance,
        AccountPurpose purpose = AccountPurpose.Savings,
        AccountStatus status = AccountStatus.Active,
        Guid? id = null) =>
        new(
            id ?? Guid.CreateVersion7(),
            "Account",
            Currency.Pln,
            AccountKind.Bank,
            status,
            balance is { } amount ? Pln(amount) : null,
            balance is null ? null : new DateOnly(2026, 1, 10),
            purpose);

    public static CountedBucket Savings(Guid id, decimal available, IEnumerable<Guid> homes, bool archived = false)
    {
        var bucket = Bucket.Create(BucketId.From(id), FakeOwnerContext.Owner, "Bucket", Currency.Pln, BucketKind.Savings, null, [])
            .Value.WithHomeAccounts(homes);
        if (archived)
        {
            var nothing = Money.Zero(Currency.Pln);
            var empty = new BucketBalance(bucket.BucketId, bucket.Kind, nothing, nothing, nothing, nothing, nothing, HasOpeningBalance: false, FirstNegativeOn: null);
            bucket = bucket.Archive(empty, lendsToAnOpenLoan: false, hasActivePlan: false).Value;
        }

        return new CountedBucket(bucket, Pln(available));
    }

    public static CountedBucket Unallocated(Guid id, decimal available, IEnumerable<Guid> homes) =>
        new(Bucket.Unallocated(BucketId.From(id), FakeOwnerContext.Owner, Currency.Pln).WithHomeAccounts(homes), Pln(available));
}
