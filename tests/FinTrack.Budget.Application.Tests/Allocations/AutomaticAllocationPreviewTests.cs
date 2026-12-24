using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Application.Tests.Allocations;

/// <summary>
/// <c>PreviewAllocation</c> with <c>mode = Automatic</c> (plan 2 C15): scenario rows 17 and 18, the owner's fixed lines before the planned
/// ones, which buckets take part, the rooms, the ask and its answer, and the limit of 50 lines. What a policy preselects is in
/// <see cref="RemainderPreviewTests"/>. Today is 15 January 2026 (Warsaw).
/// </summary>
public class AutomaticAllocationPreviewTests
{
    private static readonly YearMonth November = new(2025, 11);
    private static readonly YearMonth December = new(2025, 12);
    private static readonly YearMonth January = new(2026, 1);

    private readonly ReadScenario scenario = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Row17_PaysCarsShortfall_ThenTheLoansOldestFirst_AndTheConfirmedLinesAreOneGroup_ThenRow18RepaysTheDebtAtEqualPriority()
    {
        // As rows 1 to 16 leave it: Car's plan of 500 since November, skipped in January, paid 500 and 300, so 200 is a shortfall; two
        // loans of Cushion with 750 and 250 still outstanding; Car limited to 5 000.
        var cushion = scenario.Savings("Cushion");
        var car = scenario.Savings("Car");
        scenario.Opening(cushion, 10_000m, daysAgo: 75);
        scenario.Opening(car, 2_000m, daysAgo: 75);
        var plan = scenario.Plan(car, 500m, November, daysAgo: 70);
        scenario.Deposit(car, 500m, daysAgo: 61, plan: plan.PlanId);
        scenario.Deposit(car, 300m, daysAgo: 31, plan: plan.PlanId);
        scenario.Pause(plan, January, January, PauseMode.Skip, daysAgo: 0);
        var older = scenario.Borrow(cushion, 1_500m, daysAgo: 36);
        var newer = scenario.Borrow(cushion, 500m, daysAgo: 5);
        scenario.Repay(older, 750m);
        scenario.Repay(newer, 250m);
        scenario.Limit(car, 5_000m, daysAgo: 0);
        scenario.Prioritise(car, 1);
        scenario.Prioritise(cushion, 2);

        var preview = await Automatic(1_000m);

        preview.Lines.ShouldBe([PlanLine(plan, 200m), LoanLine(older, 750m), LoanLine(newer, 50m)]);
        (preview.Amount, preview.Remainder).ShouldBe((Pln(1_000m), Pln(0m)));
        preview.Ask.ShouldBeNull();
        preview.Preselected.ShouldBeNull();

        var commit = await Confirm(preview);
        commit.Select(entry => entry.GetType()).ShouldBe([typeof(Deposit), typeof(Repayment), typeof(Repayment)]);
        commit.Select(entry => entry.GroupId).Distinct().ShouldHaveSingleItem().ShouldNotBeNull();
        scenario.Store.Journal.AddRange(commit);

        // Row 18: 200 is left of the newer loan, and Car has nothing due.
        scenario.Prioritise(cushion, 1);
        var second = await Automatic(100m);

        second.Lines.ShouldBe([LoanLine(newer, 100m)]);
        second.Remainder.ShouldBe(Pln(0m));
        second.Ask.ShouldBeNull();
    }

    [Fact]
    public async Task AtEqualPriority_ALoanGoesBeforeTheDueOfAnotherBucket()
    {
        var (car, cushion) = CarAndCushion();
        var plan = scenario.Plan(car, 500m, January);
        var loan = scenario.Borrow(cushion, 300m, daysAgo: 20);

        (await Automatic(100m)).Lines.ShouldBe([LoanLine(loan, 100m)]);
        (await Automatic(400m)).Lines.ShouldBe([LoanLine(loan, 300m), PlanLine(plan, 100m)]);
    }

