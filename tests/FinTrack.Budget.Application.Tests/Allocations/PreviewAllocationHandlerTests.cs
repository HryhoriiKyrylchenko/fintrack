using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Application.Tests.Allocations;

/// <summary>
/// <c>PreviewAllocation</c> (plan 1b B16) against an in-memory journal: the caps from the state (a plan's due, a loan's outstanding
/// principal, a bucket's room under its limit today, shared in order), the reason for each, the remainder, every rule and its order,
/// a source that does not hold the payment, and that nothing is written. Today is 15 January 2026 (Warsaw).
/// </summary>
public class PreviewAllocationHandlerTests
{
    private static readonly YearMonth November = new(2025, 11);
    private static readonly YearMonth December = new(2025, 12);

    private readonly ReadScenario scenario = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThePreparedScenario_CapsThePlanAtItsDue_AndLeavesTheRestAsTheRemainder()
    {
        // Rows 4 to 12 of the phase's verification: Car's plan of 500 since November, paid 500 and 300, so 700 is due; a loan of 1 500
        // from Cushion with 400 repaid, so 1 100 is outstanding; 2 000 of new money for the plan (800) and the loan (1 000).
        var car = scenario.Savings("Car");
        var cushion = scenario.Savings("Cushion");
        var plan = scenario.Plan(car, 500m, November);
        scenario.Deposit(car, 500m, daysAgo: 60, plan: plan.PlanId);
        scenario.Deposit(car, 300m, daysAgo: 30, plan: plan.PlanId);
        scenario.Deposit(cushion, 10_000m, daysAgo: 70);
        var loan = scenario.Borrow(cushion, 1500m, daysAgo: 40);
        scenario.Repay(loan, 400m);

        var preview = (await Preview(new PreviewAllocation(Pln(2000m), [new(Pln(800m), PlanId: plan.Id), new(Pln(1000m), LoanId: loan.Id)]))).Value;

        preview.Amount.ShouldBe(Pln(2000m));
        preview.Lines.ShouldBe(
        [
            new AllocationPreviewLineDto(plan.Id, null, null, null, Pln(800m), Pln(700m), AllocationCap.PlanDue),
            new AllocationPreviewLineDto(null, loan.Id, null, null, Pln(1000m), Pln(1000m), null),
        ]);
        preview.Remainder.ShouldBe(Pln(300m));
    }

    [Fact]
    public async Task ALoanLine_IsCappedAtTheOutstandingPrincipal()
    {
        var cushion = scenario.Savings("Cushion");
        scenario.Deposit(cushion, 500m, daysAgo: 20);
        var loan = scenario.Borrow(cushion, 300m, daysAgo: 10);
        scenario.Repay(loan, 100m);

        var preview = (await Preview(new PreviewAllocation(Pln(250m), [new(Pln(250m), LoanId: loan.Id)]))).Value;

        preview.Lines.ShouldHaveSingleItem().Proposed.ShouldBe(Pln(200m));
        preview.Lines[0].CappedBy.ShouldBe(AllocationCap.LoanOutstanding);
        preview.Remainder.ShouldBe(Pln(50m));
    }

    [Fact]
    public async Task TheRoomUnderALimitToday_IsSharedByThePlanAndBucketLinesOfOneBucket_InOrder_AndALoanLineUsesNone()
    {
        // Car holds 900 under a limit of 1 000 (set before its plan of 400 from December accrued anything), so 100 is free today.
        var car = scenario.Savings("Car");
        var cushion = scenario.Savings("Cushion");
        scenario.Limit(car, 1000m, daysAgo: 85);
        scenario.Deposit(car, 900m, daysAgo: 80);
        var plan = scenario.Plan(car, 400m, December, daysAgo: 70);
        scenario.Deposit(cushion, 100m, daysAgo: 60);
        var loan = scenario.Borrow(car, 50m, daysAgo: 5);

        var preview = (await Preview(new PreviewAllocation(Pln(500m),
        [
            new(Pln(60m), PlanId: plan.Id),
            new(Pln(60m), BucketId: car.Id),
            new(Pln(50m), LoanId: loan.Id),
            new(Pln(60m), BucketId: cushion.Id),
        ]))).Value;

        preview.Lines.Select(line => (line.Proposed, line.CappedBy)).ShouldBe(
            [(Pln(60m), (AllocationCap?)null), (Pln(40m), AllocationCap.LimitRoom), (Pln(50m), null), (Pln(60m), null)]);
        preview.Remainder.ShouldBe(Pln(290m));
    }

