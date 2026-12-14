using FinTrack.Budget.Application;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// The stored format of <c>LimitChanged</c> (ARCHITECTURE 2.2, 4.2, plan 1b B12), element by element: the bucket, and the limit only
/// when the change sets one (absent: the limit is removed); a group ID when it was written with a deposit; strict reading.
/// </summary>
public sealed class LimitStorageTests(BudgetFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LimitChanged_HasThePinnedShape_WithALimit()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = BucketId.From(Guid.CreateVersion7());
        var changed = LimitChanged.Create(NewId(), owner, bucket, Money.From(5000m, Currency.Pln), Day, Day, new EntryInfo("House", ["goal"], EntrySource.Manual), FakeClock.DefaultStart).Value;
        await AppendAsync(owner, changed);

        (await RawAsync(changed.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(changed.Id) },
            { "type", "LimitChanged" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "note", "House" },
            { "tags", new BsonArray { "goal" } },
            { "source", "Manual" },
            { "bucketId", Uuid(bucket.Value) },
            { "limit", new BsonDocument { { "amount", new BsonDecimal128(5000.00m) }, { "currency", "PLN" } } },
        });
        (await ReadAsync(owner)).OfType<LimitChanged>().ShouldHaveSingleItem().HasSameContent(changed).ShouldBeTrue();
    }

    [Fact]
    public async Task LimitChanged_WithoutALimit_HasNoLimitElement_AndReadsBackAsARemoval()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = BucketId.From(Guid.CreateVersion7());
        var group = Guid.CreateVersion7();
        var removed = LimitChanged.Create(NewId(), owner, bucket, null, Day, Day, new EntryInfo(null, [], EntrySource.Manual, group), FakeClock.DefaultStart).Value;
        await AppendAsync(owner, removed);

        (await RawAsync(removed.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(removed.Id) },
            { "type", "LimitChanged" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "tags", new BsonArray() },
            { "groupId", Uuid(group) },
            { "source", "Manual" },
            { "bucketId", Uuid(bucket.Value) },
        });
        var read = (await ReadAsync(owner)).OfType<LimitChanged>().ShouldHaveSingleItem();
        read.Limit.ShouldBeNull();
        read.HasSameContent(removed).ShouldBeTrue();
    }

    [Fact]
    public async Task StoredLimitChanged_WrittenByHand_IsRead()
    {
        var owner = BudgetFixture.NewOwner();
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(LimitDocument(owner), cancellationToken: Cancellation);

        (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<LimitChanged>().Limit.ShouldBe(Money.From(10m, Currency.Pln));
    }

    [Theory]
    [InlineData("bucketId")]
    [InlineData("occurredOn")]
    [InlineData("tags")]
    public async Task StoredLimitChanged_WithoutARequiredElement_FailsToRead(string element)
    {
        var owner = BudgetFixture.NewOwner();
        var document = LimitDocument(owner);
        document.Remove(element);
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));
    }

    [Fact]
    public async Task StoredLimitChanged_WithAnUnknownElement_OrALimitWithoutItsCurrency_FailsToRead()
    {
        var owner = BudgetFixture.NewOwner();
        var extra = LimitDocument(owner);
        extra.Add("amount", new BsonDocument { { "amount", new BsonDecimal128(10.00m) }, { "currency", "PLN" } });
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(extra, cancellationToken: Cancellation);
        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));

        var other = BudgetFixture.NewOwner();
        var partial = LimitDocument(other);
        partial["limit"] = new BsonDocument { { "amount", new BsonDecimal128(10.00m) } };
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(partial, cancellationToken: Cancellation);
        await Should.ThrowAsync<Exception>(() => ReadAsync(other));
    }

    private static JournalEntryId NewId() => JournalEntryId.From(Guid.CreateVersion7());

    private async Task AppendAsync(OwnerId owner, params JournalEntry[] entries)
    {
        await using var scope = fixture.ScopeFor(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        var version = await ledger.GetVersionAsync(BudgetLedger.Name, Cancellation);
        (await ledger.CommitAsync(new LedgerCommit(BudgetLedger.Name, version, appends: entries), Cancellation)).IsSuccess.ShouldBeTrue();
    }

    private async Task<IReadOnlyList<JournalEntry>> ReadAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return await scope.ServiceProvider.GetRequiredService<IBudgetStore>().GetJournalAsync(Cancellation);
    }

    private async Task<BsonDocument> RawAsync(Guid id) =>
        await fixture.Raw(BudgetCollections.Journal).Find(new BsonDocument("_id", Uuid(id))).SingleAsync(Cancellation);

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);

    private static BsonDocument LimitDocument(OwnerId owner) => new()
    {
        { "_id", Uuid(Guid.CreateVersion7()) },
        { "type", "LimitChanged" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", "2026-01-15" },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "bucketId", Uuid(Guid.CreateVersion7()) },
        { "limit", new BsonDocument { { "amount", new BsonDecimal128(10.00m) }, { "currency", "PLN" } } },
    };
}
