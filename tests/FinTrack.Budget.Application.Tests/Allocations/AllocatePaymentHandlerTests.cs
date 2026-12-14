using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Application.Tests.Allocations;

/// <summary>
/// <c>AllocatePayment</c> (plan 1b B15, B16) against an in-memory journal: the entries written per source and target, in the order of
/// the lines with each raise right after its line, under one group in one commit; repeats of the whole group; every rule and its order
/// (shared with the preview); and a preview gone stale, refused by the hard rules instead of written differently. Today is 15 January
/// 2026 (Warsaw).
/// </summary>
public class AllocatePaymentHandlerTests
{
    private static readonly DateOnly Today = ReadScenario.Today;
    private static readonly YearMonth November = new(2025, 11);
    private static readonly YearMonth December = new(2025, 12);

    private readonly ReadScenario scenario = new();
    private int stored;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewMoney_BecomesDeposits_AndRepaymentsFromOutside_InTheOrderOfTheLines_UnderOneGroup()
    {
        // Rows 12 and 13 of the phase's verification: the Car plan's 700, 1 000 to the loan, the remainder of 300 to Unallocated (PLN),
        // which does not exist yet and is created in the same commit.
        var (car, plan, loan) = PreparedScenario();
        var command = Allocate(Pln(2000m), [Line(700m, plan: plan.Id), Line(1000m, loan: loan.Id), Line(300m, unallocated: Currency.Pln)], note: "Salary", tags: ["march"]);

        (await Send(command)).IsSuccess.ShouldBeTrue();

        var commit = scenario.Ledger.Commits.ShouldHaveSingleItem();
        var unallocated = commit.Saves.ShouldHaveSingleItem().ShouldBeOfType<Bucket>();
        unallocated.SystemRole.ShouldBe(BucketSystemRole.Unallocated);
        var entries = commit.Appends.Cast<JournalEntry>().ToList();
        entries.Select(entry => entry.Id).ShouldBe(command.Lines.Select(line => line.Id));
        entries.ShouldAllBe(entry => entry.GroupId == command.GroupId && entry.OccurredOn == Today && entry.Note == "Salary" && entry.Tags.SequenceEqual(new[] { "march" }));
        var deposit = entries[0].ShouldBeOfType<Deposit>();
        (deposit.BucketId, deposit.Amount, deposit.PlanId).ShouldBe((car.BucketId, Pln(700m), plan.PlanId));
        var repayment = entries[1].ShouldBeOfType<Repayment>();
        (repayment.LoanId, repayment.Amount, repayment.FromBucketId).ShouldBe((loan.LoanId, Pln(1000m), (BucketId?)null));
        var rest = entries[2].ShouldBeOfType<Deposit>();
        (rest.BucketId, rest.Amount, rest.PlanId).ShouldBe((unallocated.BucketId, Pln(300m), (Domain.Plans.PlanId?)null));

        StoreCommits();
        var state = State();
        state.StandingOf(state.FindPlan(plan.PlanId)!).DueNow.ShouldBe(Pln(0m));
        state.FindLoan(loan.LoanId)!.Outstanding.ShouldBe(Pln(100m));
        state.BalanceOf(unallocated.BucketId).Available.ShouldBe(Pln(300m));
    }

    [Fact]
    public async Task MoneyFromABucket_BecomesTransfersOfTheSameAmount_AndRepaymentsFromIt()
    {
        var (car, plan, loan) = PreparedScenario();
        var unallocated = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
        scenario.Store.Buckets.Add(unallocated);
        scenario.Deposit(unallocated, 1000m, daysAgo: 3);
        var trip = scenario.Savings("Trip");
        var command = Allocate(Pln(900m), [Line(500m, plan: plan.Id), Line(300m, loan: loan.Id), Line(100m, bucket: trip.Id)], fromUnallocated: Currency.Pln);

        (await Send(command)).IsSuccess.ShouldBeTrue();

        var commit = scenario.Ledger.Commits.ShouldHaveSingleItem();
        commit.Saves.ShouldBeEmpty();
        var entries = commit.Appends.Cast<JournalEntry>().ToList();
        var toPlan = entries[0].ShouldBeOfType<Transfer>();
        (toPlan.FromBucketId, toPlan.ToBucketId, toPlan.FromAmount, toPlan.ToAmount, toPlan.Fee, toPlan.PlanId)
            .ShouldBe((unallocated.BucketId, car.BucketId, Pln(500m), Pln(500m), (Money?)null, (Domain.Plans.PlanId?)plan.PlanId));
        entries[1].ShouldBeOfType<Repayment>().FromBucketId.ShouldBe(unallocated.BucketId);
        var toTrip = entries[2].ShouldBeOfType<Transfer>();
        (toTrip.ToBucketId, toTrip.ToAmount, toTrip.PlanId).ShouldBe((trip.BucketId, Pln(100m), (Domain.Plans.PlanId?)null));

        StoreCommits();
        State().BalanceOf(unallocated.BucketId).Available.ShouldBe(Pln(100m));
    }