    [Fact]
    public async Task ABucketAboveItsLimit_HasNoRoom_AndALineAfterThePaymentIsUsedUp_GetsNothing()
    {
        var car = scenario.Savings("Car");
        var trip = scenario.Savings("Trip");
        scenario.Deposit(car, 300m, daysAgo: 20);
        scenario.Limit(car, 200m, daysAgo: 10);

        var preview = (await Preview(new PreviewAllocation(Pln(100m),
            [new(Pln(10m), BucketId: car.Id), new(Pln(100m), BucketId: trip.Id), new(Pln(5m), Unallocated: Currency.Pln)]))).Value;

        preview.Lines.Select(line => (line.Proposed, line.CappedBy)).ShouldBe(
            [(Pln(0m), (AllocationCap?)AllocationCap.LimitRoom), (Pln(100m), null), (Pln(0m), AllocationCap.PaymentUsedUp)]);
        preview.Remainder.ShouldBe(Pln(0m));
    }

    [Fact]
    public async Task TheSameRequest_GivesTheSameAnswer_AndNothingIsWritten()
    {
        var car = scenario.Savings("Car");
        var plan = scenario.Plan(car, 500m, November);
        var query = new PreviewAllocation(Pln(1000m), [new(Pln(2000m), PlanId: plan.Id), new(Pln(5m), Unallocated: Currency.Pln)]);

        var first = (await Preview(query)).Value;
        var second = (await Preview(query)).Value;

        second.Amount.ShouldBe(first.Amount);
        second.Lines.ShouldBe(first.Lines);
        second.Remainder.ShouldBe(first.Remainder);
        first.Lines[0].CappedBy.ShouldBe(AllocationCap.PaymentUsedUp);
        scenario.Ledger.Commits.ShouldBeEmpty();
        scenario.Log.Calls.ShouldNotContain("commit");
    }

