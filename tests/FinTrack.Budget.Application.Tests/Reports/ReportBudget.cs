using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Overview;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Application.Reports;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Application.Tests.Histories;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FluentResults;
using AdjustmentDirection = FinTrack.Budget.Contracts.V1.Journal.AdjustmentDirection;

namespace FinTrack.Budget.Application.Tests.Reports;

/// <summary>
/// One owner's Budget in memory for the report tests (plan 2 step 8): the real command handlers write through the real writers into
/// <see cref="InMemoryBudget"/>, so every entry is one the write path accepts, and the report handlers read it back.
/// The clock starts on the day of the test and moves one second before every command, so entries of one day replay in the order written.
/// </summary>
internal sealed class ReportBudget
{
    private readonly FakeOwnerContext owner = new();

    public ReportBudget(DateTimeOffset now) => Clock = new FakeClock(now);

    public InMemoryBudget Budget { get; } = new();

    public FakeClock Clock { get; }

    /// <summary>Saves the settings and returns the budget for chaining.</summary>
    public ReportBudget WithSettings(Currency reporting, string timeZone = "Europe/Warsaw")
    {
        Ok(new SaveOwnerSettings(reporting, timeZone, "pl-PL"));
        return this;
    }

    public Guid Bucket(string name, Currency currency, BucketKind kind = BucketKind.Savings, InvestmentProfile? profile = null)
    {
        // From the test clock, which every command moves on: bucket IDs, and so the order of the buckets, follow creation.
        var id = Guid.CreateVersion7(Clock.UtcNow);
        Ok(new CreateBucket(id, name, currency, kind, kind == BucketKind.Investment ? profile ?? InvestmentProfile.Crypto : null));
        return id;
    }

    public Guid Opening(Guid bucket, decimal amount, DateOnly on)
    {
        var id = Guid.CreateVersion7();
        Ok(new AddOpeningBalance(id, Amount(bucket, amount), on, bucket, null, null, []));
        return id;
    }

    public Guid Deposit(Guid bucket, decimal amount, DateOnly on, Guid? plan = null)
    {
        var id = Guid.CreateVersion7();
        Ok(new AddDeposit(id, Amount(bucket, amount), on, bucket, null, null, [], plan));
        return id;
    }

    public Guid Spend(Guid bucket, decimal amount, DateOnly on)
    {
        var id = Guid.CreateVersion7();
        Ok(new AddSpend(id, Amount(bucket, amount), on, bucket, null, null, []));
        return id;
    }

    public Guid Adjust(Guid bucket, decimal amount, AdjustmentDirection direction, DateOnly on)
    {
        var id = Guid.CreateVersion7();
        Ok(new AddAdjustment(id, Amount(bucket, amount), direction, on, bucket, null, "Recount", []));
        return id;
    }

    /// <summary>An adjustment of the <c>Unallocated</c> bucket of <paramref name="currency"/> (created on demand).</summary>
    public Guid AdjustUnallocated(Currency currency, decimal amount, AdjustmentDirection direction, DateOnly on)
    {
        var id = Guid.CreateVersion7();
        Ok(new AddAdjustment(id, Money.From(amount, currency), direction, on, null, currency, "Recount", []));
        return id;
    }

    /// <summary>A transfer between two buckets; <paramref name="received"/> defaults to what was sent less the fee.</summary>
    public Guid Transfer(Guid from, Guid to, decimal sent, DateOnly on, decimal? received = null, decimal? fee = null, Guid? plan = null)
    {
        var id = Guid.CreateVersion7();
        var sentAmount = Amount(from, sent);
        var feeAmount = fee is { } paid ? Money.From(paid, sentAmount.Currency) : null;
        var receivedAmount = received is { } value ? Amount(to, value) : Amount(to, sent - (fee ?? 0m));
        Ok(new AddTransfer(id, sentAmount, receivedAmount, feeAmount, on, from, null, to, null, null, [], plan));
        return id;
    }

