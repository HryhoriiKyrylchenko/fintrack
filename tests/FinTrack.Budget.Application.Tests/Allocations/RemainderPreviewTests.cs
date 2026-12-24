using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Application.Tests.Allocations;

/// <summary>
/// What a preview preselects for the rest of a payment (plan 2 C14), in both modes: each policy's target and cap after the lines, and
/// that the lines and the remainder stay as they are. Today is 15 January 2026 (Warsaw).
/// </summary>
public class RemainderPreviewTests
{
    private static readonly YearMonth December = new(2025, 12);
    private static readonly YearMonth January = new(2026, 1);

    private readonly ReadScenario scenario = new();
    private readonly Bucket car;
    private readonly Bucket cushion;

    public RemainderPreviewTests()
    {
        car = scenario.Savings("Car");
        cushion = scenario.Savings("Cushion");
        scenario.Prioritise(car, 1);
        scenario.Prioritise(cushion, 2);
        scenario.Deposit(cushion, 1_000m, daysAgo: 60);
    }

    [Fact]
    public async Task ExtraDeposit_NamesTheBestPriorityWithRoomAfterTheLines_InBothModes()
    {
        scenario.Policy(RemainderPolicy.ExtraDeposit);
        scenario.Limit(car, 100m, daysAgo: 85);
        var plan = scenario.Plan(car, 60m, January, daysAgo: 70);

        var automatic = await Preview(200m, AllocationMode.Automatic);
        automatic.Lines.ShouldHaveSingleItem().Proposed.ShouldBe(Pln(60m));
        automatic.Remainder.ShouldBe(Pln(140m));
        automatic.Preselected.ShouldBe(new AllocationPreselectedDto(null, null, car.Id, Pln(40m)));

        // By hand: a deposit and a plan line fill Car, so the next bucket is named.
        var manual = await Preview(200m, AllocationMode.Manual, new PreviewAllocationLine(Pln(60m), PlanId: plan.Id), new PreviewAllocationLine(Pln(40m), BucketId: car.Id));
        manual.Remainder.ShouldBe(Pln(100m));
        manual.Preselected.ShouldBe(new AllocationPreselectedDto(null, null, cushion.Id, Pln(100m)));
    }

    [Fact]
    public async Task RepayLoan_NamesTheOldestLoanStillOpenAfterTheLines_WhateverItsLendersPriority()
    {
        scenario.Policy(RemainderPolicy.RepayLoan);
        scenario.Prioritise(cushion, null);
        var older = scenario.Borrow(cushion, 100m, daysAgo: 20);
        var newer = scenario.Borrow(cushion, 70m, daysAgo: 10);

        (await Preview(300m, AllocationMode.Automatic)).Preselected.ShouldBe(new AllocationPreselectedDto(null, older.Id, null, Pln(100m)));
        // A line that repays part of it leaves the rest of the same loan: the amount is added to that line.
        (await Preview(300m, AllocationMode.Manual, new PreviewAllocationLine(Pln(30m), LoanId: older.Id))).Preselected.ShouldBe(new AllocationPreselectedDto(null, older.Id, null, Pln(70m)));
        (await Preview(300m, AllocationMode.Manual, new PreviewAllocationLine(Pln(100m), LoanId: older.Id))).Preselected.ShouldBe(new AllocationPreselectedDto(null, newer.Id, null, Pln(70m)));
        // The shares of a line to all loans count: 100 and 70 of a 170 line leave nothing open.
        (await Preview(300m, AllocationMode.Manual, new PreviewAllocationLine(Pln(170m), LoansOfBucketId: cushion.Id))).Preselected.ShouldBeNull();
        (await Preview(200m, AllocationMode.Manual, new PreviewAllocationLine(Pln(17m), LoansOfBucketId: cushion.Id))).Preselected.ShouldBe(new AllocationPreselectedDto(null, older.Id, null, Pln(90m)));
    }

    [Fact]
    public async Task RepayLoan_NeverNamesALoanOfTheSource_OrOfAnotherCurrency()
    {
        scenario.Policy(RemainderPolicy.RepayLoan);
        var euro = scenario.Savings("Euro", Currency.Eur);
        scenario.Deposit(euro, 500m, daysAgo: 60);
        scenario.Borrow(euro, 50m, daysAgo: 30);
        scenario.Borrow(cushion, 100m, daysAgo: 20);

        var query = new PreviewAllocation(Pln(200m), [new(Pln(10m), BucketId: car.Id)], FromBucketId: cushion.Id);
        (await Send(query)).Preselected.ShouldBeNull();
    }

    [Fact]
    public async Task Prepay_NamesTheOldestPlanThatStillAccrues_CappedByTheRoom()
    {
        scenario.Policy(RemainderPolicy.Prepay);
        scenario.Plan(car, 10m, December, to: January, daysAgo: 80);
        var paused = scenario.Plan(car, 10m, January, daysAgo: 79);
        scenario.Pause(paused, January, null, PauseMode.Skip);
        var plan = scenario.Plan(car, 10m, January, daysAgo: 78);
        scenario.Plan(car, 10m, January, daysAgo: 77);
        scenario.Plan(cushion, 10m, January, daysAgo: 90);

        // The dues (20 of the ended plan, 10 and 10 of the others in Car, 10 in Cushion) come first.
        var preview = await Preview(200m, AllocationMode.Automatic);
        preview.Remainder.ShouldBe(Pln(150m));
        preview.Preselected.ShouldBe(new AllocationPreselectedDto(plan.Id, null, null, Pln(150m)));

        scenario.Limit(car, 100m, daysAgo: 0);
        (await Preview(200m, AllocationMode.Automatic)).Preselected.ShouldBe(new AllocationPreselectedDto(plan.Id, null, null, Pln(60m)));
    }

