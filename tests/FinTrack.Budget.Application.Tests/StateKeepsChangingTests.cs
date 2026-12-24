using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Loans;
using FinTrack.Budget.Application.Overview;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Application.Reconciliation;
using FinTrack.Budget.Application.Reports;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Contracts.V1.Settings;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Budget.Application.Tests;

/// <summary>
/// When other commits keep landing while the state is read, <see cref="BudgetStateLoader"/> gives up with
/// <c>concurrency.conflict</c> (ARCHITECTURE 2.3). Every handler must pass that on as it is (a command is then retried
/// by the pipeline, a query answers 409) and write nothing, instead of reading a state that does not exist.
/// </summary>
public class StateKeepsChangingTests
{
    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeBudgetStore store;
    private readonly FakeClock clock = new();

    public StateKeepsChangingTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeBudgetStore(log) { Settings = StoredSettings.Of(Currency.Pln, "Europe/Warsaw", "pl-PL") };

        // A commit lands after every read of the journal, so no two version readings ever agree.
        store.AfterJournalRead = () => ledger.Version++;
    }

    public static TheoryData<string> Handlers =>
    [
        "GetBuckets", "GetOwnerSettings", "GetBudgetOverview", "GetJournal", "GetLoans", "GetPlans", "GetPlan",
        "CreateBucket", "RenameBucket", "SetBucketHomeAccounts", "SetBucketGoal", "SetBucketPriority", "ArchiveBucket", "UnarchiveBucket", "SaveOwnerSettings", "AddDeposit", "AddDepositWithRaise", "SetBucketLimit", "AddAdjustment", "AddBorrow", "AddRepayment", "SetRepaymentPlan", "ReverseEntry",
        "CreatePlan", "ChangePlanAmount", "SetPlanEnd", "PausePlan", "ChangePlanPause", "PausePlans", "ChangePlanPauses", "WaiveShortfall", "PreviewAllocation", "AllocatePayment",
        "GetReconciliation", "GetMonthlyReport", "GetNetWorthHistory", "GetBucketHistory", "GetPlanVersusActual", "GetAllocationShares",
    ];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Handlers))]
    public async Task Handler_ReportsTheConflict_AndWritesNothing(string handler)
    {
        var result = await RunAsync(handler);

        result.ShouldFailWith(ErrorCodes.ConcurrencyConflict, ErrorKind.Conflict);
        ledger.Commits.ShouldBeEmpty();
    }

    private async Task<IResultBase> RunAsync(string handler)
    {
        var loader = new BudgetStateLoader(ledger, store);
        var owner = new FakeOwnerContext();
        var today = new DateOnly(2026, 1, 15);

        return handler switch
        {
            "GetBuckets" => await new GetBucketsHandler(loader, clock).Handle(new GetBuckets(), Cancellation),
            "GetOwnerSettings" => await new GetOwnerSettingsHandler(loader).Handle(new GetOwnerSettings(), Cancellation),
            "GetBudgetOverview" => await new GetBudgetOverviewHandler(loader, new FakeFxRateProvider(), clock).Handle(new GetBudgetOverview(), Cancellation),
            "GetJournal" => await new GetJournalHandler(loader).Handle(new GetJournal(), Cancellation),
            "GetLoans" => await new GetLoansHandler(loader, clock).Handle(new GetLoans(), Cancellation),
            "GetPlans" => await new GetPlansHandler(loader, clock).Handle(new GetPlans(), Cancellation),
            "GetPlan" => await new GetPlanHandler(loader, clock).Handle(new GetPlan(Guid.CreateVersion7()), Cancellation),
            "CreateBucket" => await new CreateBucketHandler(loader, ledger, owner).Handle(
                new CreateBucket(Guid.CreateVersion7(), "Cushion", Currency.Pln, BucketKind.Savings, null), Cancellation),
            "RenameBucket" => await new RenameBucketHandler(loader, ledger).Handle(new RenameBucket(Guid.CreateVersion7(), "Safety net"), Cancellation),
            "SetBucketHomeAccounts" => await new SetBucketHomeAccountsHandler(loader, ledger, new AccountsSide()).Handle(new SetBucketHomeAccounts(Guid.CreateVersion7(), []), Cancellation),
            "SetBucketGoal" => await new SetBucketGoalHandler(loader, ledger, clock).Handle(new SetBucketGoal(Guid.CreateVersion7(), null), Cancellation),
            "SetBucketPriority" => await new SetBucketPriorityHandler(loader, ledger).Handle(new SetBucketPriority(Guid.CreateVersion7(), null), Cancellation),
            "ArchiveBucket" => await new ArchiveBucketHandler(loader, ledger, clock).Handle(new ArchiveBucket(Guid.CreateVersion7()), Cancellation),
            "UnarchiveBucket" => await new UnarchiveBucketHandler(loader, ledger).Handle(new UnarchiveBucket(Guid.CreateVersion7()), Cancellation),
            "SaveOwnerSettings" => await new SaveOwnerSettingsHandler(loader, ledger, owner, clock).Handle(
                new SaveOwnerSettings(Currency.Eur, "Europe/Warsaw", "pl-PL"), Cancellation),
            "AddDeposit" => await new AddDepositHandler(new BucketEntryWriter(loader, ledger, owner, clock)).Handle(
                new AddDeposit(Guid.CreateVersion7(), Money.From(10m, Currency.Pln), today, null, Currency.Pln, null, []), Cancellation),
            "AddDepositWithRaise" => await new AddDepositHandler(new BucketEntryWriter(loader, ledger, owner, clock)).Handle(
                new AddDeposit(Guid.CreateVersion7(), Money.From(10m, Currency.Pln), today, Guid.CreateVersion7(), null, null, [], null,
                    new RaiseLimit(Guid.CreateVersion7(), Money.From(10m, Currency.Pln)), Guid.CreateVersion7()), Cancellation),
            "SetBucketLimit" => await new SetBucketLimitHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new SetBucketLimit(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.From(10m, Currency.Pln), today, null, []), Cancellation),
            "AddAdjustment" => await new AddAdjustmentHandler(new BucketEntryWriter(loader, ledger, owner, clock)).Handle(
                new AddAdjustment(Guid.CreateVersion7(), Money.From(10m, Currency.Pln), Contracts.V1.Journal.AdjustmentDirection.Increase, today, null, Currency.Pln, "Recount", []), Cancellation),
            "AddBorrow" => await new AddBorrowHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new AddBorrow(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.From(10m, Currency.Pln), today, null, null, null, []), Cancellation),
            "AddRepayment" => await new AddRepaymentHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new AddRepayment(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.From(10m, Currency.Pln), today, null, null, null, []), Cancellation),
            "SetRepaymentPlan" => await new SetRepaymentPlanHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new SetRepaymentPlan(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.From(10m, Currency.Pln), new YearMonth(2026, 1), today, null, []), Cancellation),
            "CreatePlan" => await new CreatePlanHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new CreatePlan(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.From(10m, Currency.Pln), new YearMonth(2026, 1), null, today, null, []), Cancellation),
            "ChangePlanAmount" => await new ChangePlanAmountHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new ChangePlanAmount(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.From(10m, Currency.Pln), new YearMonth(2026, 1), today, null, []), Cancellation),
            "SetPlanEnd" => await new SetPlanEndHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new SetPlanEnd(Guid.CreateVersion7(), Guid.CreateVersion7(), null, today, null, []), Cancellation),
            "PausePlan" => await new PausePlanHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new PausePlan(Guid.CreateVersion7(), Guid.CreateVersion7(), new YearMonth(2026, 1), null, Contracts.V1.Plans.PauseMode.Skip, today, null, []), Cancellation),
            "ChangePlanPause" => await new ChangePlanPauseHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new ChangePlanPause(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), new YearMonth(2026, 1), null, Contracts.V1.Plans.PauseMode.Skip, today, null, []), Cancellation),
            "PausePlans" => await new PausePlansHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new PausePlans(
                    Guid.CreateVersion7(), new YearMonth(2026, 1), null, Contracts.V1.Plans.PauseMode.Skip, today,
                    [new(Guid.CreateVersion7(), Guid.CreateVersion7()), new(Guid.CreateVersion7(), Guid.CreateVersion7())], null, []), Cancellation),
            "ChangePlanPauses" => await new ChangePlanPausesHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new ChangePlanPauses(
                    Guid.CreateVersion7(), today,
                    [new(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), new YearMonth(2026, 1), Contracts.V1.Plans.PauseMode.Skip, null)], null, []), Cancellation),
            "WaiveShortfall" => await new WaiveShortfallHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new WaiveShortfall(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.From(10m, Currency.Pln), today, "Reason", []), Cancellation),
            "PreviewAllocation" => await new PreviewAllocationHandler(loader, clock).Handle(
                new PreviewAllocation(Money.From(10m, Currency.Pln), [new(Money.From(10m, Currency.Pln), Unallocated: Currency.Pln)]), Cancellation),
            "AllocatePayment" => await new AllocatePaymentHandler(new JournalWriter(loader, ledger, owner, clock)).Handle(
                new AllocatePayment(Guid.CreateVersion7(), Money.From(10m, Currency.Pln), today, [new(Guid.CreateVersion7(), Money.From(10m, Currency.Pln), null, null, null, Currency.Pln)], null, null, null, []), Cancellation),
            "GetReconciliation" => await new GetReconciliationHandler(loader, clock, new AccountsSide()).Handle(new GetReconciliation(), Cancellation),
            "GetMonthlyReport" => await new GetMonthlyReportHandler(loader, new FakeFxRateProvider(), clock).Handle(new GetMonthlyReport(), Cancellation),
            "GetNetWorthHistory" => await new GetNetWorthHistoryHandler(loader, new FakeFxRateProvider(), clock).Handle(new GetNetWorthHistory(), Cancellation),
            "GetBucketHistory" => await new GetBucketHistoryHandler(loader, clock).Handle(new GetBucketHistory(Guid.CreateVersion7()), Cancellation),
            "GetPlanVersusActual" => await new GetPlanVersusActualHandler(loader, clock).Handle(new GetPlanVersusActual(), Cancellation),
            "GetAllocationShares" => await new GetAllocationSharesHandler(loader, new FakeFxRateProvider(), clock).Handle(new GetAllocationShares(), Cancellation),
            _ => await new ReverseEntryHandler(new JournalWriter(loader, ledger, owner, clock), new JournalEntryDependencies()).Handle(
                new ReverseEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), today, null, []), Cancellation),
        };
    }
}
