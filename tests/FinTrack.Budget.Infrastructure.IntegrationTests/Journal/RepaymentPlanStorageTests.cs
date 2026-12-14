using FinTrack.Budget.Application;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// The stored format of <c>RepaymentPlanChanged</c> (ARCHITECTURE 2.2, 4.2, plan 1b B13), element by element and in order: the common
/// fields, then the loan, the monthly amount and the first month as <c>yyyy-MM</c>; strict reading.
/// </summary>
public sealed class RepaymentPlanStorageTests(BudgetFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RepaymentPlanChanged_HasThePinnedShape()
    {
        var owner = BudgetFixture.NewOwner();
        var loan = LoanId.From(Guid.CreateVersion7());
        var changed = RepaymentPlanChanged.Create(NewId(), owner, loan, Money.From(250.5m, Currency.Pln), new YearMonth(2026, 2), Day, Day,
            new EntryInfo("Back by summer", ["car"], EntrySource.Manual), FakeClock.DefaultStart).Value;
        await AppendAsync(owner, changed);

        var raw = await RawAsync(changed.Id);

        raw.ShouldBe(new BsonDocument
        {
            { "_id", Uuid(changed.Id) },
            { "type", "RepaymentPlanChanged" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "note", "Back by summer" },
            { "tags", new BsonArray { "car" } },
            { "source", "Manual" },
            { "loanId", Uuid(loan.Value) },
            { "amount", new BsonDocument { { "amount", new BsonDecimal128(250.50m) }, { "currency", "PLN" } } },
            { "from", "2026-02" },
        });
        raw.Names.ShouldBe(["_id", "type", "ownerId", "schemaVersion", "recordedAt", "occurredOn", "note", "tags", "source", "loanId", "amount", "from"]);
        (await ReadAsync(owner)).OfType<RepaymentPlanChanged>().ShouldHaveSingleItem().HasSameContent(changed).ShouldBeTrue();
    }

    [Fact]
    public async Task StoredRepaymentPlanChanged_WrittenByHand_IsRead()
    {
        var owner = BudgetFixture.NewOwner();
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(VersionDocument(owner), cancellationToken: Cancellation);

        var read = (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<RepaymentPlanChanged>();
        read.Amount.ShouldBe(Money.From(10m, Currency.Pln));
        read.From.ShouldBe(new YearMonth(2026, 3));
    }

    [Theory]
    [InlineData("loanId")]
    [InlineData("amount")]
    [InlineData("from")]
    [InlineData("occurredOn")]
    [InlineData("tags")]
    public async Task StoredRepaymentPlanChanged_WithoutARequiredElement_FailsToRead(string element)
    {
        var owner = BudgetFixture.NewOwner();
        var document = VersionDocument(owner);
        document.Remove(element);
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));
    }

    [Theory]
    [InlineData("2026-3")]
    [InlineData("2026-03-01")]
    [InlineData("2026/03")]
    public async Task StoredRepaymentPlanChanged_WithAMonthInAnotherSpelling_FailsToRead(string month)
    {
        var owner = BudgetFixture.NewOwner();
        var document = VersionDocument(owner);
        document["from"] = month;
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));
    }

    [Fact]
    public async Task StoredRepaymentPlanChanged_WithAnUnknownElement_FailsToRead()
    {
        var owner = BudgetFixture.NewOwner();
        var document = VersionDocument(owner);
        document.Add("planId", Uuid(Guid.CreateVersion7()));
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));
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

    private static BsonDocument VersionDocument(OwnerId owner) => new()
    {
        { "_id", Uuid(Guid.CreateVersion7()) },
        { "type", "RepaymentPlanChanged" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", "2026-01-15" },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "loanId", Uuid(Guid.CreateVersion7()) },
        { "amount", new BsonDocument { { "amount", new BsonDecimal128(10.00m) }, { "currency", "PLN" } } },
        { "from", "2026-03" },
    };
}
