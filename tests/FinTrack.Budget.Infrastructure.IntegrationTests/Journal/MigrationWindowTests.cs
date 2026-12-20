using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Overview;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using FluentResults;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// The window between plan 2 steps 17 and 18 (C23): a <c>budget_journal</c> that still holds a <c>BalanceObserved</c> of stage 2a, which
/// Budget no longer knows, fails to read (strict reading), so every Budget read fails and no command writes anything until the migration
/// has moved the observation to the Accounts context.
/// </summary>
public sealed class MigrationWindowTests(BudgetFixture fixture)
{
    // The fixture's clock is FakeClock.DefaultStart: 2026-01-15 in Warsaw.
    private static readonly DateOnly Today = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AStoredBalanceObserved_FailsToRead()
    {
        var owner = BudgetFixture.NewOwner();
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(ObservationDocument(owner), cancellationToken: Cancellation);

        await using var scope = fixture.ScopeFor(owner);
        await ThrowsUnknownObservationAsync(() => scope.ServiceProvider.GetRequiredService<IBudgetStore>().GetJournalAsync(Cancellation));
    }

    [Fact]
    public async Task AnUnmigratedOwner_CanNeitherReadNorWrite_AndNothingIsWritten()
    {
        var owner = BudgetFixture.NewOwner();
        (await SendAsync<SaveOwnerSettingsHandler, SaveOwnerSettings>(owner, new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL"))).IsSuccess.ShouldBeTrue();
        var cushion = Guid.CreateVersion7();
        (await SendAsync<CreateBucketHandler, CreateBucket>(owner, new CreateBucket(cushion, "Cushion", Currency.Pln, BucketKind.Savings, null))).IsSuccess.ShouldBeTrue();
        var opening = Guid.CreateVersion7();
        (await SendAsync<AddOpeningBalanceHandler, AddOpeningBalance>(owner, new AddOpeningBalance(opening, Pln(500m), Today.AddDays(-30), cushion, null, null, [])))
            .IsSuccess.ShouldBeTrue();

        // What stage 2a left in the journal: an observation, stored as its mapping wrote it.
        await fixture.Raw(BudgetCollections.Journal).InsertOneAsync(ObservationDocument(owner), cancellationToken: Cancellation);
        var before = await RawAsync(owner);

        await ThrowsUnknownObservationAsync(() => QueryAsync<GetBudgetOverviewHandler, GetBudgetOverview, BudgetOverviewDto>(owner, new GetBudgetOverview()));
        await ThrowsUnknownObservationAsync(() => SendAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(10m), Today, cushion, null, null, [])));
        await ThrowsUnknownObservationAsync(() => SendAsync<ReverseEntryHandler, ReverseEntry>(owner, new ReverseEntry(Guid.CreateVersion7(), opening, Today, null, [])));
        await ThrowsUnknownObservationAsync(() => SendAsync<CreateBucketHandler, CreateBucket>(owner, new CreateBucket(Guid.CreateVersion7(), "Holiday", Currency.Pln, BucketKind.Savings, null)));

        (await RawAsync(owner)).ShouldBe(before);
    }

    // Strict reading: the mapping has no class for the type, so the driver's serializer names it in its error.
    private static async Task ThrowsUnknownObservationAsync(Func<Task> action)
    {
        var thrown = await Should.ThrowAsync<BsonSerializationException>(action);
        thrown.Message.ShouldContain("BalanceObserved");
    }

    private async Task<Result> SendAsync<THandler, TCommand>(OwnerId owner, TCommand command)
        where THandler : ICommandHandler<TCommand, Result>
        where TCommand : ICommand<Result>
    {
        await using var scope = fixture.ScopeFor(owner);
        return await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(command, Cancellation);
    }

    private async Task<Result<TValue>> QueryAsync<THandler, TQuery, TValue>(OwnerId owner, TQuery query)
        where THandler : IQueryHandler<TQuery, Result<TValue>>
        where TQuery : IQuery<Result<TValue>>
    {
        await using var scope = fixture.ScopeFor(owner);
        return await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(query, Cancellation);
    }

    // Everything stored for the owner in Budget's collections, including its ledger head.
    private async Task<List<BsonDocument>> RawAsync(OwnerId owner)
    {
        var filter = new BsonDocument("ownerId", Uuid(owner.Value));
        var documents = new List<BsonDocument>();
        foreach (var collection in new[] { BudgetCollections.Settings, BudgetCollections.Buckets, BudgetCollections.Journal, "budget_ledger_heads" })
        {
            documents.AddRange(await fixture.Raw(collection).Find(filter).Sort(new BsonDocument("_id", 1)).ToListAsync(Cancellation));
        }

        return documents;
    }

    // A BalanceObserved exactly as Budget's mapping stored it in stage 2a (plan 2 C3; its pinned shape now lives in the Accounts tests).
    private static BsonDocument ObservationDocument(OwnerId owner) => new()
    {
        { "_id", Uuid(Guid.CreateVersion7()) },
        { "type", "BalanceObserved" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", "2026-01-14" },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "accountId", Uuid(Guid.CreateVersion7()) },
        { "balance", new BsonDocument { { "amount", new BsonDecimal128(75.00m) }, { "currency", "PLN" } } },
    };

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
