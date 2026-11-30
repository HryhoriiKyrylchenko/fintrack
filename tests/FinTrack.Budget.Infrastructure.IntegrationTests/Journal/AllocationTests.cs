using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;
using Microsoft.Extensions.DependencyInjection;
using BucketKind = FinTrack.Budget.Contracts.V1.Buckets.BucketKind;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// Manual allocation (plan 1b step 17) through the real ledger and MongoDB: the prepared scenario's preview and allocation (rows 12
/// and 13) written as one group in one transaction and read back from the store; a repeat that writes nothing; refusals, including
/// a preview gone stale, that leave nothing behind (not even a new <c>Unallocated</c> bucket); an allocation from <c>Unallocated</c>;
/// and another owner's plan, loan or bucket that cannot be named.
/// </summary>
public sealed class AllocationTests(BudgetFixture fixture)
{
    // The fixture's clock is FakeClock.DefaultStart: 2026-01-15 in Warsaw.
    private static readonly DateOnly Today = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThePreparedScenario_IsPreviewed_ThenWrittenAsOneGroupInOneCommit_AndARepeatWritesNothing()
    {
        var (owner, car, plan, loan) = await PreparedAsync();

        var preview = await PreviewAsync(owner, new PreviewAllocation(Pln(2000m), [new(Pln(800m), PlanId: plan), new(Pln(1000m), LoanId: loan)]));
        preview.Value.Lines.Select(line => (line.Proposed, line.CappedBy)).ShouldBe([(Pln(700m), AllocationCap.PlanDue), (Pln(1000m), (AllocationCap?)null)]);
        preview.Value.Remainder.ShouldBe(Pln(300m));

        var before = await StateAsync(owner);
        var command = new AllocatePayment(Guid.CreateVersion7(), Pln(2000m), Today,
            [Line(700m, plan: plan), Line(1000m, loan: loan), Line(300m, unallocated: Currency.Pln)], null, null, "Salary", []);
        (await AllocateAsync(owner, command)).IsSuccess.ShouldBeTrue();

        var after = await StateAsync(owner);
        after.Version.ShouldBe(before.Version + 1);
        var group = after.FindGroup(command.GroupId);
        group.Select(entry => entry.Id).ShouldBe(command.Lines.Select(line => line.Id), ignoreOrder: true);
        group.Select(entry => entry.GetType().Name).OrderBy(name => name).ShouldBe(["Deposit", "Deposit", "Repayment"]);
        var unallocated = after.Buckets.Where(bucket => bucket.SystemRole == BucketSystemRole.Unallocated).ShouldHaveSingleItem();
        var state = after.StateAsOf(Today);
        state.StandingOf(state.FindPlan(PlanId.From(plan))!).DueNow.ShouldBe(Pln(0m));
        state.FindLoan(LoanId.From(loan))!.Outstanding.ShouldBe(Pln(100m));
        state.BalanceOf(unallocated.BucketId).Available.ShouldBe(Pln(300m));
        state.BalanceOf(BucketId.From(car)).NetContributed.ShouldBe(Pln(1500m));

        (await AllocateAsync(owner, command)).IsSuccess.ShouldBeTrue();
        (await StateAsync(owner)).Version.ShouldBe(after.Version);
    }

