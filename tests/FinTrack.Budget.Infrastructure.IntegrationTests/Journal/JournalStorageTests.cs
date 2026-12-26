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
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// The stored format of journal entries in <c>budget_journal</c>, element by element. The journal lives
/// forever (ARCHITECTURE 2.2): a test that fails here means a change that needs an upcaster.
/// </summary>
public sealed class JournalStorageTests(BudgetFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Deposit_HasThePinnedShape()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = BucketId.From(Guid.CreateVersion7());
        var deposit = NewDeposit(owner, bucket, 250.00m, Day, new EntryInfo(null, [], EntrySource.Manual));
        await AppendAsync(owner, deposit);

        (await RawAsync(deposit.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(deposit.Id) },
            { "type", "Deposit" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "tags", new BsonArray() },
            { "source", "Manual" },
            { "bucketId", Uuid(bucket.Value) },
            { "amount", new BsonDocument { { "amount", new BsonDecimal128(250.00m) }, { "currency", "PLN" } } },
        });
    }

    [Theory]
    [InlineData("OpeningBalance")]
    [InlineData("Spend")]
    public async Task OtherSingleBucketEntries_HaveTheDepositsShape_WithTheirOwnType(string type)
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = BucketId.From(Guid.CreateVersion7());
        var id = JournalEntryId.From(Guid.CreateVersion7());
        JournalEntry entry = type == "Spend"
            ? Spend.Create(id, owner, bucket, Money.From(12.30m, Currency.Pln), Day, Day, EntryInfo.None, FakeClock.DefaultStart).Value
            : OpeningBalance.Create(id, owner, bucket, Money.From(12.30m, Currency.Pln), Day, Day, EntryInfo.None, FakeClock.DefaultStart).Value;
        await AppendAsync(owner, entry);

        (await RawAsync(entry.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(entry.Id) },
            { "type", type },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "tags", new BsonArray() },
            { "source", "Manual" },
            { "bucketId", Uuid(bucket.Value) },
            { "amount", new BsonDocument { { "amount", new BsonDecimal128(12.30m) }, { "currency", "PLN" } } },
        });

        (await ReadAsync(owner)).ShouldHaveSingleItem().GetType().Name.ShouldBe(type);
    }

    [Fact]
    public async Task Transfer_HasThePinnedShape_WithFeeAndRate()
    {
        var owner = BudgetFixture.NewOwner();
        var from = BucketId.From(Guid.CreateVersion7());
        var to = BucketId.From(Guid.CreateVersion7());
        var transfer = Transfer.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, from, to, Money.From(1000.00m, Currency.Pln), Money.From(232.65m, Currency.Eur),
            Money.From(10.00m, Currency.Pln), Day, Day, EntryInfo.None, FakeClock.DefaultStart).Value;
        await AppendAsync(owner, transfer);

        (await RawAsync(transfer.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(transfer.Id) },
            { "type", "Transfer" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "tags", new BsonArray() },
            { "source", "Manual" },
            { "fromBucketId", Uuid(from.Value) },
            { "toBucketId", Uuid(to.Value) },
            { "fromAmount", new BsonDocument { { "amount", new BsonDecimal128(1000.00m) }, { "currency", "PLN" } } },
            { "toAmount", new BsonDocument { { "amount", new BsonDecimal128(232.65m) }, { "currency", "EUR" } } },
            { "fee", new BsonDocument { { "amount", new BsonDecimal128(10.00m) }, { "currency", "PLN" } } },
            { "rate", new BsonDecimal128(0.235m) },
        });

        var read = (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<Transfer>();
        read.HasSameContent(transfer).ShouldBeTrue();
        read.Rate.ShouldBe(0.235m);
    }

    [Fact]
    public async Task Transfer_WithoutFee_HasNoFeeElement()
    {
        var owner = BudgetFixture.NewOwner();
        var transfer = Transfer.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, BucketId.From(Guid.CreateVersion7()), BucketId.From(Guid.CreateVersion7()),
            Money.From(5m, Currency.Pln), Money.From(5m, Currency.Pln), null, Day, Day, EntryInfo.None, FakeClock.DefaultStart).Value;
        await AppendAsync(owner, transfer);

        (await RawAsync(transfer.Id)).Contains("fee").ShouldBeFalse();
        (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<Transfer>().Fee.ShouldBeNull();
    }

    [Fact]
    public async Task Reversal_HasThePinnedShape()
    {
        var owner = BudgetFixture.NewOwner();
        var target = JournalEntryId.From(Guid.CreateVersion7());
        var reversal = Reversal.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, target, Day, Day, new EntryInfo("Typo", [], EntrySource.Manual), FakeClock.DefaultStart).Value;
        await AppendAsync(owner, reversal);

        (await RawAsync(reversal.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(reversal.Id) },
            { "type", "Reversal" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "note", "Typo" },
            { "tags", new BsonArray() },
            { "source", "Manual" },
            { "reversedEntryId", Uuid(target.Value) },
        });

        (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<Reversal>().ReversedEntryId.ShouldBe(target);
    }

    [Fact]
    public async Task Deposit_WithNoteAndTags_StoresThem_AndKeepsTheAmountsScale()
    {
        var owner = BudgetFixture.NewOwner();
        var deposit = NewDeposit(owner, BucketId.From(Guid.CreateVersion7()), 1.10m, Day, new EntryInfo("Salary\nJanuary", ["work", "monthly"], EntrySource.Manual));
        await AppendAsync(owner, deposit);

        var stored = await RawAsync(deposit.Id);

        stored["note"].ShouldBe(new BsonString("Salary\nJanuary"));
        stored["tags"].ShouldBe(new BsonArray { "work", "monthly" });
        stored["amount"]["amount"].AsDecimal128.ToString().ShouldBe("1.10");
    }

    // Plan 1b B15: an entry written with others carries the command's group, after the tags; absent when written alone.
    [Fact]
    public async Task GroupedEntry_StoresItsGroup_AsAStandardUuid_AfterTheTags()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = BucketId.From(Guid.CreateVersion7());
        var group = Guid.CreateVersion7();
        var deposit = NewDeposit(owner, bucket, 250.00m, Day, new EntryInfo(null, [], EntrySource.Manual, group));
        await AppendAsync(owner, deposit);

        (await RawAsync(deposit.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(deposit.Id) },
            { "type", "Deposit" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "tags", new BsonArray() },
            { "groupId", Uuid(group) },
            { "source", "Manual" },
            { "bucketId", Uuid(bucket.Value) },
            { "amount", new BsonDocument { { "amount", new BsonDecimal128(250.00m) }, { "currency", "PLN" } } },
        });
        (await ReadAsync(owner)).ShouldHaveSingleItem().HasSameContent(deposit).ShouldBeTrue();
    }

    [Fact]
    public async Task StoredDeposit_ReadsBackWithTheSameContent()
    {
        var owner = BudgetFixture.NewOwner();
        var deposit = NewDeposit(owner, BucketId.From(Guid.CreateVersion7()), 99.99m, Day, new EntryInfo("Note", ["a"], EntrySource.Manual));
        await AppendAsync(owner, deposit);

        var read = (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<Deposit>();

        read.HasSameContent(deposit).ShouldBeTrue();
        read.RecordedAt.ShouldBe(deposit.RecordedAt);
        read.Amount.ShouldBe(deposit.Amount);
        read.Amount.Amount.Scale.ShouldBe(deposit.Amount.Amount.Scale);
    }

    [Fact]
    public async Task Adjustment_HasThePinnedShape_WithItsDirectionByName()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = BucketId.From(Guid.CreateVersion7());
        var adjustment = Adjustment.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, bucket, Money.From(7.5m, Currency.Pln), AdjustmentDirection.Decrease,
            Day, Day, new EntryInfo("Counted the cash box", [], EntrySource.Manual), FakeClock.DefaultStart).Value;
        await AppendAsync(owner, adjustment);

        (await RawAsync(adjustment.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(adjustment.Id) },
            { "type", "Adjustment" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "note", "Counted the cash box" },
            { "tags", new BsonArray() },
            { "source", "Manual" },
            { "bucketId", Uuid(bucket.Value) },
            { "amount", new BsonDocument { { "amount", new BsonDecimal128(7.50m) }, { "currency", "PLN" } } },
            { "direction", "Decrease" },
        });
    }

    [Theory]
    [InlineData(AdjustmentDirection.Increase)]
    [InlineData(AdjustmentDirection.Decrease)]
    public async Task StoredAdjustment_ReadsBackWithTheSameContent(AdjustmentDirection direction)
    {
        var owner = BudgetFixture.NewOwner();
        var adjustment = Adjustment.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, BucketId.From(Guid.CreateVersion7()), Money.From(1.25m, Currency.Eur),
            direction, Day, Day, new EntryInfo("Recount", ["cash"], EntrySource.Manual), FakeClock.DefaultStart).Value;
        await AppendAsync(owner, adjustment);

        var read = (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<Adjustment>();

        read.HasSameContent(adjustment).ShouldBeTrue();
        read.Direction.ShouldBe(direction);
        (await RawAsync(adjustment.Id))["direction"].ShouldBe(new BsonString(direction.ToString()));
    }

    [Theory]
    [InlineData("a direction in another case", "increase")]
    [InlineData("an unknown direction", "Up")]
    public async Task StoredAdjustment_WithADirectionThatIsNotAName_FailsToRead(string reason, string direction)
    {
        var owner = BudgetFixture.NewOwner();
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(AdjustmentDocument(owner, new BsonString(direction)), cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner), reason);
    }

    [Fact]
    public async Task StoredAdjustment_WithADirectionAsANumber_OrWithoutOne_FailsToRead()
    {
        var numbered = BudgetFixture.NewOwner();
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(AdjustmentDocument(numbered, new BsonInt32(1)), cancellationToken: Cancellation);
        await Should.ThrowAsync<Exception>(() => ReadAsync(numbered));

        var missing = BudgetFixture.NewOwner();
        var document = AdjustmentDocument(missing, new BsonString("Increase"));
        document.Remove("direction");
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);
        await Should.ThrowAsync<Exception>(() => ReadAsync(missing));
    }

    [Fact]
    public async Task StoredAdjustment_WrittenByHand_IsRead()
    {
        // The control for the failures above: the same document with a valid direction reads.
        var owner = BudgetFixture.NewOwner();
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(AdjustmentDocument(owner, new BsonString("Increase")), cancellationToken: Cancellation);

        (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<Adjustment>().Direction.ShouldBe(AdjustmentDirection.Increase);
    }

    [Fact]
    public async Task Borrow_HasThePinnedShape_WithItsDestination()
    {
        var owner = BudgetFixture.NewOwner();
        var lender = BucketId.From(Guid.CreateVersion7());
        var destination = BucketId.From(Guid.CreateVersion7());
        var borrow = Borrow.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, lender, Money.From(250m, Currency.Pln), destination, Day, Day,
            EntryInfo.None, FakeClock.DefaultStart).Value;
        await AppendAsync(owner, borrow);

        (await RawAsync(borrow.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(borrow.Id) },
            { "type", "Borrow" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "tags", new BsonArray() },
            { "source", "Manual" },
            { "lenderBucketId", Uuid(lender.Value) },
            { "principal", new BsonDocument { { "amount", new BsonDecimal128(250.00m) }, { "currency", "PLN" } } },
            { "toBucketId", Uuid(destination.Value) },
        });
    }

    [Fact]
    public async Task Repayment_HasThePinnedShape_WithItsSource()
    {
        var owner = BudgetFixture.NewOwner();
        var loan = Domain.Loans.LoanId.From(Guid.CreateVersion7());
        var source = BucketId.From(Guid.CreateVersion7());
        var repayment = Repayment.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, loan, Money.From(12.5m, Currency.Pln), source, Day, Day,
            new EntryInfo("First part", [], EntrySource.Manual), FakeClock.DefaultStart).Value;
        await AppendAsync(owner, repayment);

        (await RawAsync(repayment.Id)).ShouldBe(new BsonDocument
        {
            { "_id", Uuid(repayment.Id) },
            { "type", "Repayment" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "note", "First part" },
            { "tags", new BsonArray() },
            { "source", "Manual" },
            { "loanId", Uuid(loan.Value) },
            { "amount", new BsonDocument { { "amount", new BsonDecimal128(12.50m) }, { "currency", "PLN" } } },
            { "fromBucketId", Uuid(source.Value) },
        });
    }

    [Fact]
    public async Task OutsideTheApp_TheOptionalSideIsNotWritten_AndReadsBackAsNone()
    {
        var owner = BudgetFixture.NewOwner();
        var borrow = Borrow.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, BucketId.From(Guid.CreateVersion7()), Money.From(1m, Currency.Eur), null, Day, Day,
            EntryInfo.None, FakeClock.DefaultStart).Value;
        var repayment = Repayment.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, borrow.LoanId, Money.From(1m, Currency.Eur), null, Day, Day,
            EntryInfo.None, FakeClock.DefaultStart.AddMilliseconds(1)).Value;
        await AppendAsync(owner, borrow, repayment);

        (await RawAsync(borrow.Id)).Names.ShouldNotContain("toBucketId");
        (await RawAsync(repayment.Id)).Names.ShouldNotContain("fromBucketId");
        var read = await ReadAsync(owner);
        read.OfType<Borrow>().ShouldHaveSingleItem().HasSameContent(borrow).ShouldBeTrue();
        read.OfType<Repayment>().ShouldHaveSingleItem().HasSameContent(repayment).ShouldBeTrue();
        read.OfType<Borrow>().Single().ToBucketId.ShouldBeNull();
        read.OfType<Repayment>().Single().FromBucketId.ShouldBeNull();
    }

    [Fact]
    public async Task StoredBorrowAndRepayment_WithTheirOptionalSides_ReadBackWithTheSameContent()
    {
        var owner = BudgetFixture.NewOwner();
        var borrow = Borrow.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, BucketId.From(Guid.CreateVersion7()), Money.From(3m, Currency.Pln),
            BucketId.From(Guid.CreateVersion7()), Day, Day, new EntryInfo("Car", ["car"], EntrySource.Manual), FakeClock.DefaultStart).Value;
        var repayment = Repayment.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, borrow.LoanId, Money.From(1m, Currency.Pln), BucketId.From(Guid.CreateVersion7()),
            Day, Day, EntryInfo.None, FakeClock.DefaultStart.AddMilliseconds(1)).Value;
        await AppendAsync(owner, borrow, repayment);

        var read = await ReadAsync(owner);

        read.OfType<Borrow>().ShouldHaveSingleItem().HasSameContent(borrow).ShouldBeTrue();
        read.OfType<Repayment>().ShouldHaveSingleItem().HasSameContent(repayment).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Borrow", "lenderBucketId")]
    [InlineData("Borrow", "principal")]
    [InlineData("Repayment", "loanId")]
    [InlineData("Repayment", "amount")]
    public async Task StoredLoanEntry_WithoutARequiredElement_FailsToRead(string type, string element)
    {
        var owner = BudgetFixture.NewOwner();
        var document = LoanDocument(owner, type);
        document.Remove(element);
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));
    }

    [Theory]
    [InlineData("Borrow")]
    [InlineData("Repayment")]
    public async Task StoredLoanEntry_WrittenByHand_IsRead(string type)
    {
        var owner = BudgetFixture.NewOwner();
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(LoanDocument(owner, type), cancellationToken: Cancellation);

        (await ReadAsync(owner)).ShouldHaveSingleItem().GetType().Name.ShouldBe(type);
    }

    [Fact]
    public void EveryEntryType_HasAnExplicitStableName()
    {
        BudgetMongoMapping.Register();

        var entryTypes = typeof(JournalEntry).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(JournalEntry)) && !type.IsAbstract)
            .ToList();

        entryTypes.ShouldNotBeEmpty();
        foreach (var type in entryTypes)
        {
            BudgetMongoMapping.JournalEntryTypes.ShouldContainKey(type, $"{type.Name} needs a stable stored name in BudgetMongoMapping.JournalEntryTypes.");
            BsonClassMap.IsClassMapRegistered(type).ShouldBeTrue($"{type.Name} needs a class map.");
            BsonClassMap.LookupClassMap(type).Discriminator.ShouldBe(BudgetMongoMapping.JournalEntryTypes[type]);
        }

        BudgetMongoMapping.JournalEntryTypes.Values.ShouldBeUnique();
    }

    [Theory]
    [InlineData("an unknown type", "type", "Withdrawal")]
    [InlineData("a type in another case", "type", "deposit")]
    [InlineData("an unknown element", "category", "food")]
    [InlineData("an unknown source", "source", "manual")]
    [InlineData("a date in another format", "occurredOn", "15.01.2026")]
    public async Task StoredEntry_ThatDoesNotFitTheFormat_FailsToRead(string reason, string element, string value)
    {
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document[element] = value;
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner), reason);
    }

    [Fact]
    public async Task StoredAmount_AsADouble_FailsToRead()
    {
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document["amount"] = new BsonDocument { { "amount", 10.5 }, { "currency", "PLN" } };
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<FormatException>(() => ReadAsync(owner));
    }

    [Fact]
    public async Task StoredSource_ThatIsNotAString_FailsToRead()
    {
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document["source"] = 1;
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<FormatException>(() => ReadAsync(owner));
    }

    [Theory]
    [InlineData("type")]
    [InlineData("amount")]
    [InlineData("tags")]
    [InlineData("source")]
    public async Task StoredEntry_WithoutARequiredElement_FailsToRead(string element)
    {
        var owner = BudgetFixture.NewOwner();
        var document = ValidDocument(owner);
        document.Remove(element);
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));
    }

    [Fact]
    public async Task Journal_IsReadInReplayOrder_AsTheDomainOrdersIt()
    {
        var owner = BudgetFixture.NewOwner();
        var bucket = BucketId.From(Guid.CreateVersion7());
        var random = new Random(20260115);

        // Few dates and few instants, so equal dates and equal instants are common and the ID decides.
        var entries = Enumerable.Range(0, 60).Select(_ => Deposit.Create(
                JournalEntryId.From(Guid.NewGuid()),
                owner,
                bucket,
                Money.From(1m, Currency.Pln),
                Day.AddDays(-random.Next(3)),
                Day,
                EntryInfo.None,
                FakeClock.DefaultStart.AddMinutes(random.Next(2))).Value)
            .ToList();
        await fixture.Raw(BudgetCollections.Journal).InsertManyAsync(entries.Select(entry => entry.ToBsonDocument<JournalEntry>()), cancellationToken: Cancellation);

        var read = await ReadAsync(owner);

        read.Select(entry => entry.Id).ShouldBe(ReplayOrder.Sort(entries).Select(entry => entry.Id));
    }

    [Fact]
    public async Task ReplayIndex_IsOnTheStoredElements()
    {
        using var cursor = await fixture.Raw(BudgetCollections.Journal).Indexes.ListAsync(Cancellation);
        var index = (await cursor.ToListAsync(Cancellation)).Single(candidate => candidate["name"] == "replay_order");

        index["key"].AsBsonDocument.ShouldBe(new BsonDocument { { "ownerId", 1 }, { "occurredOn", 1 }, { "recordedAt", 1 }, { "_id", 1 } });
    }

    [Fact]
    public async Task ReversalIndex_HoldsReversalsOnly()
    {
        using var cursor = await fixture.Raw(BudgetCollections.Journal).Indexes.ListAsync(Cancellation);
        var index = (await cursor.ToListAsync(Cancellation)).Single(candidate => candidate["name"] == "reversed_entry");

        index["key"].AsBsonDocument.ShouldBe(new BsonDocument { { "ownerId", 1 }, { "reversedEntryId", 1 } });
        index["partialFilterExpression"].AsBsonDocument.ShouldBe(new BsonDocument("reversedEntryId", new BsonDocument("$exists", true)));
        index.Contains("unique").ShouldBeFalse();
    }

    [Fact]
    public async Task Journal_HasNoWayToChangeAnEntry_OnlyToAppend()
    {
        var owner = BudgetFixture.NewOwner();
        var deposit = NewDeposit(owner, BucketId.From(Guid.CreateVersion7()), 5m, Day, EntryInfo.None);
        await AppendAsync(owner, deposit);

        // The same ID again is a conflict, never a second copy or a replacement (invariants 3 and 13).
        await using var scope = fixture.ScopeFor(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        var version = await ledger.GetVersionAsync(BudgetLedger.Name, Cancellation);
        var changed = NewDeposit(owner, deposit.BucketId, 6m, Day, EntryInfo.None, deposit.Id);
        (await ledger.CommitAsync(new LedgerCommit(BudgetLedger.Name, version, appends: [changed]), Cancellation)).IsFailed.ShouldBeTrue();

        (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<Deposit>().Amount.ShouldBe(Money.From(5m, Currency.Pln));
    }

    private static Deposit NewDeposit(OwnerId owner, BucketId bucket, decimal amount, DateOnly occurredOn, EntryInfo info, Guid? id = null) =>
        Deposit.Create(JournalEntryId.From(id ?? Guid.CreateVersion7()), owner, bucket, Money.From(amount, Currency.Pln), occurredOn, Day, info, FakeClock.DefaultStart).Value;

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

    private static BsonDocument LoanDocument(OwnerId owner, string type)
    {
        var document = ValidDocument(owner);
        document["type"] = type;
        document.Remove("bucketId");
        document.Remove("amount");
        var money = new BsonDocument { { "amount", new BsonDecimal128(10m) }, { "currency", "PLN" } };
        if (type == "Borrow")
        {
            document.Add("lenderBucketId", Uuid(Guid.CreateVersion7()));
            document.Add("principal", money);
        }
        else
        {
            document.Add("loanId", Uuid(Guid.CreateVersion7()));
            document.Add("amount", money);
        }

        return document;
    }

    private static BsonDocument AdjustmentDocument(OwnerId owner, BsonValue direction)
    {
        var document = ValidDocument(owner);
        document["type"] = "Adjustment";
        document.InsertAt(document.IndexOfName("tags"), new BsonElement("note", "Recount"));
        document.Add("direction", direction);
        return document;
    }

    private static BsonDocument ValidDocument(OwnerId owner) => new()
    {
        { "_id", Uuid(Guid.CreateVersion7()) },
        { "type", "Deposit" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", "2026-01-15" },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "bucketId", Uuid(Guid.CreateVersion7()) },
        { "amount", new BsonDocument { { "amount", new BsonDecimal128(10m) }, { "currency", "PLN" } } },
    };
}