    [Fact]
    public async Task APlanLineAboveTheDue_IsAPrepayment_AndAccepted()
    {
        var (_, plan, _) = PreparedScenario();

        (await Send(Allocate(Pln(1200m), [Line(1200m, plan: plan.Id)]))).IsSuccess.ShouldBeTrue();

        StoreCommits();
        var standing = State().StandingOf(State().FindPlan(plan.PlanId)!);
        (standing.DueNow, standing.Prepaid).ShouldBe((Pln(0m), Pln(500m)));
    }

    [Fact]
    public async Task ARaise_IsWrittenRightAfterItsLine_DatedLikeThePayment_AndLetsTheLinePassTheLimit()
    {
        var car = scenario.Savings("Car");
        var trip = scenario.Savings("Trip");
        scenario.Limit(car, 100m, daysAgo: 30);
        scenario.Limit(trip, 100m, daysAgo: 30);
        var day = Today.AddDays(-2);
        var raise = new RaiseLimit(Guid.CreateVersion7(), Pln(300m));
        var command = Allocate(Pln(350m), [Line(250m, bucket: car.Id, raise: raise), Line(100m, bucket: trip.Id)], occurredOn: day);

        (await Send(command with { Lines = [command.Lines[0] with { RaiseLimit = null }, command.Lines[1]] }))
            .ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule).Parameters["date"].ShouldBe("2026-01-13");
        (await Send(command)).IsSuccess.ShouldBeTrue();