    [Fact]
    public async Task RefusedAllocations_LeaveNothingBehind_NotEvenANewUnallocatedBucket()
    {
        var (owner, car, plan, loan) = await PreparedAsync();
        var before = await StateAsync(owner);

        (await AllocateAsync(owner, new AllocatePayment(Guid.CreateVersion7(), Pln(1201m), Today,
            [Line(1200m, loan: loan), Line(1m, unallocated: Currency.Pln)], null, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.LoanRepaymentExceedsOutstanding, ErrorKind.BusinessRule);
        (await AllocateAsync(owner, new AllocatePayment(Guid.CreateVersion7(), Pln(10m), Today,
            [Line(10m, bucket: car)], null, Currency.Pln, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketInsufficientFunds, ErrorKind.BusinessRule);
        (await AllocateAsync(owner, new AllocatePayment(Guid.CreateVersion7(), Pln(10m), Today,
            [Line(5m, plan: plan), Line(4m, unallocated: Currency.Pln)], null, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.AllocationSumMismatch, ErrorKind.Validation);

        var after = await StateAsync(owner);
        after.Version.ShouldBe(before.Version);
        after.Journal.Count.ShouldBe(before.Journal.Count);
        after.Buckets.Count.ShouldBe(before.Buckets.Count);
    }

    [Fact]
    public async Task APreviewGoneStale_IsRefused_NeverWrittenDifferently()
    {
        var (owner, _, _, loan) = await PreparedAsync();
        var preview = await PreviewAsync(owner, new PreviewAllocation(Pln(1100m), [new(Pln(1100m), LoanId: loan)]));
        preview.Value.Lines[0].Proposed.ShouldBe(Pln(1100m));
        (await SendAsync<AddRepaymentHandler, AddRepayment>(owner, new AddRepayment(Guid.CreateVersion7(), loan, Pln(50m), Today, null, null, null, []))).IsSuccess.ShouldBeTrue();
        var before = await StateAsync(owner);

        (await AllocateAsync(owner, new AllocatePayment(Guid.CreateVersion7(), Pln(1100m), Today, [Line(1100m, loan: loan)], null, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.LoanRepaymentExceedsOutstanding, ErrorKind.BusinessRule);
        (await StateAsync(owner)).Version.ShouldBe(before.Version);
    }

    [Fact]
    public async Task AnAllocationFromUnallocated_WritesTransfersAndARepaymentFromIt()
    {
        var (owner, car, plan, loan) = await PreparedAsync();
        (await SendAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(500m), Today, null, Currency.Pln, null, []))).IsSuccess.ShouldBeTrue();
        var command = new AllocatePayment(Guid.CreateVersion7(), Pln(450m), Today, [Line(300m, plan: plan), Line(150m, loan: loan)], null, Currency.Pln, null, []);

        (await AllocateAsync(owner, command)).IsSuccess.ShouldBeTrue();

        var after = await StateAsync(owner);
        var unallocated = after.Buckets.Single(bucket => bucket.SystemRole == BucketSystemRole.Unallocated);
        var transfer = after.FindEntry(command.Lines[0].Id).ShouldBeOfType<Transfer>();
        (transfer.FromBucketId, transfer.ToBucketId, transfer.ToAmount, transfer.PlanId).ShouldBe((unallocated.BucketId, BucketId.From(car), Pln(300m), (PlanId?)PlanId.From(plan)));
        after.FindEntry(command.Lines[1].Id).ShouldBeOfType<Repayment>().FromBucketId.ShouldBe(unallocated.BucketId);
        after.StateAsOf(Today).BalanceOf(unallocated.BucketId).Available.ShouldBe(Pln(50m));
    }

    [Fact]
    public async Task AnotherOwnersPlanLoanOrBucket_CannotBeNamed()
    {
        var (_, car, plan, loan) = await PreparedAsync();
        var stranger = await NewOwnerAsync();

        (await AllocateAsync(stranger, new AllocatePayment(Guid.CreateVersion7(), Pln(1m), Today, [Line(1m, plan: plan)], null, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        (await AllocateAsync(stranger, new AllocatePayment(Guid.CreateVersion7(), Pln(1m), Today, [Line(1m, loan: loan)], null, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.LoanNotFound, ErrorKind.NotFound);
        (await AllocateAsync(stranger, new AllocatePayment(Guid.CreateVersion7(), Pln(1m), Today, [Line(1m, bucket: car)], null, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        (await PreviewAsync(stranger, new PreviewAllocation(Pln(1m), [new(Pln(1m), LoanId: loan)]))).ShouldFailWith(BudgetErrorCodes.LoanNotFound, ErrorKind.NotFound);
        (await StateAsync(stranger)).Journal.ShouldBeEmpty();
    }

    // Rows 1 to 8 of the phase's verification, dated so that today is in January: Car with a plan of 500 since November, paid 500 and
    // 300 (700 due); Cushion holding 10 000 that lent 1 500 to the outside, 400 repaid (1 100 outstanding).
    private async Task<(OwnerId Owner, Guid Car, Guid Plan, Guid Loan)> PreparedAsync()
    {
        var owner = await NewOwnerAsync();
        var cushion = await CreateBucketAsync(owner, "Cushion");
        var car = await CreateBucketAsync(owner, "Car");
        await SendOkAsync<AddOpeningBalanceHandler, AddOpeningBalance>(owner, new AddOpeningBalance(Guid.CreateVersion7(), Pln(10_000m), new DateOnly(2025, 11, 1), cushion, null, null, []));
        var plan = Guid.CreateVersion7();
        await SendOkAsync<CreatePlanHandler, CreatePlan>(owner, new CreatePlan(plan, car, Pln(500m), new YearMonth(2025, 11), null, new DateOnly(2025, 11, 1), null, []));
        await SendOkAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(500m), new DateOnly(2025, 11, 10), car, null, null, [], plan));
        await SendOkAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(300m), new DateOnly(2025, 12, 10), car, null, null, [], plan));
        var loan = Guid.CreateVersion7();
        await SendOkAsync<AddBorrowHandler, AddBorrow>(owner, new AddBorrow(loan, cushion, Pln(1500m), new DateOnly(2025, 12, 5), null, null, null, []));
        await SendOkAsync<AddRepaymentHandler, AddRepayment>(owner, new AddRepayment(Guid.CreateVersion7(), loan, Pln(400m), Today, null, null, null, []));
        return (owner, car, plan, loan);
    }

    private static AllocationLine Line(decimal amount, Guid? plan = null, Guid? loan = null, Guid? bucket = null, Currency? unallocated = null) =>
        new(Guid.CreateVersion7(), Pln(amount), plan, loan, bucket, unallocated);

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
        await SendOkAsync<CreateBucketHandler, CreateBucket>(owner, new CreateBucket(id, name, Currency.Pln, BucketKind.Savings, null));
        return id;
    }

    private Task<Result> AllocateAsync(OwnerId owner, AllocatePayment command) => SendAsync<AllocatePaymentHandler, AllocatePayment>(owner, command);

    private async Task<Result<AllocationPreviewDto>> PreviewAsync(OwnerId owner, PreviewAllocation query)
    {
        await using var scope = fixture.ScopeFor(owner);
        return await ActivatorUtilities.CreateInstance<PreviewAllocationHandler>(scope.ServiceProvider).Handle(query, Cancellation);
    }

    private async Task SendOkAsync<THandler, TCommand>(OwnerId owner, TCommand command)
        where THandler : Mediator.ICommandHandler<TCommand, Result>
        where TCommand : Mediator.ICommand<Result> =>
        (await SendAsync<THandler, TCommand>(owner, command)).IsSuccess.ShouldBeTrue();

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