    [Fact]
    public async Task TheOwnersFixedLines_AreFilledFirst_AndTheirTargetsAreNeverAddedTo()
    {
        var (car, cushion) = CarAndCushion();
        scenario.Prioritise(cushion, 2);
        var plan = scenario.Plan(car, 100m, December);
        var other = scenario.Plan(car, 40m, January);
        var fixedLoan = scenario.Borrow(cushion, 300m, daysAgo: 20);
        var loan = scenario.Borrow(cushion, 50m, daysAgo: 10);

        // The plan has 200 due, but the owner gives it 30; the loan line asks more than is outstanding.
        var preview = await Automatic(1_000m, [new(Pln(400m), LoanId: fixedLoan.Id), new(Pln(30m), PlanId: plan.Id)]);

        preview.Lines.ShouldBe(
        [
            new AllocationPreviewLineDto(null, fixedLoan.Id, null, null, Pln(400m), Pln(300m), AllocationCap.LoanOutstanding),
            PlanLine(plan, 30m),
            PlanLine(other, 40m),
            LoanLine(loan, 50m),
        ]);
        preview.Remainder.ShouldBe(Pln(580m));
    }

    [Fact]
    public async Task ALineToAllLoansOfABucket_FixesEachOfThem()
    {
        var (car, cushion) = CarAndCushion();
        scenario.Deposit(car, 100m, daysAgo: 40);
        scenario.Borrow(cushion, 300m, daysAgo: 20);
        scenario.Borrow(cushion, 100m, daysAgo: 20);
        var carLoan = scenario.Borrow(car, 10m, daysAgo: 20);

        var preview = await Automatic(500m, [new(Pln(200m), LoansOfBucketId: cushion.Id)]);

        preview.Lines.Count.ShouldBe(2);
        (preview.Lines[0].LoansOfBucketId, preview.Lines[0].Proposed, preview.Lines[0].Loans!.Count).ShouldBe((cushion.Id, Pln(200m), 2));
        preview.Lines[1].ShouldBe(LoanLine(carLoan, 10m));
        preview.Remainder.ShouldBe(Pln(290m));
    }

    [Fact]
    public async Task AFixedDeposit_UsesItsBucketsRoom_AndLeavesThePlansToThePlanner()
    {
        var (car, _) = CarAndCushion();
        scenario.Limit(car, 100m, daysAgo: 85);
        var plan = scenario.Plan(car, 80m, January, daysAgo: 70);

        var preview = await Automatic(500m, [new(Pln(60m), BucketId: car.Id)]);

        preview.Lines.ShouldBe([new AllocationPreviewLineDto(null, null, car.Id, null, Pln(60m), Pln(60m), null), PlanLine(plan, 40m)]);
        preview.Remainder.ShouldBe(Pln(400m));
    }

    [Fact]
    public async Task ATieThePaymentCannotCover_IsAsked_AndItsAnswerIsFixedLinesThatUseUpThePayment()
    {
        var (car, cushion) = CarAndCushion();
        var carPlan = scenario.Plan(car, 100m, December);
        var cushionPlan = scenario.Plan(cushion, 80m, January);

        var preview = await Automatic(200m);

        preview.Lines.ShouldBe([PlanLine(carPlan, 100m)]);
        preview.Remainder.ShouldBe(Pln(100m));
        var ask = preview.Ask.ShouldNotBeNull();
        (ask.Priority, ask.Stage).ShouldBe((1, AllocationStage.Due));
        ask.Targets.ShouldBe([new AllocationAskTargetDto(carPlan.Id, null, car.Id, Pln(100m)), new AllocationAskTargetDto(cushionPlan.Id, null, cushion.Id, Pln(80m))]);

        // Cushion first: it takes 80 of the remainder and Car's line, which keeps its 100 and its place, the other 20.
        var answered = await Automatic(200m, [new(Pln(120m), PlanId: carPlan.Id), new(Pln(80m), PlanId: cushionPlan.Id)]);

        answered.Lines.Select(line => (line.PlanId, line.Proposed)).ShouldBe([(carPlan.Id, Pln(120m)), (cushionPlan.Id, Pln(80m))]);
        answered.Remainder.ShouldBe(Pln(0m));
        answered.Ask.ShouldBeNull();

        // Car first: the remainder goes to its line, and Cushion, which gets nothing, has none.
        var carFirst = await Automatic(200m, [new(Pln(200m), PlanId: carPlan.Id)]);

        carFirst.Lines.Select(line => (line.PlanId, line.Proposed)).ShouldBe([(carPlan.Id, Pln(200m))]);
        carFirst.Remainder.ShouldBe(Pln(0m));
        carFirst.Ask.ShouldBeNull();
    }