    /// <summary>A loan from <paramref name="lender"/>; the loan's ID is the borrow's. <c>null</c> as the destination lends to the outside.</summary>
    public Guid Borrow(Guid lender, decimal principal, DateOnly on, Guid? into = null)
    {
        var id = Guid.CreateVersion7();
        Ok(new AddBorrow(id, lender, Amount(lender, principal), on, into, null, null, []));
        return id;
    }

    /// <summary>A repayment of a loan; <c>null</c> as the payer is a payment from the outside.</summary>
    public Guid Repay(Guid loan, decimal amount, DateOnly on, Guid? from = null)
    {
        var id = Guid.CreateVersion7();
        var principal = Budget.Journal.OfType<Domain.Journal.Borrow>().Single(borrow => borrow.Id == loan).Principal.Currency;
        Ok(new AddRepayment(id, loan, Money.From(amount, principal), on, from, null, null, []));
        return id;
    }

    public Guid Plan(Guid bucket, decimal amount, YearMonth from, DateOnly on, YearMonth? to = null)
    {
        var id = Guid.CreateVersion7();
        Ok(new CreatePlan(id, bucket, Amount(bucket, amount), from, to, on, null, []));
        return id;
    }

    public Guid Pause(Guid plan, YearMonth from, YearMonth? to, PauseMode mode, DateOnly on)
    {
        var id = Guid.CreateVersion7();
        Ok(new PausePlan(id, plan, from, to, mode, on, null, []));
        return id;
    }

    public Guid Waive(Guid plan, decimal amount, Currency currency, DateOnly on)
    {
        var id = Guid.CreateVersion7();
        Ok(new WaiveShortfall(id, plan, Money.From(amount, currency), on, "Agreed", []));
        return id;
    }

    public Guid Reverse(Guid entry, DateOnly on)
    {
        var id = Guid.CreateVersion7();
        Ok(new ReverseEntry(id, entry, on, null, []));
        return id;
    }

    public void Archive(Guid bucket) => Ok(new ArchiveBucket(bucket));

    /// <summary>A payment from the outside, as large as its lines together, split over loans: each line is a loan and what it repays.</summary>
    public void PayLoansFromOutside(Currency currency, DateOnly on, params (Guid Loan, decimal Amount)[] lines) =>
        Ok(new AllocatePayment(
            Guid.CreateVersion7(),
            Money.From(lines.Sum(line => line.Amount), currency),
            on,
            [.. lines.Select(line => new AllocationLine(Guid.CreateVersion7(), Money.From(line.Amount, currency), null, line.Loan, null, null))],
            null,
            null,
            null,
            []));

    public Result Send(object command)
    {
        Clock.Advance(TimeSpan.FromSeconds(1));
        var loader = new BudgetStateLoader(Budget, Budget);
        var writer = new JournalWriter(loader, Budget, owner, Clock);
        var entries = new BucketEntryWriter(loader, Budget, owner, Clock);
        var cancellation = TestContext.Current.CancellationToken;

        return (command switch
        {
            SaveOwnerSettings save => new SaveOwnerSettingsHandler(loader, Budget, owner, Clock).Handle(save, cancellation),
            CreateBucket create => new CreateBucketHandler(loader, Budget, owner).Handle(create, cancellation),
            ArchiveBucket archive => new ArchiveBucketHandler(loader, Budget, Clock).Handle(archive, cancellation),
            AddOpeningBalance opening => new AddOpeningBalanceHandler(entries).Handle(opening, cancellation),
            AddDeposit deposit => new AddDepositHandler(entries).Handle(deposit, cancellation),
            AddSpend spend => new AddSpendHandler(entries).Handle(spend, cancellation),
            AddAdjustment adjustment => new AddAdjustmentHandler(entries).Handle(adjustment, cancellation),
            AddBorrow borrow => new AddBorrowHandler(writer).Handle(borrow, cancellation),
            AddRepayment repayment => new AddRepaymentHandler(writer).Handle(repayment, cancellation),
            AddTransfer transfer => new AddTransferHandler(writer).Handle(transfer, cancellation),
            CreatePlan plan => new CreatePlanHandler(writer).Handle(plan, cancellation),
            PausePlan pause => new PausePlanHandler(writer).Handle(pause, cancellation),
            SetBucketLimit limit => new SetBucketLimitHandler(writer).Handle(limit, cancellation),
            SetPlanEnd end =>new SetPlanEndHandler(writer).Handle(end, cancellation),
            ChangePlanPause change => new ChangePlanPauseHandler(writer).Handle(change, cancellation),
            PausePlans pauses => new PausePlansHandler(writer).Handle(pauses, cancellation),
            ChangePlanPauses changes => new ChangePlanPausesHandler(writer).Handle(changes, cancellation),
            WaiveShortfall waive => new WaiveShortfallHandler(writer).Handle(waive, cancellation),
            AllocatePayment allocation => new AllocatePaymentHandler(writer).Handle(allocation, cancellation),
            ReverseEntry reverse => new ReverseEntryHandler(writer, new JournalEntryDependencies()).Handle(reverse, cancellation),
            _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
        }).AsTask().GetAwaiter().GetResult();
    }

