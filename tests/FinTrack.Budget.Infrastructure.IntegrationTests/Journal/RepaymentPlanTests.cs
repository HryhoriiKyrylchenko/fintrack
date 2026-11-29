using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Loans;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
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
/// Repayment plans (plan 1b step 12) through the real ledger and MongoDB: a loan's first version from a past month, a later one from
/// the current month, the figures replayed from the store, and the refusals (a past version that changes an expected figure, the
/// borrow with a plan reversed, a closed or unknown loan) each writing nothing; a repeat writes nothing either.
/// </summary>
public sealed class RepaymentPlanTests(BudgetFixture fixture)
{
    // The fixture's clock is FakeClock.DefaultStart: 2026-01-15 in Warsaw, so December and November 2025 are past.
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly YearMonth November = new(2025, 11);
    private static readonly YearMonth December = new(2025, 12);
    private static readonly YearMonth January = new(2026, 1);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARepaymentPlan_IsReplayedFromTheStore_WithItsVersions()
    {
        var owner = await NewOwnerAsync();
        var cushion = await CreateBucketAsync(owner, "Cushion");
        await DepositAsync(owner, cushion, 2000m, new DateOnly(2025, 10, 1));
        var loan = Guid.CreateVersion7();
        (await SendAsync<AddBorrowHandler, AddBorrow>(owner, new AddBorrow(loan, cushion, Pln(1000m), new DateOnly(2025, 11, 10), null, null, null, []))).IsSuccess.ShouldBeTrue();

        var first = new SetRepaymentPlan(Guid.CreateVersion7(), loan, Pln(100m), November, Today, "Monthly", ["car"]);
        (await SendAsync<SetRepaymentPlanHandler, SetRepaymentPlan>(owner, first)).IsSuccess.ShouldBeTrue();
        (await SendAsync<SetRepaymentPlanHandler, SetRepaymentPlan>(owner, new SetRepaymentPlan(Guid.CreateVersion7(), loan, Pln(200m), January, Today, null, []))).IsSuccess.ShouldBeTrue();
        (await SendAsync<AddRepaymentHandler, AddRepayment>(owner, new AddRepayment(Guid.CreateVersion7(), loan, Pln(150m), new DateOnly(2025, 12, 5), null, null, null, []))).IsSuccess.ShouldBeTrue();

        // November 100, December 100, January 200: 400 expected by the end of this month, 150 repaid.
        (await LoansAsync(owner)).ShouldHaveSingleItem().RepaymentPlan.ShouldBe(new RepaymentPlanDto(Pln(200m), November, Pln(400m), Pln(250m)));
        var stored = (await StateAsync(owner)).Journal.OfType<RepaymentPlanChanged>().ToList();
        stored.Count.ShouldBe(2);
        stored.Single(version => version.Id == first.Id).Note.ShouldBe("Monthly");

        // A repeat writes nothing.
        var version = (await StateAsync(owner)).Version;
        (await SendAsync<SetRepaymentPlanHandler, SetRepaymentPlan>(owner, first)).IsSuccess.ShouldBeTrue();
        (await StateAsync(owner)).Version.ShouldBe(version);
    }

    [Fact]
    public async Task EveryRefusal_WritesNothing()
    {
        var owner = await NewOwnerAsync();
        var cushion = await CreateBucketAsync(owner, "Cushion");
        await DepositAsync(owner, cushion, 2000m, new DateOnly(2025, 10, 1));
        var loan = Guid.CreateVersion7();
        var closed = Guid.CreateVersion7();
        (await SendAsync<AddBorrowHandler, AddBorrow>(owner, new AddBorrow(loan, cushion, Pln(1000m), new DateOnly(2025, 11, 10), null, null, null, []))).IsSuccess.ShouldBeTrue();
        (await SendAsync<AddBorrowHandler, AddBorrow>(owner, new AddBorrow(closed, cushion, Pln(10m), new DateOnly(2025, 11, 10), null, null, null, []))).IsSuccess.ShouldBeTrue();
        (await SendAsync<AddRepaymentHandler, AddRepayment>(owner, new AddRepayment(Guid.CreateVersion7(), closed, Pln(10m), Today, null, null, null, []))).IsSuccess.ShouldBeTrue();
        (await SendAsync<SetRepaymentPlanHandler, SetRepaymentPlan>(owner, new SetRepaymentPlan(Guid.CreateVersion7(), loan, Pln(100m), November, Today, null, []))).IsSuccess.ShouldBeTrue();
        var before = await StateAsync(owner);

        (await Set(owner, loan, Pln(300m), December)).ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2025-12");
        (await Set(owner, loan, Pln(1m), new YearMonth(2025, 10))).ShouldFailWith(BudgetErrorCodes.PlanMonthsInvalid, ErrorKind.Validation);
        (await Set(owner, loan, Money.From(1m, Currency.Eur), January)).ShouldFailWith(BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        (await Set(owner, closed, Pln(1m), January)).ShouldFailWith(BudgetErrorCodes.LoanClosed, ErrorKind.BusinessRule);
        (await Set(owner, Guid.CreateVersion7(), Pln(1m), January)).ShouldFailWith(BudgetErrorCodes.LoanNotFound, ErrorKind.NotFound);
        (await SendAsync<ReverseEntryHandler, ReverseEntry>(owner, new ReverseEntry(Guid.CreateVersion7(), loan, Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.EntryHasDependents, ErrorKind.BusinessRule);
        var schedule = before.Journal.OfType<RepaymentPlanChanged>().Single();
        (await SendAsync<ReverseEntryHandler, ReverseEntry>(owner, new ReverseEntry(Guid.CreateVersion7(), schedule.Id, Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2025-11");

        var after = await StateAsync(owner);
        after.Version.ShouldBe(before.Version);
        after.Journal.Count.ShouldBe(before.Journal.Count);
    }

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private Task<Result> Set(OwnerId owner, Guid loan, Money amount, YearMonth from) =>
        SendAsync<SetRepaymentPlanHandler, SetRepaymentPlan>(owner, new SetRepaymentPlan(Guid.CreateVersion7(), loan, amount, from, Today, null, []));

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

    private async Task DepositAsync(OwnerId owner, Guid bucket, decimal amount, DateOnly on) =>
        (await SendAsync<AddDepositHandler, AddDeposit>(owner, new AddDeposit(Guid.CreateVersion7(), Pln(amount), on, bucket, null, null, []))).IsSuccess.ShouldBeTrue();

    private async Task<Result> SendAsync<THandler, TCommand>(OwnerId owner, TCommand command)
        where THandler : Mediator.ICommandHandler<TCommand, Result>
        where TCommand : Mediator.ICommand<Result>
    {
        await using var scope = fixture.ScopeFor(owner);
        return await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(command, Cancellation);
    }

    private async Task<IReadOnlyList<LoanDto>> LoansAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return (await ActivatorUtilities.CreateInstance<GetLoansHandler>(scope.ServiceProvider).Handle(new GetLoans(), Cancellation)).Value;
    }

    private async Task<BudgetSnapshot> StateAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return (await scope.ServiceProvider.GetRequiredService<BudgetStateLoader>().LoadAsync(Cancellation)).Value;
    }
}
