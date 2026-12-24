using System.Globalization;
using System.Reflection;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;

namespace FinTrack.Budget.Domain.Tests.Buckets;

/// <summary>A bucket's priority (plan 2 step 27, C14): an optional document field, 1 to 99, that shapes only a proposal.</summary>
public class PriorityTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));
    private static readonly Guid Account = Guid.Parse("0190a1b2-0000-7000-8000-000000000001");
    private static readonly YearMonth Target = new(2026, 3);

    [Fact]
    public void ANewBucket_HasNoPriority()
    {
        Bucket.Create(NewId(), Owner, "Car", Currency.Pln, BucketKind.Savings, null, []).Value.Priority.ShouldBeNull();
        Bucket.Unallocated(NewId(), Owner, Currency.Pln).Priority.ShouldBeNull();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(99)]
    public void ThePriority_IsSetAndCleared_KeepingEveryOtherField(int priority)
    {
        var bucket = Stored(priority: null);

        var set = bucket.WithPriority(priority);

        set.Priority.ShouldBe(priority);
        OtherFields(set).ShouldBe(OtherFields(bucket));
        var cleared = set.WithPriority(null);
        cleared.Priority.ShouldBeNull();
        OtherFields(cleared).ShouldBe(OtherFields(bucket));
        bucket.Priority.ShouldBeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(-1)]
    public void APriorityOutOfBounds_IsABug(int priority) =>
        Should.Throw<ArgumentOutOfRangeException>(() => Stored(priority: null).WithPriority(priority));

    [Fact]
    public void TheSamePriority_ReturnsTheSameObject()
    {
        var without = Stored(priority: null);
        var with = Stored(priority: 5);

        without.WithPriority(null).ShouldBeSameAs(without);
        with.WithPriority(5).ShouldBeSameAs(with);
    }

    [Fact]
    public void EveryOtherChange_KeepsThePriority()
    {
        var bucket = Stored(priority: 7);
        var archived = Stored(priority: 7, status: BucketStatus.Archived);

        bucket.Rename("New car", [bucket]).Value.Priority.ShouldBe(7);
        bucket.Archive(BucketBalance.Empty(bucket), lendsToAnOpenLoan: false, hasActivePlan: false).Value.Priority.ShouldBe(7);
        archived.Unarchive([archived]).Value.Priority.ShouldBe(7);
        bucket.WithHomeAccounts([]).Priority.ShouldBe(7);
        bucket.WithTargetMonth(null).Priority.ShouldBe(7);
    }

    [Fact]
    public void AnArchivedBucket_IsRefused()
    {
        Stored(priority: null).EnsureCanSetPriority().IsSuccess.ShouldBeTrue();
        Stored(priority: 1, status: BucketStatus.Archived).EnsureCanSetPriority().ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
    }

    [Fact]
    public void UnallocatedAndAnInvestmentBucket_MayHaveOne()
    {
        var investment = StoredBuckets.Restore(NewId(), Owner, "Crypto", Currency.Usd, BucketKind.Investment, InvestmentProfile.Crypto,
            BucketStatus.Active, BucketSystemRole.None, version: 2, homeAccountIds: []);
        var unallocated = StoredBuckets.Restore(NewId(), Owner, null, Currency.Pln, BucketKind.Savings, null,
            BucketStatus.Active, BucketSystemRole.Unallocated, version: 3, homeAccountIds: [Account]);

        foreach (var bucket in new[] { investment, unallocated })
        {
            bucket.EnsureCanSetPriority().IsSuccess.ShouldBeTrue();
            var set = bucket.WithPriority(3);
            set.Priority.ShouldBe(3);
            OtherFields(set).ShouldBe(OtherFields(bucket));
        }
    }

    private static Bucket Stored(int? priority, BucketStatus status = BucketStatus.Active) =>
        StoredBuckets.Restore(NewId(), Owner, "Car", Currency.Pln, BucketKind.Savings, null, status, BucketSystemRole.None, version: 4,
            homeAccountIds: [Account], targetMonth: Target, priority: priority);

    // Every public property but the priority, by reflection, so a field added later is compared too.
    private static List<string> OtherFields(Bucket bucket) =>
        [.. typeof(Bucket).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.Name != nameof(Bucket.Priority))
            .Select(property => $"{property.Name}={Text(property.GetValue(bucket))}")];

    private static string Text(object? value) => value switch
    {
        IEnumerable<Guid> ids => string.Join(',', ids),
        DateTimeOffset instant => instant.ToString("O", CultureInfo.InvariantCulture),
        _ => value?.ToString() ?? "null",
    };

    private static BucketId NewId() => BucketId.From(Guid.CreateVersion7());
}
