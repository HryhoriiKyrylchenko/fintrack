using System.Reflection;
using FinTrack.Budget.Application;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Buckets;

/// <summary>
/// The stored format of <see cref="Bucket"/> in <c>budget_buckets</c>, element by element. It is
/// permanent (ARCHITECTURE 2.2). Fields that are optional by design are absent when empty, and a
/// document without them reads (contradiction 6 of the plan: a field added later needs no upcaster).
/// </summary>
public sealed class BucketStorageTests(BudgetFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SavingsBucket_HasThePinnedShape_WithoutProfile()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = Bucket.Create(NewId(), owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value;
        await CommitAsync(owner, bucket);

        (await RawAsync(owner, bucket.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(bucket.Id) },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "version", 1L },
            { "createdAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "updatedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "name", "Cushion" },
            { "currency", "PLN" },
            { "kind", "Savings" },
            { "status", "Active" },
            { "systemRole", "None" },
        });
    }

    [Fact]
    public async Task HomeAccounts_AreWrittenAsAnArrayOfUuids_InAscendingOrder_AfterTheSystemRole()
    {
        var owner = BudgetFixture.NewOwner();
        var low = Guid.Parse("0190a1b2-0000-7000-8000-000000000001");
        var high = Guid.Parse("0190a1b2-0000-7000-8000-000000000002");
        var bucket = Bucket.Create(NewId(), owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value.WithHomeAccounts([high, low]);
        await CommitAsync(owner, bucket);

        var stored = await RawAsync(owner, bucket.Id);

        stored.Names.ShouldBe(["_id", "ownerId", "schemaVersion", "version", "createdAt", "updatedAt", "name", "currency", "kind", "status", "systemRole", "homeAccountIds"]);
        stored["homeAccountIds"].ShouldBe(new BsonArray { Uuid(low), Uuid(high) });
        (await ReadAsync(owner)).ShouldHaveSingleItem().HomeAccountIds.ShouldBe([low, high]);
    }

    [Fact]
    public async Task ClearedHomeAccounts_AreNotWrittenAtAll()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = Bucket.Create(NewId(), owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value.WithHomeAccounts([Guid.CreateVersion7()]);
        await CommitAsync(owner, bucket);
        var stored = (await ReadAsync(owner)).Single();

        await CommitAsync(owner, stored.WithHomeAccounts([]));

        (await RawAsync(owner, bucket.Id)).Contains("homeAccountIds").ShouldBeFalse();
    }

    [Fact]
    public async Task BucketOfAnEarlierStep_WithoutTheElement_ReadsWithAnEmptySet()
    {
        // A document as steps 1a, 1b and 2a wrote it (the pinned shape of the first test above, no homeAccountIds).
        var owner = BudgetFixture.NewOwner();
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(ValidDocument(owner), cancellationToken: Cancellation);

        var bucket = (await ReadAsync(owner)).ShouldHaveSingleItem();

        bucket.HomeAccountIds.ShouldBeEmpty();
        bucket.Name.ShouldBe("Cushion");
    }

    [Fact]
    public async Task HomeAccounts_StoredAsNull_ReadAsAnEmptySet()
    {
        // Like every optional element (MapOptional), an explicit null is the same as no element.
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document["homeAccountIds"] = BsonNull.Value;
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);

        (await ReadAsync(owner)).ShouldHaveSingleItem().HomeAccountIds.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("a string")]
    [InlineData("an array of strings")]
    public async Task HomeAccounts_OfAnotherShape_FailToRead(string shape)
    {
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document["homeAccountIds"] = shape == "a string" ? new BsonString("x") : new BsonArray { "not-a-uuid" };
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));
    }

    [Fact]
    public async Task ATargetMonth_IsWrittenAsYearAndMonth_AfterTheHomeAccounts_AndReadBack()
    {
        var owner = BudgetFixture.NewOwner();
        var account = Guid.Parse("0190a1b2-0000-7000-8000-000000000001");
        var bucket = Bucket.Create(NewId(), owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value
            .WithHomeAccounts([account])
            .WithTargetMonth(new YearMonth(2027, 3));
        await CommitAsync(owner, bucket);

        var stored = await RawAsync(owner, bucket.Id);

        stored.Names.ShouldBe(["_id", "ownerId", "schemaVersion", "version", "createdAt", "updatedAt", "name", "currency", "kind", "status", "systemRole", "homeAccountIds", "targetMonth"]);
        stored["targetMonth"].ShouldBe(new BsonString("2027-03"));
        (await ReadAsync(owner)).ShouldHaveSingleItem().TargetMonth.ShouldBe(new YearMonth(2027, 3));
    }

    [Fact]
    public async Task AClearedGoal_RemovesTheElement()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = Bucket.Create(NewId(), owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value.WithTargetMonth(new YearMonth(2027, 3));
        await CommitAsync(owner, bucket);
        var stored = (await ReadAsync(owner)).Single();

        await CommitAsync(owner, stored.WithTargetMonth(null));

        (await RawAsync(owner, bucket.Id)).Contains("targetMonth").ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABucketWithoutAGoal_ReadsAndIsWrittenBackUnchanged(bool withHomeAccounts)
    {
        // A document as steps 1a, 1b and 2a wrote it, and as step 20 wrote it (homeAccountIds).
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        if (withHomeAccounts)
        {
            document["homeAccountIds"] = new BsonArray { Uuid(Guid.CreateVersion7()) };
        }

        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);
        var bucket = (await ReadAsync(owner)).ShouldHaveSingleItem();
        bucket.TargetMonth.ShouldBeNull();

        await CommitAsync(owner, bucket);

        var expected = (BsonDocument)document.DeepClone();
        expected["version"] = 2L;
        (await RawAsync(owner, bucket.Id)).ShouldBe(expected);
    }

    [Fact]
    public async Task ATargetMonth_StoredAsNull_ReadsAsNoGoal()
    {
        // Like every optional element (MapOptional), an explicit null is the same as no element.
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document["targetMonth"] = BsonNull.Value;
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);

        (await ReadAsync(owner)).ShouldHaveSingleItem().TargetMonth.ShouldBeNull();
    }

    [Theory]
    [InlineData("2027-13")]
    [InlineData("2027-3")]
    [InlineData("2027-03-01")]
    [InlineData(202703)]
    public async Task ATargetMonth_OfAnotherShape_FailsToRead(object value)
    {
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document["targetMonth"] = BsonValue.Create(value);
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<FormatException>(() => ReadAsync(owner));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(99)]
    public async Task APriority_IsWrittenAsAnInt32_AfterTheTargetMonth_AndReadBack(int priority)
    {
        var owner = BudgetFixture.NewOwner();
        var account = Guid.Parse("0190a1b2-0000-7000-8000-000000000001");
        var bucket = Bucket.Create(NewId(), owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value
            .WithHomeAccounts([account])
            .WithTargetMonth(new YearMonth(2027, 3))
            .WithPriority(priority);
        await CommitAsync(owner, bucket);

        var stored = await RawAsync(owner, bucket.Id);

        stored.Names.ShouldBe(["_id", "ownerId", "schemaVersion", "version", "createdAt", "updatedAt", "name", "currency", "kind", "status", "systemRole", "homeAccountIds", "targetMonth", "priority"]);
        stored["priority"].ShouldBe(new BsonInt32(priority));
        (await ReadAsync(owner)).ShouldHaveSingleItem().Priority.ShouldBe(priority);
    }

    [Fact]
    public async Task AClearedPriority_RemovesTheElement()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = Bucket.Create(NewId(), owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value.WithPriority(3);
        await CommitAsync(owner, bucket);
        var stored = (await ReadAsync(owner)).Single();

        await CommitAsync(owner, stored.WithPriority(null));

        (await RawAsync(owner, bucket.Id)).Contains("priority").ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABucketWithoutAPriority_ReadsAndIsWrittenBackUnchanged(bool stage2b)
    {
        // A document as steps 1a, 1b and 2a wrote it, and as steps 20 and 25 wrote it (homeAccountIds, targetMonth).
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        if (stage2b)
        {
            document["homeAccountIds"] = new BsonArray { Uuid(Guid.CreateVersion7()) };
            document["targetMonth"] = "2027-03";
        }

        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);
        var bucket = (await ReadAsync(owner)).ShouldHaveSingleItem();
        bucket.Priority.ShouldBeNull();

        await CommitAsync(owner, bucket);

        var expected = (BsonDocument)document.DeepClone();
        expected["version"] = 2L;
        (await RawAsync(owner, bucket.Id)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("first")]
    [InlineData(1.5)]
    public async Task APriority_OfAnotherShape_FailsToRead(object value)
    {
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document["priority"] = BsonValue.Create(value);
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<FormatException>(() => ReadAsync(owner));
    }

    [Fact]
    public async Task InvestmentBucket_HasItsProfile()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = Bucket.Create(NewId(), owner, "Crypto", Currency.Usd, BucketKind.Investment, InvestmentProfile.Crypto, []).Value;
        await CommitAsync(owner, bucket);

        var stored = await RawAsync(owner, bucket.Id);

        stored["kind"].ShouldBe(new BsonString("Investment"));
        stored["profile"].ShouldBe(new BsonString("Crypto"));
    }

    [Fact]
    public async Task UnallocatedBucket_HasNoNameAndNoProfile()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = Bucket.Unallocated(NewId(), owner, Currency.Eur);
        await CommitAsync(owner, bucket);

        var stored = await RawAsync(owner, bucket.Id);

        stored.Names.ShouldBe(["_id", "ownerId", "schemaVersion", "version", "createdAt", "updatedAt", "currency", "kind", "status", "systemRole"]);
        stored["systemRole"].ShouldBe(new BsonString("Unallocated"));
    }

    [Fact]
    public async Task StoredBuckets_ReadBackEqual()
    {
        var owner = BudgetFixture.NewOwner();
        var savings = Bucket.Create(NewId(), owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value;
        var investment = Bucket.Create(NewId(), owner, "Stocks", Currency.Usd, BucketKind.Investment, InvestmentProfile.RealValueAssets, []).Value;
        var unallocated = Bucket.Unallocated(NewId(), owner, Currency.Pln);
        await CommitAsync(owner, savings, investment, unallocated);

        var read = (await ReadAsync(owner)).ToDictionary(bucket => bucket.Id);

        read[savings.Id].HasDefinition("Cushion", Currency.Pln, BucketKind.Savings, null).ShouldBeTrue();
        read[investment.Id].HasDefinition("Stocks", Currency.Usd, BucketKind.Investment, InvestmentProfile.RealValueAssets).ShouldBeTrue();
        read[unallocated.Id].Name.ShouldBeNull();
        read[unallocated.Id].SystemRole.ShouldBe(BucketSystemRole.Unallocated);
        read.Values.ShouldAllBe(bucket => bucket.Version == 1 && bucket.Status == BucketStatus.Active && bucket.OwnerId == owner);
    }

    [Fact]
    public async Task DocumentWithoutAnOptionalElement_Reads_AsAnEmptyValue()
    {
        // As a document written before the field existed: no "profile", no "name".
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document.Remove("name");
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);

        var bucket = (await ReadAsync(owner)).ShouldHaveSingleItem();

        bucket.Profile.ShouldBeNull();
        bucket.Name.ShouldBeNull();
    }

    [Theory]
    [InlineData("an unknown element", "colour", "blue")]
    [InlineData("an unknown kind", "kind", "Pension")]
    [InlineData("a kind in another case", "kind", "savings")]
    [InlineData("a kind as a number", "kind", 0)]
    [InlineData("an unknown status", "status", "Deleted")]
    [InlineData("an unregistered currency", "currency", "XYZ")]
    public async Task StoredDocument_ThatDoesNotFitTheFormat_FailsToRead(string reason, string element, object value)
    {
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document[element] = BsonValue.Create(value);
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<FormatException>(() => ReadAsync(owner), reason);
    }

    [Theory]
    [InlineData("currency")]
    [InlineData("kind")]
    [InlineData("status")]
    [InlineData("systemRole")]
    public async Task StoredDocument_WithoutARequiredElement_FailsToRead(string element)
    {
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document.Remove(element);
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<BsonSerializationException>(() => ReadAsync(owner));
    }

    [Fact]
    public void Mapping_StoresEveryProperty_ExceptTheComputedId()
    {
        BudgetMongoMapping.Register();
        var mapped = BsonClassMap.LookupClassMap(typeof(Bucket)).AllMemberMaps.Select(member => member.MemberName);

        var properties = typeof(Bucket).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(property => property.Name)
            .Where(name => name != nameof(Bucket.BucketId));

        mapped.ShouldBe(properties, ignoreOrder: true);
    }

    [Fact]
    public async Task SecondUnallocatedOfTheSameCurrency_IsRejectedByTheIndex()
    {
        var owner = BudgetFixture.NewOwner();
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(UnallocatedDocument(owner, "PLN"), cancellationToken: Cancellation);

        var exception = await Should.ThrowAsync<MongoWriteException>(() =>
            fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(UnallocatedDocument(owner, "PLN"), cancellationToken: Cancellation));
        exception.WriteError.Category.ShouldBe(ServerErrorCategory.DuplicateKey);
    }

    [Fact]
    public async Task TheIndex_AllowsOneUnallocatedPerCurrency_AndAnyNumberOfOwnBuckets()
    {
        var owner = BudgetFixture.NewOwner();
        var buckets = fixture.Raw(BudgetCollections.Buckets);

        await buckets.InsertOneAsync(UnallocatedDocument(owner, "PLN"), cancellationToken: Cancellation);
        await buckets.InsertOneAsync(UnallocatedDocument(owner, "EUR"), cancellationToken: Cancellation);
        await buckets.InsertOneAsync(UnallocatedDocument(BudgetFixture.NewOwner(), "PLN"), cancellationToken: Cancellation);
        await buckets.InsertOneAsync(ValidDocument(owner), cancellationToken: Cancellation);
        await buckets.InsertOneAsync(ValidDocument(owner), cancellationToken: Cancellation);

        (await ReadAsync(owner)).Count.ShouldBe(4);
    }

    [Fact]
    public async Task UnallocatedIndex_IsPartialOnTheStoredElements()
    {
        using var cursor = await fixture.Raw(BudgetCollections.Buckets).Indexes.ListAsync(Cancellation);
        var index = (await cursor.ToListAsync(Cancellation)).Single(candidate => candidate["name"] == "unallocated_per_currency_unique");

        index["key"].AsBsonDocument.ShouldBe(new BsonDocument { { "ownerId", 1 }, { "systemRole", 1 }, { "currency", 1 } });
        index["unique"].AsBoolean.ShouldBeTrue();
        index["partialFilterExpression"].AsBsonDocument.ShouldBe(new BsonDocument("systemRole", "Unallocated"));
    }

    private async Task CommitAsync(OwnerId owner, params Bucket[] buckets)
    {
        await using var scope = fixture.ScopeFor(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        var version = await ledger.GetVersionAsync(BudgetLedger.Name, Cancellation);
        (await ledger.CommitAsync(new LedgerCommit(BudgetLedger.Name, version, saves: buckets), Cancellation)).IsSuccess.ShouldBeTrue();
    }

    private async Task<IReadOnlyList<Bucket>> ReadAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return await scope.ServiceProvider.GetRequiredService<IBudgetStore>().GetBucketsAsync(Cancellation);
    }

    private async Task<BsonDocument> RawAsync(OwnerId owner, Guid id) =>
        await fixture.Raw(BudgetCollections.Buckets)
            .Find(new BsonDocument { { "_id", Uuid(id) }, { "ownerId", Uuid(owner.Value) } })
            .SingleAsync(Cancellation);

    private static BucketId NewId() => BucketId.From(Guid.CreateVersion7());

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);

    private static BsonDocument ValidDocument(OwnerId owner) => new()
    {
        { "_id", Uuid(Guid.CreateVersion7()) },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "version", 1L },
        { "createdAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "updatedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "name", "Cushion" },
        { "currency", "PLN" },
        { "kind", "Savings" },
        { "status", "Active" },
        { "systemRole", "None" },
    };

    private static BsonDocument UnallocatedDocument(OwnerId owner, string currency)
    {
        var document = ValidDocument(owner);
        document.Remove("name");
        document["currency"] = currency;
        document["systemRole"] = "Unallocated";
        return document;
    }
}