    /// <summary>Sends a command that must be accepted.</summary>
    public void Ok(object command)
    {
        var result = Send(command);
        result.IsSuccess.ShouldBeTrue($"{command.GetType().Name} was refused: {string.Join(", ", result.Errors.Select(error => error.Message))}");
    }

    /// <summary>Reads the report through the real handler, with today taken from the clock.</summary>
    public Task<Result<MonthlyReportDto>> ReportAsync(YearMonth? month = null, FakeFxRateProvider? rates = null)
    {
        Clock.Advance(TimeSpan.FromSeconds(1));
        return new GetMonthlyReportHandler(new BudgetStateLoader(Budget, Budget), rates ?? new FakeFxRateProvider(), Clock)
            .Handle(new GetMonthlyReport(month), TestContext.Current.CancellationToken).AsTask();
    }

    public Task<Result<NetWorthHistoryDto>> NetWorthAsync(YearMonth? from = null, YearMonth? to = null, FakeFxRateProvider? rates = null)
    {
        Clock.Advance(TimeSpan.FromSeconds(1));
        return new GetNetWorthHistoryHandler(Loader(), rates ?? new FakeFxRateProvider(), Clock)
            .Handle(new GetNetWorthHistory(from, to), TestContext.Current.CancellationToken).AsTask();
    }

    public Task<Result<BucketHistoryDto>> BucketHistoryAsync(Guid bucket, YearMonth? from = null, YearMonth? to = null)
    {
        Clock.Advance(TimeSpan.FromSeconds(1));
        return new GetBucketHistoryHandler(Loader(), Clock)
            .Handle(new GetBucketHistory(bucket, from, to), TestContext.Current.CancellationToken).AsTask();
    }

    public Task<Result<PlanVersusActualDto>> PlanVersusActualAsync(YearMonth? from = null, YearMonth? to = null, Guid? bucket = null)
    {
        Clock.Advance(TimeSpan.FromSeconds(1));
        return new GetPlanVersusActualHandler(Loader(), Clock)
            .Handle(new GetPlanVersusActual(from, to, bucket), TestContext.Current.CancellationToken).AsTask();
    }

    public Task<Result<AllocationSharesDto>> AllocationAsync(FakeFxRateProvider? rates = null)
    {
        Clock.Advance(TimeSpan.FromSeconds(1));
        return new GetAllocationSharesHandler(Loader(), rates ?? new FakeFxRateProvider(), Clock)
            .Handle(new GetAllocationShares(), TestContext.Current.CancellationToken).AsTask();
    }

    public Task<Result<BudgetOverviewDto>> OverviewAsync(FakeFxRateProvider? rates = null)
    {
        Clock.Advance(TimeSpan.FromSeconds(1));
        return new GetBudgetOverviewHandler(Loader(), rates ?? new FakeFxRateProvider(), Clock)
            .Handle(new GetBudgetOverview(), TestContext.Current.CancellationToken).AsTask();
    }

    private BudgetStateLoader Loader() => new(Budget, Budget);

    private Money Amount(Guid bucket, decimal amount) =>
        Money.From(amount, Budget.Buckets.Single(candidate => candidate.Id == bucket).Currency);
}