        var entries = scenario.Ledger.Commits.ShouldHaveSingleItem().Appends.Cast<JournalEntry>().ToList();
        entries.Select(entry => entry.Id).ShouldBe([command.Lines[0].Id, raise.Id, command.Lines[1].Id]);
        var changed = entries[1].ShouldBeOfType<LimitChanged>();
        (changed.BucketId, changed.Limit, changed.OccurredOn, changed.GroupId).ShouldBe((car.BucketId, Pln(300m), day, (Guid?)command.GroupId));
    }

    [Fact]
    public async Task ARaiseOnAPlanLine_RaisesThePlansBucket_AndASecondRaiseForThatBucket_IsRefused()
    {
        var car = scenario.Savings("Car");
        var plan = scenario.Plan(car, 100m, December);
        var unallocated = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
        scenario.Store.Buckets.Add(unallocated);
        var raise = new RaiseLimit(Guid.CreateVersion7(), Pln(500m));

        var twice = await Send(Allocate(Pln(20m), [Line(10m, plan: plan.Id, raise: raise), Line(10m, bucket: car.Id, raise: new RaiseLimit(Guid.CreateVersion7(), Pln(600m)))]));
        var error = twice.ShouldFailWith(ErrorCodes.ValidationFailed, ErrorKind.Validation);
        (error.Parameters["field"], error.Parameters["rule"]).ShouldBe(("lines[1].raiseLimit", AllocatePaymentValidator.OneRaisePerBucket));
        (await Send(Allocate(Pln(10m), [Line(10m, bucket: unallocated.Id, raise: raise)]))).ShouldFailWith(BudgetErrorCodes.BucketSystemBucket, ErrorKind.BusinessRule);
        (await Send(Allocate(Pln(10m), [Line(10m, plan: plan.Id, raise: raise with { Limit = Money.From(500m, Currency.Eur) })])))
            .ShouldFailWith(BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        (await Send(Allocate(Pln(10m), [Line(10m, plan: plan.Id, raise: raise with { Limit = Pln(0m) })]))).ShouldFailWith(ErrorCodes.MoneyAmountNotPositive, ErrorKind.Validation);

        (await Send(Allocate(Pln(20m), [Line(10m, plan: plan.Id, raise: raise), Line(10m, bucket: car.Id)]))).IsSuccess.ShouldBeTrue();
        scenario.Ledger.Commits.ShouldHaveSingleItem().Appends.Cast<JournalEntry>().OfType<LimitChanged>().ShouldHaveSingleItem().BucketId.ShouldBe(car.BucketId);
    }

    [Fact]
    public async Task ARaiseThatWouldChangeAPastMonthOfAPlan_IsPlanPastPeriodChanged()
    {
        // Car is at its limit of 100 since November, so its plan's December accrued nothing; a raise dated 1 December would let it accrue.
        var car = scenario.Savings("Car");
        scenario.Limit(car, 100m, daysAgo: 80);
        scenario.Deposit(car, 100m, daysAgo: 79);
        scenario.Plan(car, 50m, December, daysAgo: 70);

        var refused = await Send(Allocate(Pln(10m), [Line(10m, bucket: car.Id, raise: new RaiseLimit(Guid.CreateVersion7(), Pln(200m)))], occurredOn: December.FirstDay));

        refused.ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2025-12");
        (await Send(Allocate(Pln(10m), [Line(10m, bucket: car.Id, raise: new RaiseLimit(Guid.CreateVersion7(), Pln(200m)))], occurredOn: Today))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task TheLines_MustSumExactlyToThePayment_AndNameNoTargetTwice()
    {
        var (car, plan, loan) = PreparedScenario();

        (await Send(Allocate(Pln(100m), [Line(60m, bucket: car.Id), Line(39.99m, loan: loan.Id)]))).ShouldFailWith(BudgetErrorCodes.AllocationSumMismatch, ErrorKind.Validation);
        (await Send(Allocate(Pln(100m), [Line(60m, bucket: car.Id), Line(40.01m, loan: loan.Id)]))).ShouldFailWith(BudgetErrorCodes.AllocationSumMismatch, ErrorKind.Validation);
        (await Send(Allocate(Pln(2m), [Line(1m, plan: plan.Id), Line(1m, plan: plan.Id)]))).ShouldFailWith(BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        (await Send(Allocate(Pln(2m), [Line(1m, loan: loan.Id), Line(1m, loan: loan.Id)]))).ShouldFailWith(BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        (await Send(Allocate(Pln(2m), [Line(1m, unallocated: Currency.Pln), Line(1m, unallocated: Currency.Pln)]))).ShouldFailWith(BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        (await Send(Allocate(Pln(3m), [Line(1m, plan: plan.Id), Line(2m, plan: plan.Id), Line(1m, bucket: car.Id)])))
            .ShouldFailWith(BudgetErrorCodes.AllocationSumMismatch, ErrorKind.Validation);
        scenario.Ledger.Commits.ShouldBeEmpty();

        (await Send(Allocate(Pln(2m), [Line(1m, plan: plan.Id), Line(1m, bucket: car.Id)]))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task UnallocatedNamedByItsIdAndByItsCurrency_IsADuplicateLine_AndWritesNothing()
    {
        var unallocated = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
        scenario.Store.Buckets.Add(unallocated);

        (await Send(Allocate(Pln(2m), [Line(1m, bucket: unallocated.Id), Line(1m, unallocated: Currency.Pln)])))
            .ShouldFailWith(BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        (await Send(Allocate(Pln(2m), [Line(1m, unallocated: Currency.Pln), Line(1m, bucket: unallocated.Id)])))
            .ShouldFailWith(BudgetErrorCodes.AllocationDuplicateLine, ErrorKind.Validation);
        (await Send(Allocate(Pln(3m), [Line(1m, bucket: unallocated.Id), Line(1m, unallocated: Currency.Pln)])))
            .ShouldFailWith(BudgetErrorCodes.AllocationSumMismatch, ErrorKind.Validation);
        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheRules_ComeInTheOrderTheyAreShared_ThenTheEntriesOwnRules()
    {
        var (car, plan, loan) = PreparedScenario();
        var old = scenario.Savings("Old", status: BucketStatus.Archived);
        var unknown = Guid.CreateVersion7();

        (await Send(Allocate(Pln(10m), [Line(10m, bucket: unknown)]))).ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        (await Send(Allocate(Pln(10m), [Line(9m, bucket: unknown)]))).ShouldFailWith(BudgetErrorCodes.AllocationSumMismatch, ErrorKind.Validation);
        (await Send(Allocate(Pln(10m), [Line(10m, plan: unknown)]))).ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        (await Send(Allocate(Pln(10m), [Line(10m, bucket: car.Id)], fromBucket: unknown))).ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        (await Send(Allocate(Pln(10m), [Line(10m, bucket: car.Id)], fromBucket: old.Id))).ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
        (await Send(Allocate(Pln(10m), [Line(10m, loan: loan.Id)], fromBucket: loan.LenderBucketId.Value))).ShouldFailWith(BudgetErrorCodes.RepaymentFromLender, ErrorKind.BusinessRule);
        (await Send(Allocate(Pln(10m), [Line(10m, plan: plan.Id)], fromBucket: car.Id))).ShouldFailWith(BudgetErrorCodes.TransferSameBucket, ErrorKind.BusinessRule);
        (await Send(Allocate(Pln(10m), [Line(10m, bucket: old.Id)], occurredOn: Today.AddDays(1)))).ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
        (await Send(Allocate(Pln(10m), [Line(10m, bucket: car.Id)], occurredOn: Today.AddDays(1)))).ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);
        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task ALoanLine_InAnotherCurrencyThanTheLoan_IsACurrencyMismatch_AndWritesNothing()
    {
        var (_, _, loan) = PreparedScenario();
        var euros = Money.From(10m, Currency.Eur);

        (await Send(Allocate(euros, [Line(10m, loan: loan.Id) with { Amount = euros }]))).ShouldFailWith(BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);

        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARepeat_WritesNothing_AndAnyChangeUnderItsIDsOrGroup_IsIdReused()
    {
        var (car, plan, loan) = PreparedScenario();
        var command = Allocate(Pln(1100m), [Line(700m, plan: plan.Id), Line(400m, loan: loan.Id)]);
        (await Send(command)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        // The loan has changed since (less outstanding) and the plan is paid up: the repeat still succeeds and writes nothing.
        (await Send(command)).IsSuccess.ShouldBeTrue();
        (await Send(command with { Note = "Other" })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { Lines = [command.Lines[0]], Amount = Pln(700m) })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { Lines = [.. command.Lines, Line(1m, bucket: car.Id)], Amount = Pln(1101m) })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { GroupId = Guid.CreateVersion7() })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(Allocate(Pln(1m), [Line(1m, bucket: car.Id)]) with { GroupId = command.GroupId })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        scenario.Ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task ARepeat_IsRecognised_AfterItsPlanWasReversed()
    {
        var car = scenario.Savings("Car");
        var plan = scenario.Plan(car, 100m, December);
        var command = Allocate(Pln(50m), [Line(50m, plan: plan.Id)]);
        (await Send(command)).IsSuccess.ShouldBeTrue();
        StoreCommits();
        scenario.Reverse(scenario.Store.Journal.Single(entry => entry.Id == command.Lines[0].Id));
        scenario.Reverse(plan);

        (await Send(command)).IsSuccess.ShouldBeTrue();
        (await Send(command with { GroupId = Guid.CreateVersion7(), Lines = [command.Lines[0] with { Id = Guid.CreateVersion7() }] }))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        scenario.Ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AStalePreview_IsRefusedByTheHardRules_NeverWrittenDifferently()
    {
        var (car, plan, loan) = PreparedScenario();
        var trip = scenario.Savings("Trip");
        scenario.Deposit(trip, 100m, daysAgo: 3);
        scenario.Limit(car, 2000m, daysAgo: 2);

        // The owner previewed 1 000 for the loan, 100 from Trip and 1 300 to Car (room 1 200 under the limit); then the journal changed.
        var preview = new PreviewAllocationHandler(scenario.Loader, scenario.Clock);
        (await preview.Handle(new PreviewAllocation(Pln(1000m), [new(Pln(1000m), LoanId: loan.Id)]), Cancellation)).Value.Remainder.ShouldBe(Pln(0m));
        (await preview.Handle(new PreviewAllocation(Pln(100m), [new(Pln(100m), PlanId: plan.Id)], FromBucketId: trip.Id), Cancellation)).Value.Remainder.ShouldBe(Pln(0m));
        (await preview.Handle(new PreviewAllocation(Pln(1300m), [new(Pln(1300m), BucketId: car.Id)]), Cancellation)).Value.Lines[0].Proposed.ShouldBe(Pln(1200m));
        scenario.Repay(loan, 200m);
        (await Send(Allocate(Pln(1000m), [Line(1000m, loan: loan.Id)]))).ShouldFailWith(BudgetErrorCodes.LoanRepaymentExceedsOutstanding, ErrorKind.BusinessRule);
        scenario.Repay(loan, 900m);
        (await Send(Allocate(Pln(1000m), [Line(1000m, loan: loan.Id)]))).ShouldFailWith(BudgetErrorCodes.LoanClosed, ErrorKind.BusinessRule);

        var spent = Domain.Journal.Spend.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, trip.BucketId, Pln(30m), Today, Today, EntryInfo.None, FakeClock.DefaultStart).Value;
        scenario.Store.Journal.Add(spent);
        (await Send(Allocate(Pln(100m), [Line(100m, plan: plan.Id)], fromBucket: trip.Id))).ShouldFailWith(BudgetErrorCodes.BucketInsufficientFunds, ErrorKind.BusinessRule);

        scenario.Limit(car, 1500m, daysAgo: 1);
        (await Send(Allocate(Pln(1200m), [Line(1200m, bucket: car.Id)]))).ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule);

        scenario.Reverse(plan);
        (await Send(Allocate(Pln(10m), [Line(10m, plan: plan.Id)]))).ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        scenario.Ledger.Commits.ShouldBeEmpty();
    }

    // Car with a plan of 500 since November, paid 500 and 300 (700 due); Cushion holding 10 000 that lent 1 500, 400 repaid.
    private (Bucket Car, PlanCreated Plan, Borrow Loan) PreparedScenario()
    {
        var car = scenario.Savings("Car");
        var cushion = scenario.Savings("Cushion");
        var plan = scenario.Plan(car, 500m, November);
        scenario.Deposit(car, 500m, daysAgo: 60, plan: plan.PlanId);
        scenario.Deposit(car, 300m, daysAgo: 30, plan: plan.PlanId);
        scenario.Deposit(cushion, 10_000m, daysAgo: 70);
        var loan = scenario.Borrow(cushion, 1500m, daysAgo: 40);
        scenario.Repay(loan, 400m, daysAgo: 2);
        return (car, plan, loan);
    }

    private static AllocatePayment Allocate(
        Money amount,
        IReadOnlyList<AllocationLine> lines,
        Guid? fromBucket = null,
        Currency? fromUnallocated = null,
        DateOnly? occurredOn = null,
        string? note = null,
        IReadOnlyList<string>? tags = null) =>
        new(Guid.CreateVersion7(), amount, occurredOn ?? Today, lines, fromBucket, fromUnallocated, note, tags ?? []);

    private static AllocationLine Line(decimal amount, Guid? plan = null, Guid? loan = null, Guid? bucket = null, Currency? unallocated = null, RaiseLimit? raise = null) =>
        new(Guid.CreateVersion7(), Pln(amount), plan, loan, bucket, unallocated, raise);

    private Task<Result> Send(AllocatePayment command) =>
        new AllocatePaymentHandler(new JournalWriter(scenario.Loader, scenario.Ledger, new FakeOwnerContext(), scenario.Clock)).Handle(command, Cancellation).AsTask();

    private void StoreCommits()
    {
        foreach (var commit in scenario.Ledger.Commits.Skip(stored))
        {
            scenario.Store.Journal.AddRange(commit.Appends.Cast<JournalEntry>());
            scenario.Store.Buckets.AddRange(commit.Saves.OfType<Bucket>());
        }

        stored = scenario.Ledger.Commits.Count;
    }

    private BudgetState State() => BudgetState.Replay(scenario.Store.Buckets, scenario.Store.Journal, Today);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
