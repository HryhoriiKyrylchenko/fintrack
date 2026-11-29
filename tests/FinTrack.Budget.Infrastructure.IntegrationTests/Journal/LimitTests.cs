using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using BucketKind = FinTrack.Budget.Contracts.V1.Buckets.BucketKind;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// Bucket limits (plan 1b step 11) through the real ledger and MongoDB: a limit, a deposit above it refused with its date and accepted
/// with a raise (both entries stored with one group ID), a plan capped by the room, all replayed from the store; every refusal writes
/// nothing, and another owner cannot set a limit on the bucket.
/// </summary>
public sealed class LimitTests(BudgetFixture fixture)
{
    // The fixture's clock is FakeClock.DefaultStart: 2026-01-15 in Warsaw.
    private static readonly DateOnly Today = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ALimitsLifeCycle_IsReplayedFromTheStore()
    {
        var owner = await NewOwnerAsync();
        var cushion = await CreateBucketAsync(owner, "Cushion");
        var bucketId = Domain.Buckets.BucketId.From(cushion);
        var plan = Guid.CreateVersion7();
        (await SendAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(plan, cushion, Pln(100m), new YearMonth(2025, 11), null, Today, null, []))).IsSuccess.ShouldBeTrue();
        (await SendAsync<SetBucketLimitHandler, SetBucketLimit>(owner, new SetBucketLimit(Guid.CreateVersion7(), cushion, Pln(500m), new DateOnly(2025, 12, 1), "Goal", []))).IsSuccess.ShouldBeTrue();
        (await DepositAsync(owner, cushion, 450m, new DateOnly(2025, 12, 10))).IsSuccess.ShouldBeTrue();

