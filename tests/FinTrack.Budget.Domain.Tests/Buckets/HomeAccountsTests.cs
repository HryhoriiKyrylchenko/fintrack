using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;

namespace FinTrack.Budget.Domain.Tests.Buckets;

/// <summary>The home accounts of a bucket (plan 2 step 20, C24): who may have them, and the set as a document field.</summary>
public class HomeAccountsTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));
    private static readonly Guid Low = Guid.Parse("0190a1b2-0000-7000-8000-000000000001");
    private static readonly Guid High = Guid.Parse("0190a1b2-0000-7000-8000-000000000002");

    [Fact]
    public void ANewBucket_HasNoHomeAccounts()
    {
        Bucket.Create(NewId(), Owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value.HomeAccountIds.ShouldBeEmpty();
        Bucket.Unallocated(NewId(), Owner, Currency.Pln).HomeAccountIds.ShouldBeEmpty();
    }

    [Fact]
    public void ASavingsBucket_AndUnallocated_MayHaveHomeAccounts()
    {
        Bucket.Create(NewId(), Owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value.EnsureCanHaveHomeAccounts().IsSuccess.ShouldBeTrue();
        Bucket.Unallocated(NewId(), Owner, Currency.Pln).EnsureCanHaveHomeAccounts().IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void AnInvestmentBucket_MayNot()
    {
        var bucket = Bucket.Create(NewId(), Owner, "Crypto", Currency.Usd, BucketKind.Investment, InvestmentProfile.Crypto, []).Value;

        bucket.EnsureCanHaveHomeAccounts().ShouldFailWith(BudgetErrorCodes.BucketHomeAccountsNotAllowed, ErrorKind.BusinessRule);
    }

    [Fact]
    public void AnArchivedBucket_IsRefusedAsArchived_BeforeItsKind()
    {
        var archived = StoredBuckets.Restore(NewId(), Owner, "Crypto", Currency.Usd, BucketKind.Investment, InvestmentProfile.Crypto, BucketStatus.Archived, BucketSystemRole.None);

        archived.EnsureCanHaveHomeAccounts().ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
    }

    [Fact]
    public void TheSet_IsKeptInAscendingOrder_WithoutRepeats_AndKeepsIdentityAndVersion()
    {
        var bucket = StoredBuckets.Restore(NewId(), Owner, "Cushion", Currency.Pln, BucketKind.Savings, null, BucketStatus.Active, BucketSystemRole.None, version: 4);

        var changed = bucket.WithHomeAccounts([High, Low, High]);

        changed.HomeAccountIds.ShouldBe([Low, High]);
        changed.Id.ShouldBe(bucket.Id);
        changed.Version.ShouldBe(4);
        changed.Name.ShouldBe("Cushion");
        bucket.HomeAccountIds.ShouldBeEmpty();
    }

    [Fact]
    public void TheSameSet_ReturnsTheSameObject_AndAnEmptyOneClears()
    {
        var bucket = StoredBuckets.Restore(NewId(), Owner, "Cushion", Currency.Pln, BucketKind.Savings, null, BucketStatus.Active, BucketSystemRole.None, homeAccountIds: [Low, High]);

        bucket.WithHomeAccounts([High, Low]).ShouldBeSameAs(bucket);
        bucket.WithHomeAccounts([]).HomeAccountIds.ShouldBeEmpty();
    }

    [Fact]
    public void TheOtherChanges_KeepTheHomeAccounts()
    {
        var bucket = StoredBuckets.Restore(NewId(), Owner, "Cushion", Currency.Pln, BucketKind.Savings, null, BucketStatus.Active, BucketSystemRole.None, homeAccountIds: [Low]);

        bucket.Rename("Safety net", [bucket]).Value.HomeAccountIds.ShouldBe([Low]);
    }

    private static BucketId NewId() => BucketId.From(Guid.CreateVersion7());
}