    [Fact]
    public async Task Prepay_IsAtMostWhatAPlanWithAnEndStillAccrues_AfterTheLines_AndSkipsOnePaidThroughItsEnd()
    {
        scenario.Policy(RemainderPolicy.Prepay);
        var ending = scenario.Plan(car, 100m, January, to: new YearMonth(2026, 3), daysAgo: 78);

        // January is a line; February and March are left.
        var preview = await Preview(1_000m, AllocationMode.Automatic);
        preview.Remainder.ShouldBe(Pln(900m));
        preview.Preselected.ShouldBe(new AllocationPreselectedDto(ending.Id, null, null, Pln(200m)));
        // By hand, what a line leaves of January counts too.
        (await Preview(1_000m, AllocationMode.Manual, new PreviewAllocationLine(Pln(30m), PlanId: ending.Id)))
            .Preselected.ShouldBe(new AllocationPreselectedDto(ending.Id, null, null, Pln(270m)));

        // Paid through March: nothing is left of it, so the bucket's next plan is named, without a bound as it has no end.
        scenario.Deposit(car, 300m, daysAgo: 0, plan: ending.PlanId);
        (await Preview(1_000m, AllocationMode.Automatic)).Preselected.ShouldBeNull();
        var endless = scenario.Plan(car, 10m, January, daysAgo: 77);
        (await Preview(1_000m, AllocationMode.Automatic)).Preselected.ShouldBe(new AllocationPreselectedDto(endless.Id, null, null, Pln(990m)));
    }

    [Fact]
    public async Task Prepay_OfAPlanThatHasNotStarted_IsAtMostAllItsMonths_LessWhatIsPrepaid()
    {
        scenario.Policy(RemainderPolicy.Prepay);
        var later = scenario.Plan(car, 100m, new YearMonth(2026, 3), to: new YearMonth(2026, 4), daysAgo: 78);

        (await Preview(1_000m, AllocationMode.Automatic)).Preselected.ShouldBe(new AllocationPreselectedDto(later.Id, null, null, Pln(200m)));
        scenario.Deposit(car, 50m, daysAgo: 0, plan: later.PlanId);
        (await Preview(1_000m, AllocationMode.Automatic)).Preselected.ShouldBe(new AllocationPreselectedDto(later.Id, null, null, Pln(150m)));
    }

    [Fact]
    public async Task TwoBucketsSharingTheBestPriority_PreselectNothing_ButALoanIsStillTheOldest()
    {
        scenario.Prioritise(cushion, 1);
        scenario.Plan(car, 10m, January);
        scenario.Plan(cushion, 10m, January);
        var loan = scenario.Borrow(cushion, 100m, daysAgo: 20);

        foreach (var policy in new[] { RemainderPolicy.ExtraDeposit, RemainderPolicy.Prepay })
        {
            scenario.Policy(policy);
            (await Preview(500m, AllocationMode.Automatic)).Preselected.ShouldBeNull();
        }

        scenario.Policy(RemainderPolicy.RepayLoan);
        (await Preview(500m, AllocationMode.Manual, new PreviewAllocationLine(Pln(1m), BucketId: car.Id))).Preselected!.LoanId.ShouldBe(loan.Id);
    }

    [Fact]
    public async Task WhileThePreviewAsks_OrNothingRemains_OrThePolicyIsAsk_NothingIsPreselected()
    {
        scenario.Prioritise(cushion, 1);
        var best = scenario.Savings("Best");
        scenario.Prioritise(best, 0);
        scenario.Plan(car, 100m, January);
        scenario.Plan(cushion, 100m, January);
        scenario.Policy(RemainderPolicy.ExtraDeposit);

        var asked = await Preview(150m, AllocationMode.Automatic);
        asked.Ask.ShouldNotBeNull();
        asked.Remainder.ShouldBe(Pln(150m));
        asked.Preselected.ShouldBeNull();
        // The same remainder by hand is preselected: there is nothing to ask.
        (await Preview(150m, AllocationMode.Manual, new PreviewAllocationLine(Pln(1m), Unallocated: Currency.Pln))).Preselected!.BucketId.ShouldBe(best.Id);

        (await Preview(10m, AllocationMode.Manual, new PreviewAllocationLine(Pln(10m), BucketId: car.Id))).Preselected.ShouldBeNull();
        scenario.Policy(RemainderPolicy.Ask);
        (await Preview(500m, AllocationMode.Automatic)).Preselected.ShouldBeNull();
    }

    [Fact]
    public async Task AnUnallocatedOrInvestmentBucketWithThePriority_IsNamedByItsId()
    {
        scenario.Policy(RemainderPolicy.ExtraDeposit);
        var unallocated = scenario.Unallocated(Currency.Pln);
        scenario.Prioritise(unallocated, 0);
        (await Preview(50m, AllocationMode.Automatic)).Preselected.ShouldBe(new AllocationPreselectedDto(null, null, unallocated.Id, Pln(50m)));

        var shares = scenario.Investment("Shares", Currency.Pln);
        scenario.Prioritise(shares, -1);
        (await Preview(50m, AllocationMode.Automatic)).Preselected.ShouldBe(new AllocationPreselectedDto(null, null, shares.Id, Pln(50m)));
    }

    private Task<AllocationPreviewDto> Preview(decimal amount, AllocationMode mode, params PreviewAllocationLine[] lines) =>
        Send(new PreviewAllocation(Pln(amount), lines, Mode: mode));

    private async Task<AllocationPreviewDto> Send(PreviewAllocation query) =>
        (await new PreviewAllocationHandler(scenario.Loader, scenario.Clock).Handle(query, TestContext.Current.CancellationToken)).Value;

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