        (await DepositAsync(owner, cushion, 100m, Today.AddDays(-2))).ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule)
            .Parameters["date"].ShouldBe("2026-01-13");

        var (deposit, raise, group) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var raised = new AddDeposit(deposit, Pln(100m), Today.AddDays(-2), cushion, null, null, [], null, new RaiseLimit(raise, Pln(550m)), group);
        (await SendAsync<AddDepositHandler, AddDeposit>(owner, raised)).IsSuccess.ShouldBeTrue();
        (await SendAsync<AddDepositHandler, AddDeposit>(owner, raised)).IsSuccess.ShouldBeTrue();

        var stored = await fixture.Raw(BudgetCollections.Journal).Find(new BsonDocument("groupId", new BsonBinaryData(group, GuidRepresentation.Standard))).ToListAsync(Cancellation);
        stored.Select(document => document["_id"].AsGuid).ShouldBe([deposit, raise], ignoreOrder: true);
        stored.Select(document => document["type"].AsString).ShouldBe(["Deposit", "LimitChanged"], ignoreOrder: true);
        stored.ShouldAllBe(document => document["occurredOn"].AsString == "2026-01-13");

        var snapshot = await StateAsync(owner);
        snapshot.Journal.Count.ShouldBe(5);
        var state = snapshot.StateAsOf(Today);
        state.LimitOn(bucketId, Today).ShouldBe(Pln(550m));
        state.BalanceOf(bucketId).NetContributed.ShouldBe(Pln(550m));
        state.LimitBreaches.ShouldBeEmpty();

        // November has no limit, December's room is the whole limit, January's what the limit of its first day left: 500 - 450.
        var periods = state.StandingOf(state.FindPlan(PlanId.From(plan))!).Periods;
        periods.Select(period => period.Accrued.Amount).ShouldBe([100m, 100m, 50m]);
        periods.Select(period => period.CappedByLimit).ShouldBe([false, false, true]);

        (await SendAsync<SetBucketLimitHandler, SetBucketLimit>(owner, new SetBucketLimit(Guid.CreateVersion7(), cushion, null, Today, null, []))).IsSuccess.ShouldBeTrue();
        (await StateAsync(owner)).StateAsOf(Today).LimitOn(bucketId, Today).ShouldBeNull();
    }

    [Fact]
    public async Task EveryRefusal_WritesNothing()
    {
        var owner = await NewOwnerAsync();
        var cushion = await CreateBucketAsync(owner, "Cushion");
        var plan = Guid.CreateVersion7();
        (await SendAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(plan, cushion, Pln(100m), new YearMonth(2025, 11), null, Today.AddDays(-60), null, []))).IsSuccess.ShouldBeTrue();
        (await DepositAsync(owner, null, 10m, Today)).IsSuccess.ShouldBeTrue();
        var unallocated = (await StateAsync(owner)).Buckets.Single(bucket => bucket.SystemRole == Domain.Buckets.BucketSystemRole.Unallocated).Id;
        (await SendAsync<SetBucketLimitHandler, SetBucketLimit>(owner, new SetBucketLimit(Guid.CreateVersion7(), cushion, Pln(100m), Today, null, []))).IsSuccess.ShouldBeTrue();
        var before = await StateAsync(owner);

        (await SendAsync<SetBucketLimitHandler, SetBucketLimit>(owner, new SetBucketLimit(Guid.CreateVersion7(), unallocated, Pln(1m), Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketSystemBucket, ErrorKind.BusinessRule);
        (await SendAsync<SetBucketLimitHandler, SetBucketLimit>(owner, new SetBucketLimit(Guid.CreateVersion7(), cushion, Money.From(1m, Currency.Eur), Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        (await SendAsync<SetBucketLimitHandler, SetBucketLimit>(owner, new SetBucketLimit(Guid.CreateVersion7(), cushion, Pln(50m), new DateOnly(2025, 12, 1), null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2025-12");
        (await DepositAsync(owner, cushion, 100.01m, Today)).ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule);
        (await SendAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(150m), Today, cushion, null, null, [], null, new RaiseLimit(Guid.CreateVersion7(), Pln(149m)), Guid.CreateVersion7())))
            .ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule);
        (await SendAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(150m), Today, null, Currency.Pln, null, [], null, new RaiseLimit(Guid.CreateVersion7(), Pln(150m)), Guid.CreateVersion7())))
            .ShouldFailWith(BudgetErrorCodes.BucketSystemBucket, ErrorKind.BusinessRule);
        (await SendAsync<AddTransferHandler, AddTransfer>(owner, new AddTransfer(Guid.CreateVersion7(), Pln(10m), Pln(10m), null, Today, unallocated, null, cushion, null, null, [])))
            .IsSuccess.ShouldBeTrue();
        var afterTransfer = await StateAsync(owner);
        (await SendAsync<AddTransferHandler, AddTransfer>(owner, new AddTransfer(Guid.CreateVersion7(), Pln(10m), Pln(10m), null, Today, unallocated, null, cushion, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketInsufficientFunds, ErrorKind.BusinessRule);

        var after = await StateAsync(owner);
        afterTransfer.Version.ShouldBe(before.Version + 1);
        after.Version.ShouldBe(afterTransfer.Version);
        after.Journal.Count.ShouldBe(before.Journal.Count + 1);
    }

    [Fact]
    public async Task AnotherOwner_CannotSetALimitOnTheBucket()
    {
        var owner = await NewOwnerAsync();
        var cushion = await CreateBucketAsync(owner, "Cushion");
        var stranger = await NewOwnerAsync();

        (await SendAsync<SetBucketLimitHandler, SetBucketLimit>(stranger, new SetBucketLimit(Guid.CreateVersion7(), cushion, Pln(1m), Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        (await StateAsync(owner)).Journal.ShouldBeEmpty();
    }

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private async Task<OwnerId> NewOwnerAsync()
    {
        var owner = BudgetFixture.NewOwner();
        await using var scope = fixture.ScopeFor(owner);
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsHandler>(scope.ServiceProvider)
            .Handle(new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL"), Cancellation)).IsSuccess.ShouldBeTrue();
        return owner;
    }

    private async Task<Guid> CreateBucketAsync(OwnerId owner, string name)
    {
        var id = Guid.CreateVersion7();
        (await SendAsync<CreateBucketHandler, CreateBucket>(owner, new CreateBucket(id, name, Currency.Pln, BucketKind.Savings, null))).IsSuccess.ShouldBeTrue();
        return id;
    }

    private Task<Result> DepositAsync(OwnerId owner, Guid? bucket, decimal amount, DateOnly on) =>
        SendAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(amount), on, bucket, bucket is null ? Currency.Pln : null, null, []));

    private async Task<Result> SendAsync<THandler, TCommand>(OwnerId owner, TCommand command)
        where THandler : Mediator.ICommandHandler<TCommand, Result>
        where TCommand : Mediator.ICommand<Result>
    {
        await using var scope = fixture.ScopeFor(owner);
        return await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(command, Cancellation);
    }

    private async Task<BudgetSnapshot> StateAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return (await scope.ServiceProvider.GetRequiredService<BudgetStateLoader>().LoadAsync(Cancellation)).Value;
    }
}