    [Fact]
    public async Task FromASavingsSource_ThatDoesNotHoldThePaymentToday_IsInsufficientFunds_WithToday()
    {
        var cushion = scenario.Savings("Cushion");
        var trip = scenario.Savings("Trip");
        scenario.Deposit(cushion, 100m, daysAgo: 5);

        (await Preview(new PreviewAllocation(Pln(100m), [new(Pln(100m), BucketId: trip.Id)], FromBucketId: cushion.Id))).IsSuccess.ShouldBeTrue();
        (await Preview(new PreviewAllocation(Pln(100.01m), [new(Pln(100m), BucketId: trip.Id)], FromBucketId: cushion.Id)))
            .ShouldFailWith(BudgetErrorCodes.BucketInsufficientFunds, ErrorKind.BusinessRule).Parameters["date"].ShouldBe("2026-01-15");
        (await Preview(new PreviewAllocation(Pln(1m), [new(Pln(1m), BucketId: trip.Id)], FromUnallocated: Currency.Pln)))
            .ShouldFailWith(BudgetErrorCodes.BucketInsufficientFunds, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task FromUnallocated_ThatHoldsThePayment_IsProposed_AndAnInvestmentSourceNeverLacks()
    {
        var unallocated = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
        scenario.Store.Buckets.Add(unallocated);
        scenario.Deposit(unallocated, 50m, daysAgo: 2);
        var trip = scenario.Savings("Trip");
        var shares = StoredBuckets.Of(Guid.CreateVersion7(), "Shares", Currency.Pln, FakeClock.DefaultStart, BucketStatus.Active, BucketKind.Investment, InvestmentProfile.Crypto, BucketSystemRole.None);
        scenario.Store.Buckets.Add(shares);

        (await Preview(new PreviewAllocation(Pln(50m), [new(Pln(30m), BucketId: trip.Id)], FromUnallocated: Currency.Pln))).Value.Remainder.ShouldBe(Pln(20m));
        (await Preview(new PreviewAllocation(Pln(50m), [new(Pln(30m), BucketId: trip.Id)], FromBucketId: unallocated.Id))).IsSuccess.ShouldBeTrue();
        (await Preview(new PreviewAllocation(Pln(500m), [new(Pln(30m), BucketId: trip.Id)], FromBucketId: shares.Id))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task EveryRule_FailsWithItsCode_InTheRulesOrder()
    {
        var car = scenario.Savings("Car");
        var old = scenario.Savings("Old", status: BucketStatus.Archived);
        var euro = scenario.Savings("Euro", Currency.Eur);
        var cushion = scenario.Savings("Cushion");
        scenario.Deposit(cushion, 1000m, daysAgo: 30);
        var plan = scenario.Plan(car, 100m, December);
        var reversedPlan = scenario.Plan(car, 100m, December);
        scenario.Reverse(reversedPlan);
        var loan = scenario.Borrow(cushion, 100m, daysAgo: 20);
        var closed = scenario.Borrow(cushion, 10m, daysAgo: 20);
        scenario.Repay(closed, 10m);
        var euroPlan = scenario.Plan(euro, 5m, December);

        async Task<AppError> Fails(PreviewAllocation query, string code, ErrorKind kind) => (await Preview(query)).ShouldFailWith(code, kind);

        // The request alone: amounts, currencies, duplicates (a plan and its bucket are two targets).
        await Fails(new(Pln(0m), [new(Pln(1m), BucketId: Guid.CreateVersion7())]), ErrorCodes.MoneyAmountNotPositive, ErrorKind.Validation);
        await Fails(new(Pln(10m), [new(Pln(0m), BucketId: Guid.CreateVersion7())]), ErrorCodes.MoneyAmountNotPositive, ErrorKind.Validation);
        await Fails(new(Pln(10m), [new(Money.From(1m, Currency.Eur), BucketId: Guid.CreateVersion7()), new(Pln(1m), PlanId: plan.Id), new(Pln(1m), PlanId: plan.Id)]),
            BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), PlanId: plan.Id), new(Pln(1m), PlanId: plan.Id)], FromBucketId: Guid.CreateVersion7()), BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        await Fails(new(Pln(10m), [new(Pln(1m), LoanId: loan.Id), new(Pln(2m), LoanId: loan.Id)]), BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        await Fails(new(Pln(10m), [new(Pln(1m), BucketId: car.Id), new(Pln(2m), BucketId: car.Id)]), BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        await Fails(new(Pln(10m), [new(Pln(1m), Unallocated: Currency.Pln), new(Pln(2m), Unallocated: Currency.Pln)]), BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        (await Preview(new(Pln(10m), [new(Pln(1m), PlanId: plan.Id), new(Pln(1m), BucketId: car.Id)]))).IsSuccess.ShouldBeTrue();

        // The source, before the lines.
        await Fails(new(Pln(10m), [new(Pln(1m), PlanId: Guid.CreateVersion7())], FromBucketId: Guid.CreateVersion7()), BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        await Fails(new(Pln(10m), [new(Pln(1m), PlanId: Guid.CreateVersion7())], FromBucketId: old.Id), BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), PlanId: Guid.CreateVersion7())], FromBucketId: euro.Id), BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), PlanId: Guid.CreateVersion7())], FromUnallocated: Currency.Eur), BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);

        // Each line in order, then the first failing line wins.
        await Fails(new(Pln(10m), [new(Pln(1m), PlanId: reversedPlan.Id)]), BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        await Fails(new(Pln(10m), [new(Pln(1m), LoanId: Guid.CreateVersion7())]), BudgetErrorCodes.LoanNotFound, ErrorKind.NotFound);
        await Fails(new(Pln(10m), [new(Pln(1m), LoanId: closed.Id)]), BudgetErrorCodes.LoanClosed, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), BucketId: Guid.CreateVersion7())]), BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        await Fails(new(Pln(10m), [new(Pln(1m), BucketId: old.Id)]), BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), BucketId: euro.Id)]), BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), PlanId: euroPlan.Id)]), BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), Unallocated: Currency.Eur)]), BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), LoanId: loan.Id)], FromBucketId: cushion.Id), BudgetErrorCodes.RepaymentFromLender, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), BucketId: cushion.Id)], FromBucketId: cushion.Id), BudgetErrorCodes.TransferSameBucket, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), PlanId: plan.Id)], FromBucketId: car.Id), BudgetErrorCodes.TransferSameBucket, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), Unallocated: Currency.Pln)], FromUnallocated: Currency.Pln), BudgetErrorCodes.TransferSameBucket, ErrorKind.BusinessRule);
        await Fails(new(Pln(10m), [new(Pln(1m), BucketId: car.Id), new(Pln(1m), LoanId: closed.Id), new(Pln(1m), PlanId: reversedPlan.Id)]), BudgetErrorCodes.LoanClosed, ErrorKind.BusinessRule);

        // Funds come last.
        await Fails(new(Pln(2000m), [new(Pln(1m), BucketId: car.Id)], FromBucketId: cushion.Id), BudgetErrorCodes.BucketInsufficientFunds, ErrorKind.BusinessRule);
        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task UnallocatedNamedByItsIdAndByItsCurrency_IsOneTarget_NamedTwice()
    {
        var unallocated = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
        scenario.Store.Buckets.Add(unallocated);
        var car = scenario.Savings("Car");

        (await Preview(new(Pln(2m), [new(Pln(1m), BucketId: unallocated.Id), new(Pln(1m), Unallocated: Currency.Pln)])))
            .ShouldFailWith(BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        (await Preview(new(Pln(2m), [new(Pln(1m), Unallocated: Currency.Pln), new(Pln(1m), BucketId: unallocated.Id)], FromBucketId: Guid.CreateVersion7())))
            .ShouldFailWith(BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        (await Preview(new(Pln(2m), [new(Pln(1m), BucketId: unallocated.Id), new(Pln(1m), Unallocated: Currency.Eur)])))
            .ShouldFailWith(BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        (await Preview(new(Pln(2m), [new(Pln(1m), BucketId: unallocated.Id), new(Pln(1m), BucketId: car.Id)]))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task AnUnallocatedSource_AndALineToItsBucketByID_AreTheSameBucket()
    {
        var unallocated = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
        scenario.Store.Buckets.Add(unallocated);

        (await Preview(new(Pln(1m), [new(Pln(1m), BucketId: unallocated.Id)], FromUnallocated: Currency.Pln)))
            .ShouldFailWith(BudgetErrorCodes.TransferSameBucket, ErrorKind.BusinessRule);
        (await Preview(new(Pln(1m), [new(Pln(1m), Unallocated: Currency.Pln)], FromBucketId: unallocated.Id)))
            .ShouldFailWith(BudgetErrorCodes.TransferSameBucket, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task WithoutSettings_ThePreviewIsSettingsNotFound()
    {
        scenario.Store.Settings = null;

        (await Preview(new(Pln(0m), [new(Pln(1m), BucketId: Guid.CreateVersion7())]))).ShouldFailWith(BudgetErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task OneNonPositiveLine_AmongPositiveOnes_IsRefused()
    {
        var car = scenario.Savings("Car");
        var trip = scenario.Savings("Trip");

        (await Preview(new(Pln(10m), [new(Pln(5m), BucketId: car.Id), new(Pln(0m), BucketId: trip.Id)])))
            .ShouldFailWith(ErrorCodes.MoneyAmountNotPositive, ErrorKind.Validation);
    }

    [Fact]
    public async Task LinesForDifferentPlans_AndForDifferentLoans_AreNotDuplicates()
    {
        var car = scenario.Savings("Car");
        var trip = scenario.Savings("Trip");
        var cushion = scenario.Savings("Cushion");
        var carPlan = scenario.Plan(car, 100m, December);
        var tripPlan = scenario.Plan(trip, 100m, December);
        scenario.Deposit(cushion, 1000m, daysAgo: 30);
        var first = scenario.Borrow(cushion, 100m, daysAgo: 20);
        var second = scenario.Borrow(cushion, 50m, daysAgo: 20);

        var preview = (await Preview(new(Pln(40m),
        [
            new(Pln(10m), PlanId: carPlan.Id),
            new(Pln(10m), PlanId: tripPlan.Id),
            new(Pln(10m), LoanId: first.Id),
            new(Pln(10m), LoanId: second.Id),
        ]))).Value;

        preview.Lines.Select(line => line.Proposed).ShouldBe([Pln(10m), Pln(10m), Pln(10m), Pln(10m)]);
    }

    [Fact]
    public async Task ALoanLine_InAnotherCurrencyThanTheLoan_IsACurrencyMismatch()
    {
        var cushion = scenario.Savings("Cushion");
        scenario.Deposit(cushion, 500m, daysAgo: 20);
        var loan = scenario.Borrow(cushion, 300m, daysAgo: 10);
        var euros = Money.From(10m, Currency.Eur);

        (await Preview(new(euros, [new(euros, LoanId: loan.Id)]))).ShouldFailWith(BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
    }

    private Task<Result<AllocationPreviewDto>> Preview(PreviewAllocation query) =>
        new PreviewAllocationHandler(scenario.Loader, scenario.Clock).Handle(query, Cancellation).AsTask();

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
