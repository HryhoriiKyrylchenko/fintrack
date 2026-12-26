using FinTrack.Shared.Infrastructure.Fx;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Tests.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Shared.Infrastructure.IntegrationTests.Mongo;

/// <summary>
/// Reference data shared by all owners (plan 1a D8): only in <c>ref_</c> collections, only through
/// <see cref="ReferenceCollection{TDocument}"/>, and never owner data.
/// </summary>
public sealed class ReferenceCollectionTests(MongoDatabaseFixture fixture)
{
    private static readonly DateOnly Friday = new(2026, 1, 16);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void AReferenceCollection_NeedsTheRefPrefix() =>
        Should.Throw<ArgumentException>(() => new ReferenceCollection<FxRateSet>(fixture.Database, "fx_rates"));

    [Fact]
    public void OwnerDocuments_CannotBeReferenceData() =>
        Should.Throw<InvalidOperationException>(() => new ReferenceCollection<OwnedReference>(fixture.Database, "ref_owned"));

    [Fact]
    public void OwnerData_CannotBeStoredInARefCollection() =>
        Should.Throw<ArgumentException>(() => new AppendOnlyCollection<TestOwnerEntry>(fixture.Database, "ref_entries", new FixedOwner()));

    [Fact]
    public async Task Upsert_InsertsOnce_ThenReplacesTheFields_KeepingTheId()
    {
        var (rates, raw) = await NewRatesAsync();
        var first = Set(Friday, 4.2m, FakeClock.DefaultStart);
        var again = Set(Friday, 4.3m, FakeClock.DefaultStart.AddDays(1));

        await rates.UpsertAsync(KeyOf(first), first, Cancellation);
        await rates.UpsertAsync(KeyOf(again), again, Cancellation);

        var stored = (await raw.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Cancellation)).ShouldHaveSingleItem();
        stored["_id"].AsGuid.ShouldBe(first.Id);
        stored["rates"]["PLN"].ShouldBe(new BsonDecimal128(4.3m));
        stored["fetchedAt"].ToUniversalTime().ShouldBe(again.FetchedAt.UtcDateTime);
    }

    [Fact]
    public async Task StoredShape_IsExplicit()
    {
        var (rates, raw) = await NewRatesAsync();
        var set = Set(Friday, 4.2345m, FakeClock.DefaultStart);

        await rates.UpsertAsync(KeyOf(set), set, Cancellation);

        // An upsert stores the filter's fields first, then the rest; the order has no meaning, so compare by name.
        var stored = (await raw.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Cancellation)).ShouldHaveSingleItem();
        ByName(stored).ShouldBe(ByName(new BsonDocument
        {
            { "_id", new BsonBinaryData(set.Id, GuidRepresentation.Standard) },
            { "schemaVersion", 1 },
            { "base", "EUR" },
            { "date", "2026-01-16" },
            { "rates", new BsonDocument { { "PLN", new BsonDecimal128(4.2345m) }, { "USD", new BsonDecimal128(1.1m) } } },
            { "fetchedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        }));
        (await rates.FindFirstAsync(new BsonDocument("base", "EUR"), new BsonDocument("date", -1), Cancellation)).ShouldBeEquivalentTo(set);
    }

    [Fact]
    public async Task Reading_RejectsARateThatIsNotDecimal128()
    {
        var (rates, raw) = await NewRatesAsync();
        var set = Set(Friday, 4.2m, FakeClock.DefaultStart);
        await rates.UpsertAsync(KeyOf(set), set, Cancellation);
        await raw.UpdateOneAsync(FilterDefinition<BsonDocument>.Empty, new BsonDocument("$set", new BsonDocument("rates.PLN", 4.2)), cancellationToken: Cancellation);

        await Should.ThrowAsync<FormatException>(() => rates.FindFirstAsync(new BsonDocument("base", "EUR"), new BsonDocument("date", -1), Cancellation));
    }

    [Fact]
    public async Task TheIndex_AllowsOneSetPerBaseAndDate()
    {
        var (_, raw) = await NewRatesAsync();
        var document = new BsonDocument { { "_id", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) }, { "base", "EUR" }, { "date", "2026-01-16" } };
        await raw.InsertOneAsync(document, cancellationToken: Cancellation);

        var duplicate = await Should.ThrowAsync<MongoWriteException>(() => raw.InsertOneAsync(
            new BsonDocument { { "_id", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) }, { "base", "EUR" }, { "date", "2026-01-16" } }, cancellationToken: Cancellation));

        duplicate.WriteError.Category.ShouldBe(ServerErrorCategory.DuplicateKey);
        (await raw.Indexes.List(Cancellation).ToListAsync(Cancellation)).ShouldContain(index => index["name"] == "base_date_unique" && index["unique"] == true);
    }

    [Fact]
    public async Task FindMany_ReturnsEveryMatch_InTheGivenOrder()
    {
        var (rates, _) = await NewRatesAsync();
        foreach (var day in new[] { 16, 12, 14, 13 })
        {
            var set = Set(new DateOnly(2026, 1, day), 4.2m, FakeClock.DefaultStart);
            await rates.UpsertAsync(KeyOf(set), set, Cancellation);
        }

        var found = await rates.FindManyAsync(
            new BsonDocument { { "base", "EUR" }, { "date", new BsonDocument { { "$gte", "2026-01-13" }, { "$lte", "2026-01-16" } } } },
            new BsonDocument("date", -1),
            Cancellation);

        found.Select(set => set.Date.Day).ShouldBe([16, 14, 13]);
        (await rates.FindManyAsync(new BsonDocument("base", "USD"), new BsonDocument("date", 1), Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task InsertMissing_StoresNewKeys_AndLeavesStoredOnesExactlyAsTheyAre()
    {
        var (rates, raw) = await NewRatesAsync();
        var stored = Set(Friday, 4.2m, FakeClock.DefaultStart);
        await rates.UpsertAsync(KeyOf(stored), stored, Cancellation);
        var before = (await raw.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Cancellation)).Single();
        var later = FakeClock.DefaultStart.AddDays(3);

        await rates.InsertMissingAsync([Set(Friday, 9.9m, later), Set(Friday.AddDays(3), 4.3m, later)], set => KeyOf(set), Cancellation);

        var after = await raw.Find(FilterDefinition<BsonDocument>.Empty).Sort(new BsonDocument("date", 1)).ToListAsync(Cancellation);
        after.Count.ShouldBe(2);
        after[0].ShouldBe(before);
        after[1]["rates"]["PLN"].ShouldBe(new BsonDecimal128(4.3m));
        after[1]["fetchedAt"].ToUniversalTime().ShouldBe(later.UtcDateTime);
    }

    [Fact]
    public async Task InsertMissing_StoresTheSameShape_AsAnUpsert()
    {
        var (rates, raw) = await NewRatesAsync();
        var set = Set(Friday, 4.2345m, FakeClock.DefaultStart);

        await rates.InsertMissingAsync([set], document => KeyOf(document), Cancellation);

        var stored = (await raw.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Cancellation)).ShouldHaveSingleItem();
        ByName(stored).ShouldBe(ByName(new BsonDocument
        {
            { "_id", new BsonBinaryData(set.Id, GuidRepresentation.Standard) },
            { "schemaVersion", 1 },
            { "base", "EUR" },
            { "date", "2026-01-16" },
            { "rates", new BsonDocument { { "PLN", new BsonDecimal128(4.2345m) }, { "USD", new BsonDecimal128(1.1m) } } },
            { "fetchedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        }));
    }

    [Fact]
    public async Task InsertMissing_OfNothing_WritesNothing()
    {
        var (rates, raw) = await NewRatesAsync();

        await rates.InsertMissingAsync([], set => KeyOf(set), Cancellation);

        (await raw.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: Cancellation)).ShouldBe(0);
    }

    [Fact]
    public async Task InsertMissing_FromConcurrentWriters_StoresEachKeyOnce_WithoutAFailure()
    {
        var (rates, raw) = await NewRatesAsync();
        var days = Enumerable.Range(0, 30).Select(day => new DateOnly(2025, 12, 1).AddDays(day)).ToList();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(writer =>
            rates.InsertMissingAsync([.. days.Select(day => Set(day, 4m + writer, FakeClock.DefaultStart))], set => KeyOf(set), Cancellation)));

        var stored = await raw.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Cancellation);
        stored.Select(document => document["date"].AsString).ShouldBe(days.Select(day => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), ignoreOrder: true);
    }

    [Fact]
    public async Task InsertMissing_ReturnsTheDocumentsWhoseKeyWasAlreadyStored()
    {
        var (rates, _) = await NewRatesAsync();
        var stored = Set(Friday, 4.2m, FakeClock.DefaultStart);
        await rates.UpsertAsync(KeyOf(stored), stored, Cancellation);
        var again = Set(Friday, 4.3m, FakeClock.DefaultStart);

        var alreadyStored = await rates.InsertMissingAsync([Set(Friday.AddDays(-1), 4.1m, FakeClock.DefaultStart), again, Set(Friday.AddDays(3), 4.4m, FakeClock.DefaultStart)], set => KeyOf(set), Cancellation);

        alreadyStored.ShouldHaveSingleItem().ShouldBeSameAs(again);
    }

    [Fact]
    public async Task ASetWithCurrenciesNotPublished_HasItsExplicitShape_AndReadsBack()
    {
        var (rates, raw) = await NewRatesAsync();
        var set = Sparse(Friday, [("PLN", 4.2345m)], ["CNY", "USD"]);

        await rates.InsertMissingAsync([set], document => KeyOf(document), Cancellation);

        ByName(await SingleAsync(raw)).ShouldBe(ByName(new BsonDocument
        {
            { "_id", new BsonBinaryData(set.Id, GuidRepresentation.Standard) },
            { "schemaVersion", 1 },
            { "base", "EUR" },
            { "date", "2026-01-16" },
            { "rates", new BsonDocument("PLN", new BsonDecimal128(4.2345m)) },
            { "fetchedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "notPublished", new BsonArray { "CNY", "USD" } },
        }));
        (await ReadAsync(rates)).NotPublished.ShouldBe(["CNY", "USD"]);
    }

    [Fact]
    public async Task ASetStoredBeforeNotPublishedExisted_ReadsUnchanged_AndSaysNothingWasLeftOut()
    {
        var (rates, raw) = await NewRatesAsync();
        var id = Guid.CreateVersion7();
        var old = new BsonDocument
        {
            { "_id", new BsonBinaryData(id, GuidRepresentation.Standard) },
            { "schemaVersion", 1 },
            { "base", "EUR" },
            { "date", "2026-01-16" },
            { "rates", new BsonDocument { { "PLN", new BsonDecimal128(4.2345m) }, { "USD", new BsonDecimal128(1.1m) } } },
            { "fetchedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        };
        await raw.InsertOneAsync(old, cancellationToken: Cancellation);

        var set = await ReadAsync(rates);

        set.Id.ShouldBe(id);
        set.Date.ShouldBe(Friday);
        set.Rates.ShouldBe(new Dictionary<string, decimal> { ["PLN"] = 4.2345m, ["USD"] = 1.1m }, ignoreOrder: true);
        set.FetchedAt.ShouldBe(FakeClock.DefaultStart);
        set.NotPublished.ShouldBeEmpty();
        (await SingleAsync(raw)).ShouldBe(old);
    }

    [Fact]
    public async Task Upsert_RemovesAStoredOptionalField_TheNewDocumentDoesNotHave()
    {
        var (rates, raw) = await NewRatesAsync();
        var first = Sparse(Friday, [("PLN", 4.2m)], ["USD"]);
        await rates.UpsertAsync(KeyOf(first), first, Cancellation);

        var again = Set(Friday, 4.3m, FakeClock.DefaultStart);
        await rates.UpsertAsync(KeyOf(again), again, Cancellation);

        var stored = await SingleAsync(raw);
        stored["_id"].AsGuid.ShouldBe(first.Id);
        stored.Contains("notPublished").ShouldBeFalse();
    }

    // Stored rates, stored codes not published, fetched rates, fetched codes not published ("CODE=rate" or "CODE", by space).
    [Theory]
    [InlineData("PLN=4.1 USD=1.1", "", "CZK=25 PLN=9 USD=9", "", "CZK=25 PLN=4.1 USD=1.1", "")] // a stored rate wins
    [InlineData("PLN=4.1", "", "PLN=4.1", "USD CNY", "PLN=4.1", "CNY USD")] // asked now, not published
    [InlineData("PLN=4.1", "CNY USD", "PLN=4.1 USD=1.1", "CNY", "PLN=4.1 USD=1.1", "CNY")] // published later
    [InlineData("PLN=4.1", "USD", "PLN=4.1 USD=1.1", "", "PLN=4.1 USD=1.1", "")] // nothing left: the element is absent
    [InlineData("PLN=4.1 USD=1.1", "", "PLN=4.1", "USD", "PLN=4.1 USD=1.1", "")] // left out now, but stored: the rate stays
    [InlineData("PLN=4.1", "CNY", "CZK=25", "USD", "CZK=25 PLN=4.1", "CNY USD")] // both sides add
    public async Task FillMissing_AddsOnlyWhatIsMissing_AsTheInMemoryRuleDoes(string storedRates, string storedAbsent, string fetchedRates, string fetchedAbsent, string expectedRates, string expectedAbsent)
    {
        var (rates, raw) = await NewRatesAsync();
        var stored = Sparse(Friday, Rates(storedRates), Codes(storedAbsent));
        var fetched = Sparse(Friday, Rates(fetchedRates), Codes(fetchedAbsent)) with { FetchedAt = FakeClock.DefaultStart.AddDays(3) };
        await rates.UpsertAsync(KeyOf(stored), stored, Cancellation);

        await FillAsync(rates, fetched);
        await FillAsync(rates, fetched);

        var document = await SingleAsync(raw);
        document["_id"].AsGuid.ShouldBe(stored.Id);
        document["fetchedAt"].ToUniversalTime().ShouldBe(stored.FetchedAt.UtcDateTime);
        document.Contains("notPublished").ShouldBe(expectedAbsent.Length > 0);
        var read = await ReadAsync(rates);
        foreach (var set in new[] { read, stored.FilledWith(fetched) })
        {
            set.Id.ShouldBe(stored.Id);
            set.FetchedAt.ShouldBe(stored.FetchedAt);
            set.Rates.ShouldBe(Rates(expectedRates).ToDictionary(pair => pair.Code, pair => pair.Rate), ignoreOrder: true);
            set.NotPublished.ShouldBe(Codes(expectedAbsent));
        }
    }

    [Fact]
    public async Task FillMissing_OfAKeyThatIsNotStored_InsertsNothing()
    {
        var (rates, raw) = await NewRatesAsync();

        await FillAsync(rates, Set(Friday, 4.2m, FakeClock.DefaultStart));
        await rates.FillMissingAsync([], set => KeyOf(set), "rates", "notPublished", Cancellation);

        (await raw.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: Cancellation)).ShouldBe(0);
    }

    [Fact]
    public async Task Writes_TakeADocumentsTextLiterally_NeverAsAnExpression()
    {
        // Text that would be a field path or a variable inside an aggregation pipeline.
        var (rates, _) = await NewRatesAsync();
        var stored = Sparse(Friday, [("PLN", 4.2m)], ["$date"]);

        await rates.UpsertAsync(KeyOf(stored), stored, Cancellation);
        await FillAsync(rates, Sparse(Friday, [("PLN", 4.2m)], ["$$ROOT", "$base"]));

        (await ReadAsync(rates)).NotPublished.ShouldBe(["$$ROOT", "$base", "$date"]);
    }

    [Fact]
    public async Task FillMissing_FromConcurrentWriters_LosesNothing_AndKeepsTheStoredRates()
    {
        var (rates, _) = await NewRatesAsync();
        var days = Enumerable.Range(0, 20).Select(day => new DateOnly(2025, 12, 1).AddDays(day)).ToList();
        await rates.InsertMissingAsync([.. days.Select(day => Sparse(day, [("PLN", 4.2m)], []))], set => KeyOf(set), Cancellation);

        // Each writer brings its own currency and another PLN rate, and says the next writer's currency is not published.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(writer => rates.FillMissingAsync(
            [.. days.Select(day => Sparse(day, [("PLN", 5m + writer), ($"CU{writer}", 1m + writer)], [$"CU{writer + 1}"]))],
            set => KeyOf(set), "rates", "notPublished", Cancellation)));

        var expected = Enumerable.Range(0, 8).ToDictionary(writer => $"CU{writer}", writer => 1m + writer);
        expected["PLN"] = 4.2m;
        var sets = await rates.FindManyAsync(new BsonDocument("base", "EUR"), new BsonDocument("date", 1), Cancellation);
        sets.Count.ShouldBe(days.Count);
        sets.ShouldAllBe(set => set.Rates.OrderBy(pair => pair.Key).SequenceEqual(expected.OrderBy(pair => pair.Key)));
        sets.ShouldAllBe(set => set.NotPublished.SequenceEqual(new[] { "CU8" }));
    }

    [Fact]
    public async Task Set_ChangesOnlyTheGivenFields_OfTheMatchingDocument()
    {
        var (rates, raw) = await NewRatesAsync();
        var friday = Set(Friday, 4.2m, FakeClock.DefaultStart);
        var thursday = Set(Friday.AddDays(-1), 4.1m, FakeClock.DefaultStart);
        await rates.UpsertAsync(KeyOf(friday), friday, Cancellation);
        await rates.UpsertAsync(KeyOf(thursday), thursday, Cancellation);
        var before = await raw.Find(FilterDefinition<BsonDocument>.Empty).Sort(new BsonDocument("date", 1)).ToListAsync(Cancellation);
        var later = FakeClock.DefaultStart.AddDays(1);

        await rates.SetAsync(KeyOf(friday), new BsonDocument("fetchedAt", new BsonDateTime(later.UtcDateTime)), Cancellation);

        var after = await raw.Find(FilterDefinition<BsonDocument>.Empty).Sort(new BsonDocument("date", 1)).ToListAsync(Cancellation);
        after[0].ShouldBe(before[0]);
        var expected = before[1].DeepClone().AsBsonDocument;
        expected["fetchedAt"] = new BsonDateTime(later.UtcDateTime);
        after[1].ShouldBe(expected);
    }

    [Fact]
    public async Task Set_OfAKeyThatIsNotStored_InsertsNothing()
    {
        var (rates, raw) = await NewRatesAsync();

        await rates.SetAsync(KeyOf(Set(Friday, 4.2m, FakeClock.DefaultStart)), new BsonDocument("fetchedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime)), Cancellation);

        (await raw.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: Cancellation)).ShouldBe(0);
    }

    [Fact]
    public async Task Set_NeverChangesTheId()
    {
        var (rates, _) = await NewRatesAsync();

        await Should.ThrowAsync<ArgumentException>(() => rates.SetAsync(new BsonDocument("base", "EUR"), new BsonDocument("_id", Guid.CreateVersion7().ToString()), Cancellation));
    }

    [Fact]
    public async Task ARange_IsStoredAndReadInItsExplicitShape()
    {
        var name = $"ref_it_{Guid.NewGuid():N}";
        await FxRateRangeIndexInitializer.CreateIndexAsync(fixture.Database, name, Cancellation);
        var ranges = new ReferenceCollection<FxRateRange>(fixture.Database, name);
        var raw = fixture.Database.GetCollection<BsonDocument>(name);
        var range = new FxRateRange(Guid.CreateVersion7(FakeClock.DefaultStart), FxRateRange.CurrentSchemaVersion, Currency.Eur, new DateOnly(2025, 11, 28), new DateOnly(2026, 1, 14), FakeClock.DefaultStart);

        await ranges.InsertAsync(range, Cancellation);

        (await raw.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Cancellation)).ShouldHaveSingleItem().ShouldBe(new BsonDocument
        {
            { "_id", new BsonBinaryData(range.Id, GuidRepresentation.Standard) },
            { "schemaVersion", 1 },
            { "base", "EUR" },
            { "from", "2025-11-28" },
            { "to", "2026-01-14" },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        });
        (await ranges.FindManyAsync(new BsonDocument("base", "EUR"), new BsonDocument("from", 1), Cancellation)).ShouldHaveSingleItem().ShouldBe(range);
        (await raw.Indexes.List(Cancellation).ToListAsync(Cancellation)).ShouldContain(index => index["name"] == "base_from" && index["key"] == new BsonDocument { { "base", 1 }, { "from", 1 } });
    }

    [Fact]
    public void ARange_EndingBeforeItStarts_IsRefused()
    {
        Should.Throw<ArgumentException>(() => new FxRateRange(Guid.CreateVersion7(), FxRateRange.CurrentSchemaVersion, Currency.Eur, new DateOnly(2026, 1, 14), new DateOnly(2026, 1, 13), FakeClock.DefaultStart));
        new FxRateRange(Guid.CreateVersion7(), FxRateRange.CurrentSchemaVersion, Currency.Eur, new DateOnly(2026, 1, 14), new DateOnly(2026, 1, 14), FakeClock.DefaultStart).To.ShouldBe(new DateOnly(2026, 1, 14));
    }

    [Theory]
    [InlineData("schemaVersion")]
    [InlineData("base")]
    [InlineData("from")]
    [InlineData("recordedAt")]
    public async Task Reading_ARangeWithoutAnElement_Fails_NamingIt(string element)
    {
        var ranges = await StoredRangeWithoutAsync(element);

        var failure = await Should.ThrowAsync<FormatException>(() => ranges.FindManyAsync(new BsonDocument(), new BsonDocument("_id", 1), Cancellation));

        failure.Message.ShouldContain($"Required element '{element}'");
    }

    [Fact]
    public async Task Reading_ARangeWithoutTo_Fails()
    {
        // "to" has its own property (it checks the range does not end before it starts), and the driver then
        // reports the missing element as a creator it cannot match rather than by name.
        var ranges = await StoredRangeWithoutAsync("to");

        var failure = await Should.ThrowAsync<BsonSerializationException>(() => ranges.FindManyAsync(new BsonDocument(), new BsonDocument("_id", 1), Cancellation));

        failure.Message.ShouldContain("No matching creator found for class FinTrack.Shared.Infrastructure.Fx.FxRateRange");
    }

    private async Task<ReferenceCollection<FxRateRange>> StoredRangeWithoutAsync(string element)
    {
        var name = $"ref_it_{Guid.NewGuid():N}";
        var ranges = new ReferenceCollection<FxRateRange>(fixture.Database, name);
        var raw = fixture.Database.GetCollection<BsonDocument>(name);
        await ranges.InsertAsync(new FxRateRange(Guid.CreateVersion7(), FxRateRange.CurrentSchemaVersion, Currency.Eur, new DateOnly(2025, 11, 28), new DateOnly(2026, 1, 14), FakeClock.DefaultStart), Cancellation);
        await raw.UpdateOneAsync(FilterDefinition<BsonDocument>.Empty, new BsonDocument("$unset", new BsonDocument(element, string.Empty)), cancellationToken: Cancellation);
        return ranges;
    }

    private async Task<(ReferenceCollection<FxRateSet> Rates, IMongoCollection<BsonDocument> Raw)> NewRatesAsync()
    {
        var name = $"ref_it_{Guid.NewGuid():N}";
        await FxRateIndexInitializer.CreateIndexAsync(fixture.Database, name, Cancellation);
        return (new ReferenceCollection<FxRateSet>(fixture.Database, name), fixture.Database.GetCollection<BsonDocument>(name));
    }

    private static BsonDocument ByName(BsonDocument document) => new(document.OrderBy(element => element.Name, StringComparer.Ordinal));

    private static BsonDocument KeyOf(FxRateSet set) => new() { { "base", set.Base.Code }, { "date", set.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) } };

    private static FxRateSet Set(DateOnly date, decimal pln, DateTimeOffset fetchedAt) =>
        new(Guid.CreateVersion7(fetchedAt), FxRateSet.CurrentSchemaVersion, Currency.Eur, date, new Dictionary<string, decimal> { ["PLN"] = pln, ["USD"] = 1.1m }, fetchedAt);

    private static FxRateSet Sparse(DateOnly date, (string Code, decimal Rate)[] rates, string[] notPublished) =>
        new(Guid.CreateVersion7(), FxRateSet.CurrentSchemaVersion, Currency.Eur, date, rates.ToDictionary(pair => pair.Code, pair => pair.Rate), FakeClock.DefaultStart) { NotPublished = notPublished };

    private static (string Code, decimal Rate)[] Rates(string text) =>
        [.. Codes(text).Select(pair => pair.Split('=')).Select(pair => (pair[0], decimal.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture)))];

    private static string[] Codes(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static Task FillAsync(ReferenceCollection<FxRateSet> rates, FxRateSet fetched) =>
        rates.FillMissingAsync([fetched], set => KeyOf(set), "rates", "notPublished", Cancellation);

    private static async Task<BsonDocument> SingleAsync(IMongoCollection<BsonDocument> raw) =>
        (await raw.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Cancellation)).ShouldHaveSingleItem();

    private static async Task<FxRateSet> ReadAsync(ReferenceCollection<FxRateSet> rates) =>
        (await rates.FindFirstAsync(new BsonDocument("base", "EUR"), new BsonDocument("date", 1), Cancellation)).ShouldNotBeNull();

    // A type that is both: the collection must refuse it.
    private sealed class OwnedReference : IReferenceDocument, IDocument
    {
        public Guid Id { get; } = Guid.CreateVersion7();

        public OwnerId OwnerId { get; } = OwnerId.From(Guid.CreateVersion7());

        public int SchemaVersion => 1;

        public static void RegisterMapping()
        {
        }
    }

    private sealed class TestOwnerEntry : IAppendOnlyDocument
    {
        public Guid Id { get; } = Guid.CreateVersion7();

        public OwnerId OwnerId { get; } = OwnerId.From(Guid.CreateVersion7());

        public int SchemaVersion => 1;

        public DateTimeOffset RecordedAt { get; } = FakeClock.DefaultStart;
    }

    private sealed class FixedOwner : IOwnerContext
    {
        public OwnerId OwnerId { get; } = OwnerId.From(Guid.CreateVersion7());
    }
}