    [Fact]
    public async Task ATieOfLoans_NamesTheLoansAndTheirLenders()
    {
        var (car, cushion) = CarAndCushion();
        scenario.Deposit(car, 100m, daysAgo: 40);
        var first = scenario.Borrow(car, 60m, daysAgo: 20);
        var second = scenario.Borrow(cushion, 70m, daysAgo: 10);

        var preview = await Automatic(100m);

        preview.Lines.ShouldBeEmpty();
        preview.Ask!.Stage.ShouldBe(AllocationStage.Loan);
        preview.Ask.Targets.ShouldBe([new AllocationAskTargetDto(null, first.Id, car.Id, Pln(60m)), new AllocationAskTargetDto(null, second.Id, cushion.Id, Pln(70m))]);
    }

    [Fact]
    public async Task TheSource_TakesNoPart_NeitherItsPlansNorItsLoans_AlsoWhenItIsUnallocated()
    {
        var (car, cushion) = CarAndCushion();
        scenario.Plan(cushion, 100m, January);
        scenario.Borrow(cushion, 50m, daysAgo: 10);
        var plan = scenario.Plan(car, 70m, January);

        (await Automatic(200m, fromBucket: cushion.Id)).Lines.ShouldBe([PlanLine(plan, 70m)]);

        var unallocated = scenario.Unallocated(Currency.Pln);
        scenario.Prioritise(unallocated, 1);
        scenario.Deposit(unallocated, 200m);
        scenario.Policy(Domain.Settings.RemainderPolicy.ExtraDeposit);
        scenario.Prioritise(car, 2);
        scenario.Prioritise(cushion, 3);
        var preview = (await Preview(new(Pln(200m), [], FromUnallocated: Currency.Pln, Mode: AllocationMode.Automatic))).Value;
        preview.Lines[0].ShouldBe(PlanLine(plan, 70m));
        // The policy skips the source too, though its priority is the best.
        (await Preview(new(Pln(200m), [new(Pln(50m), PlanId: plan.Id)], FromUnallocated: Currency.Pln))).Value.Preselected!.BucketId.ShouldBe(car.Id);
    }

    [Fact]
    public async Task BucketsOfAnotherCurrency_ArchivedOnes_AndOnesWithoutAPriority_TakeNoPart()
    {
        var (car, _) = CarAndCushion();
        var plan = scenario.Plan(car, 70m, January);
        var euro = scenario.Savings("Euro", Currency.Eur);
        var old = scenario.Savings("Old", status: BucketStatus.Archived);
        var plain = scenario.Savings("Plain");
        scenario.Prioritise(euro, 1);
        scenario.Prioritise(old, 1);
        scenario.Plan(euro, 100m, January);
        scenario.Plan(old, 100m, December);
        scenario.Plan(plain, 100m, December);

        var preview = await Automatic(1_000m);

        preview.Lines.ShouldBe([PlanLine(plan, 70m)]);
        preview.Remainder.ShouldBe(Pln(930m));
        preview.Ask.ShouldBeNull();
    }

    [Fact]
    public async Task AnInvestmentBucket_TakesPartThroughItsPlans_AndUnallocated_WhichHasNone_AddsNothing()
    {
        var shares = scenario.Investment("Shares", Currency.Pln);
        var unallocated = scenario.Unallocated(Currency.Pln);
        scenario.Prioritise(shares, 3);
        scenario.Prioritise(unallocated, 1);
        var plan = scenario.Plan(shares, 100m, December);

        var preview = await Automatic(1_000m);

        preview.Lines.ShouldBe([PlanLine(plan, 200m)]);
        preview.Remainder.ShouldBe(Pln(800m));
    }

    [Fact]
    public async Task AStoredPriorityOutside1To99_IsOrderedByItsValue()
    {
        var (car, cushion) = CarAndCushion();
        scenario.Prioritise(car, 1_000);
        scenario.Prioritise(cushion, -3);
        var carPlan = scenario.Plan(car, 70m, January);
        var cushionPlan = scenario.Plan(cushion, 80m, January);

        (await Automatic(100m)).Lines.ShouldBe([PlanLine(cushionPlan, 80m), PlanLine(carPlan, 20m)]);
    }

    [Fact]
    public async Task FixedAndPlannedLinesTogether_AreAtMostFifty_AndTheRestStaysInTheRemainder()
    {
        var (car, cushion) = CarAndCushion();
        var plan = scenario.Plan(car, 5m, January);
        for (var index = 0; index < 60; index++)
        {
            scenario.Borrow(cushion, 1m, daysAgo: 20);
        }

        var preview = await Automatic(1_000m, [new(Pln(10m), BucketId: car.Id), new(Pln(5m), PlanId: plan.Id)]);

        preview.Lines.Count.ShouldBe(PreviewAllocation.MaxLines);
        preview.Lines.Count(line => line.LoanId is not null).ShouldBe(48);
        preview.Remainder.ShouldBe(Pln(1_000m - 15m - 48m));
        (await Confirm(preview, preview.Lines.Sum(line => line.Proposed.Amount))).Count.ShouldBe(50);
    }

    [Fact]
    public async Task WithoutAnyPriority_OrWithThePaymentUsedUp_NothingIsPlanned()
    {
        var car = scenario.Savings("Car");
        scenario.Plan(car, 100m, December);

        var nothing = await Automatic(50m);
        nothing.Lines.ShouldBeEmpty();
        nothing.Remainder.ShouldBe(Pln(50m));

        scenario.Prioritise(car, 1);
        (await Automatic(50m, [new(Pln(50m), BucketId: car.Id)])).Lines.ShouldHaveSingleItem().BucketId.ShouldBe(car.Id);
    }

    [Fact]
    public async Task ManualMode_PlansNothing_AndTheRulesHoldInBothModes()
    {
        var (car, cushion) = CarAndCushion();
        scenario.Plan(car, 100m, December);

        var manual = (await Preview(new(Pln(50m), [new(Pln(10m), BucketId: car.Id)]))).Value;
        manual.Lines.ShouldHaveSingleItem();
        manual.Remainder.ShouldBe(Pln(40m));
        (manual.Ask, manual.Preselected).ShouldBe((null, null));

        (await Preview(new(Pln(0m), [], Mode: AllocationMode.Automatic))).ShouldFailWith(ErrorCodes.MoneyAmountNotPositive, ErrorKind.Validation);
        (await Preview(new(Pln(10_000m), [], FromBucketId: cushion.Id, Mode: AllocationMode.Automatic))).ShouldFailWith(BudgetErrorCodes.BucketInsufficientFunds, ErrorKind.BusinessRule);
        (await Preview(new(Pln(1m), [], FromBucketId: Guid.CreateVersion7(), Mode: AllocationMode.Automatic))).ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    // Two savings buckets of priority 1, Cushion holding 1 000.
    private (Bucket Car, Bucket Cushion) CarAndCushion()
    {
        var car = scenario.Savings("Car");
        var cushion = scenario.Savings("Cushion");
        scenario.Prioritise(car, 1);
        scenario.Prioritise(cushion, 1);
        scenario.Deposit(cushion, 1_000m, daysAgo: 60);
        return (car, cushion);
    }

    private async Task<AllocationPreviewDto> Automatic(decimal amount, IReadOnlyList<PreviewAllocationLine>? lines = null, Guid? fromBucket = null) =>
        (await Preview(new(Pln(amount), lines ?? [], fromBucket, Mode: AllocationMode.Automatic))).Value;

    private Task<Result<AllocationPreviewDto>> Preview(PreviewAllocation query)
    {
        new PreviewAllocationValidator().Validate(query).IsValid.ShouldBeTrue();
        return new PreviewAllocationHandler(scenario.Loader, scenario.Clock).Handle(query, Cancellation).AsTask();
    }

    // Confirms every proposed line as it is, and returns the entries written.
    private async Task<List<JournalEntry>> Confirm(AllocationPreviewDto preview, decimal? amount = null)
    {
        var command = new AllocatePayment(
            Guid.CreateVersion7(),
            amount is { } sum ? Pln(sum) : preview.Amount,
            ReadScenario.Today,
            [.. preview.Lines.Select(line => new AllocationLine(Guid.CreateVersion7(), line.Proposed, line.PlanId, line.LoanId, line.BucketId, line.Unallocated))],
            null,
            null,
            null,
            []);
        new AllocatePaymentValidator().Validate(command).IsValid.ShouldBeTrue();
        var written = await new AllocatePaymentHandler(new JournalWriter(scenario.Loader, scenario.Ledger, new FakeOwnerContext(), scenario.Clock)).Handle(command, Cancellation);

        written.IsSuccess.ShouldBeTrue();
        return [.. scenario.Ledger.Commits.ShouldHaveSingleItem().Appends.Cast<JournalEntry>()];
    }

    private static AllocationPreviewLineDto PlanLine(PlanCreated plan, decimal amount) => new(plan.Id, null, null, null, Pln(amount), Pln(amount), null);

    private static AllocationPreviewLineDto LoanLine(Borrow loan, decimal amount) => new(null, loan.Id, null, null, Pln(amount), Pln(amount), null);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
