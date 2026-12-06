using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using ContractDirection = FinTrack.Budget.Contracts.V1.Journal.AdjustmentDirection;
using DomainPlans = FinTrack.Budget.Domain.Plans;

namespace FinTrack.Budget.Application.Tests.Buckets;

/// <summary>
/// <c>SetBucketLimit</c>, the limit check of deposits, transfers in and borrows into a bucket, and a deposit with a limit raise
/// (plan 1b B12, B8, B15) against in-memory fakes: every rule and its order, the date of a refusal, the exempt entries, repeats,
/// invariant 6 with the month, reversals, archiving and the journal. Today is 15 January 2026.
/// </summary>
public class LimitHandlerTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly YearMonth November = new(2025, 11);

    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeBudgetStore store;
    private readonly FakeClock clock = new();
    private readonly Bucket cushion;
    private readonly Bucket holiday;
    private readonly Bucket unallocated = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, Currency.Pln);
    private int stored;

    public LimitHandlerTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeBudgetStore(log) { Settings = StoredSettings.Of(Currency.Pln, "Europe/Warsaw", "pl-PL") };
        cushion = StoredBuckets.Of(Guid.CreateVersion7(), "Cushion", Currency.Pln, 1, FakeClock.DefaultStart, BucketStatus.Active);
        holiday = StoredBuckets.Of(Guid.CreateVersion7(), "Holiday", Currency.Pln, 1, FakeClock.DefaultStart, BucketStatus.Active);
        store.Buckets.AddRange([cushion, holiday, unallocated]);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ALimit_IsWrittenAsALimitChanged_AndItsRemovalWithoutALimit()
    {
        var id = Guid.CreateVersion7();

        (await Send(new SetBucketLimit(id, cushion.Id, Pln(5000m), Today.AddDays(-1), "House", ["goal"]))).IsSuccess.ShouldBeTrue();

        log.Calls.ShouldBe(["version", "settings", "buckets", "accounts", "journal", "version", "commit"]);
        var changed = ledger.Commits[^1].Appends.ShouldHaveSingleItem().ShouldBeOfType<LimitChanged>();
        (changed.Id, changed.BucketId, changed.Limit, changed.OccurredOn, changed.Note, changed.GroupId).ShouldBe((id, cushion.BucketId, Pln(5000m), Today.AddDays(-1), "House", (Guid?)null));
        changed.Tags.ShouldBe(["goal"]);
        StoreCommits();
        State().LimitOn(cushion.BucketId, Today).ShouldBe(Pln(5000m));

        (await SetLimit(cushion, null)).IsSuccess.ShouldBeTrue();
        ledger.Commits[^1].Appends.ShouldHaveSingleItem().ShouldBeOfType<LimitChanged>().Limit.ShouldBeNull();
        StoreCommits();
        State().LimitOn(cushion.BucketId, Today).ShouldBeNull();
    }

    [Fact]
    public async Task RemovingAnAbsentLimit_AndALimitOnAnInvestmentBucket_AreAllowed()
    {
        var shares = StoredBuckets.Of(Guid.CreateVersion7(), "Shares", Currency.Pln, FakeClock.DefaultStart, BucketStatus.Active, BucketKind.Investment, InvestmentProfile.RealValueAssets, BucketSystemRole.None);
        store.Buckets.Add(shares);

        (await SetLimit(holiday, null)).IsSuccess.ShouldBeTrue();
        (await SetLimit(shares, 100m)).IsSuccess.ShouldBeTrue();
        ledger.Commits.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ALimit_NeedsAUsersActiveBucketInItsCurrency_CheckedInThisOrder_BeforeItsOwnRules()
    {
        var archived = StoredBuckets.Of(Guid.CreateVersion7(), "Old", Currency.Pln, 2, FakeClock.DefaultStart, BucketStatus.Archived);
        store.Buckets.Add(archived);

        (await Send(new SetBucketLimit(Guid.CreateVersion7(), Guid.CreateVersion7(), Pln(1m), Today, null, []))).ShouldFailWith(BudgetErrorCodes.BucketNotFound, ErrorKind.NotFound);
        (await Send(new SetBucketLimit(Guid.CreateVersion7(), unallocated.Id, Money.From(1m, Currency.Eur), Today, null, []))).ShouldFailWith(BudgetErrorCodes.BucketSystemBucket, ErrorKind.BusinessRule);
        (await Send(new SetBucketLimit(Guid.CreateVersion7(), unallocated.Id, null, Today, null, []))).ShouldFailWith(BudgetErrorCodes.BucketSystemBucket, ErrorKind.BusinessRule);
        (await Send(new SetBucketLimit(Guid.CreateVersion7(), archived.Id, Money.From(0m, Currency.Eur), Today, null, []))).ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
        (await Send(new SetBucketLimit(Guid.CreateVersion7(), cushion.Id, Money.From(0m, Currency.Eur), Today, null, []))).ShouldFailWith(BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        (await Send(new SetBucketLimit(Guid.CreateVersion7(), cushion.Id, Pln(0m), Today.AddDays(1), null, []))).Errors.Cast<AppError>().Select(error => error.Code)
            .ShouldBe([ErrorCodes.MoneyAmountNotPositive, BudgetErrorCodes.EntryDateInFuture]);
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARepeatedLimit_WritesNothing_AndOtherContent_IsIdReused()
    {
        var command = new SetBucketLimit(Guid.CreateVersion7(), cushion.Id, Pln(100m), Today, null, []);
        (await Send(command)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await Send(command)).IsSuccess.ShouldBeTrue();
        (await Send(command with { Limit = Pln(101m) })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { Limit = null })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task ADepositAboveTheLimit_IsRefusedWithItsDate_AndOneUpToTheLimitIsNot()
    {
        await StoredLimit(cushion, 100m, Today.AddDays(-10));
        (await Deposit(cushion, 60m, Today.AddDays(-5))).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await Deposit(cushion, 40.01m, Today.AddDays(-3))).ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule)
            .Parameters["date"].ShouldBe("2026-01-12");
        (await Deposit(cushion, 40m, Today.AddDays(-3))).IsSuccess.ShouldBeTrue();
        ledger.Commits.Count.ShouldBe(3);
    }

    [Fact]
    public async Task ABackdatedDeposit_IsJudgedByTheLimitOfItsOwnDate()
    {
        await StoredLimit(cushion, 100m, Today.AddDays(-10));
        await StoredLimit(cushion, 50m, Today.AddDays(-5));

        (await Deposit(cushion, 80m, Today.AddDays(-7))).IsSuccess.ShouldBeTrue();
        (await Deposit(cushion, 80m, Today.AddDays(-5))).ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule)
            .Parameters["date"].ShouldBe("2026-01-10");
    }

    [Fact]
    public async Task ATransferInAndABorrowInto_AboveTheLimit_AreRefusedWithTheirDate()
    {
        (await Deposit(holiday, 500m, Today.AddDays(-10))).IsSuccess.ShouldBeTrue();
        StoreCommits();
        await StoredLimit(cushion, 100m, Today.AddDays(-10));

        (await Send(new AddTransfer(Guid.CreateVersion7(), Pln(101m), Pln(101m), null, Today.AddDays(-2), holiday.Id, null, cushion.Id, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule).Parameters["date"].ShouldBe("2026-01-13");
        (await Send(new AddBorrow(Guid.CreateVersion7(), holiday.Id, Pln(101m), Today.AddDays(-1), cushion.Id, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule).Parameters["date"].ShouldBe("2026-01-14");

        // Out of the limited bucket, or a borrow from it, is not checked.
        await StoredLimit(holiday, 1m, Today.AddDays(-9));
        (await Send(new AddBorrow(Guid.CreateVersion7(), holiday.Id, Pln(100m), Today, cushion.Id, null, null, []))).IsSuccess.ShouldBeTrue();
        ledger.Commits.Count.ShouldBe(4);
    }

    [Fact]
    public async Task InsufficientFunds_IsReportedBeforeTheLimit()
    {
        await StoredLimit(cushion, 10m, Today.AddDays(-10));

        (await Send(new AddTransfer(Guid.CreateVersion7(), Pln(20m), Pln(20m), null, Today, holiday.Id, null, cushion.Id, null, null, [])))
            .ShouldFailWith(BudgetErrorCodes.BucketInsufficientFunds, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task OpeningBalancesAdjustmentsReversalsAndRepayments_IntoAFullBucket_AreAccepted()
    {
        (await Send(new AddOpeningBalance(Guid.CreateVersion7(), Pln(500m), Today.AddDays(-20), cushion.Id, null, null, []))).IsSuccess.ShouldBeTrue();
        StoreCommits();
        await StoredLimit(cushion, 500m, Today.AddDays(-20));
        var spend = Guid.CreateVersion7();
        (await new AddSpendHandler(Entries()).Handle(new AddSpend(spend, Pln(50m), Today.AddDays(-10), cushion.Id, null, null, []), Cancellation)).IsSuccess.ShouldBeTrue();
        var loan = Guid.CreateVersion7();
        (await Send(new AddBorrow(loan, cushion.Id, Pln(200m), Today.AddDays(-10), null, null, null, []))).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await new AddAdjustmentHandler(Entries()).Handle(new AddAdjustment(Guid.CreateVersion7(), Pln(50m), ContractDirection.Increase, Today.AddDays(-9), cushion.Id, null, "Counted", []), Cancellation))
            .IsSuccess.ShouldBeTrue();
        StoreCommits();
        (await Reverse(spend)).IsSuccess.ShouldBeTrue();
        StoreCommits();
        (await new AddRepaymentHandler(Writer()).Handle(new AddRepayment(Guid.CreateVersion7(), loan, Pln(200m), Today, null, null, null, []), Cancellation)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        var balance = State().BalanceOf(cushion.BucketId);
        balance.NetContributed.ShouldBe(Pln(550m));
        balance.OutstandingPrincipal.ShouldBe(Pln(0m));
        (await Deposit(cushion, 0.01m, Today)).ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task LoweringTheLimitBelowWhatTheBucketHolds_IsAllowed_AlsoOnTheDayOfADeposit()
    {
        await StoredLimit(cushion, 300m, Today.AddDays(-10));
        (await Deposit(cushion, 250m, Today.AddDays(-2))).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await SetLimit(cushion, 100m, Today.AddDays(-2))).IsSuccess.ShouldBeTrue();
        StoreCommits();
        (await SetLimit(cushion, 50m, Today.AddDays(-5))).IsSuccess.ShouldBeTrue();
        StoreCommits();

        State().LimitOn(cushion.BucketId, Today).ShouldBe(Pln(100m));
        (await Deposit(cushion, 1m, Today)).ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task ADepositWithARaise_WritesBothEntriesInOneCommit_DatedAlike_WithOneGroup()
    {
        await StoredLimit(cushion, 100m, Today.AddDays(-10));
        var (id, raise, group) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());

        (await Send(new AddDeposit(id, Pln(150m), Today.AddDays(-3), cushion.Id, null, "Bonus", ["work"], null, new RaiseLimit(raise, Pln(150m)), group)))
            .IsSuccess.ShouldBeTrue();

        var appends = ledger.Commits[^1].Appends.Cast<JournalEntry>().ToList();
        appends.Select(entry => entry.Id).ShouldBe([id, raise]);
        appends.ShouldAllBe(entry => entry.GroupId == group && entry.OccurredOn == Today.AddDays(-3) && entry.RecordedAt == FakeClock.DefaultStart);
        var deposit = appends[0].ShouldBeOfType<Deposit>();
        (deposit.Amount, deposit.Note).ShouldBe((Pln(150m), "Bonus"));
        var changed = appends[1].ShouldBeOfType<LimitChanged>();
        (changed.BucketId, changed.Limit, changed.Note).ShouldBe((cushion.BucketId, Pln(150m), (string?)null));
        changed.Tags.ShouldBeEmpty();
        StoreCommits();
        State().LimitOn(cushion.BucketId, Today).ShouldBe(Pln(150m));
    }

    [Fact]
    public async Task ARepeatedDepositWithARaise_WritesNothing_AndAPartOrAChange_IsIdReused()
    {
        await StoredLimit(cushion, 100m, Today.AddDays(-10));
        var command = new AddDeposit(Guid.CreateVersion7(), Pln(150m), Today, cushion.Id, null, null, [], null, new RaiseLimit(Guid.CreateVersion7(), Pln(200m)), Guid.CreateVersion7());
        (await Send(command)).IsSuccess.ShouldBeTrue();
        StoreCommits();
        clock.Advance(TimeSpan.FromMinutes(5));

        (await Send(command)).IsSuccess.ShouldBeTrue();
        (await Send(command with { RaiseLimit = null, GroupId = null })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { RaiseLimit = command.RaiseLimit! with { Limit = Pln(300m) } })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { RaiseLimit = command.RaiseLimit! with { Id = Guid.CreateVersion7() } })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { Id = Guid.CreateVersion7() })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        ledger.Commits.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ARaiseTooLow_LeavesTheDepositAboveTheLimit_AndARaiseOnUnallocated_IsRefused()
    {
        await StoredLimit(cushion, 100m, Today.AddDays(-10));

        (await Send(new AddDeposit(Guid.CreateVersion7(), Pln(150m), Today.AddDays(-1), cushion.Id, null, null, [], null, new RaiseLimit(Guid.CreateVersion7(), Pln(149.99m)), Guid.CreateVersion7())))
            .ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule).Parameters["date"].ShouldBe("2026-01-14");
        (await Send(new AddDeposit(Guid.CreateVersion7(), Pln(150m), Today, null, Currency.Pln, null, [], null, new RaiseLimit(Guid.CreateVersion7(), Pln(200m)), Guid.CreateVersion7())))
            .ShouldFailWith(BudgetErrorCodes.BucketSystemBucket, ErrorKind.BusinessRule);
        (await Send(new AddDeposit(Guid.CreateVersion7(), Pln(150m), Today, cushion.Id, null, null, [], null, new RaiseLimit(Guid.CreateVersion7(), Pln(0m)), Guid.CreateVersion7())))
            .ShouldFailWith(ErrorCodes.MoneyAmountNotPositive, ErrorKind.Validation);
        ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task ADepositWithARaiseIntoABucketWithoutALimit_SetsOne()
    {
        (await Send(new AddDeposit(Guid.CreateVersion7(), Pln(10m), Today, holiday.Id, null, null, [], null, new RaiseLimit(Guid.CreateVersion7(), Pln(10m)), Guid.CreateVersion7())))
            .IsSuccess.ShouldBeTrue();
        StoreCommits();

        State().LimitOn(holiday.BucketId, Today).ShouldBe(Pln(10m));
    }

    [Fact]
    public async Task ABackdatedDepositWithARaise_IsNotRefusedBecauseItsDepositChangesAPastCap()
    {
        var plan = await NewPlan(cushion, 100m, November);
        await StoredLimit(cushion, 600m, new DateOnly(2025, 11, 1));

        // The deposit fills the bucket by the end of November, so December's cap changes; the raise to 700 keeps December's room at zero.
        (await Send(new AddDeposit(Guid.CreateVersion7(), Pln(700m), new DateOnly(2025, 11, 20), cushion.Id, null, null, [], null, new RaiseLimit(Guid.CreateVersion7(), Pln(700m)), Guid.CreateVersion7())))
            .IsSuccess.ShouldBeTrue();
        StoreCommits();

        Standing(plan).Periods.Select(period => period.Accrued.Amount).ShouldBe([100m, 0m, 0m]);
    }

    [Fact]
    public async Task ARaiseThatChangesAPastCap_IsRefusedWithTheMonth()
    {
        await NewPlan(cushion, 100m, November);
        await StoredLimit(cushion, 600m, new DateOnly(2025, 11, 1));

        (await Send(new AddDeposit(Guid.CreateVersion7(), Pln(700m), new DateOnly(2025, 11, 20), cushion.Id, null, null, [], null, new RaiseLimit(Guid.CreateVersion7(), Pln(750m)), Guid.CreateVersion7())))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2025-12");
    }

    [Fact]
    public async Task APastDatedLimitThatChangesAPastCap_IsRefusedWithTheMonth_AndOneDatedTodayIsNot()
    {
        var plan = await NewPlan(cushion, 100m, November);

        (await SetLimit(cushion, 50m, new DateOnly(2025, 12, 1))).ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule)
            .Parameters["month"].ShouldBe("2025-12");
        (await SetLimit(cushion, 50m, new DateOnly(2025, 12, 2))).IsSuccess.ShouldBeTrue();
        StoreCommits();

        Standing(plan).Periods.Select(period => period.Accrued.Amount).ShouldBe([100m, 100m, 50m]);
        (await SetLimit(cushion, null, Today)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ReversingALimit_IsHeldToInvariant6_OnceItCappedAMonthThatHasPassed()
    {
        await NewPlan(cushion, 100m, November);
        var limit = await StoredLimit(cushion, 50m, new DateOnly(2026, 1, 2));

        // Today is 18 March 2026: the limit capped February, which has passed.
        clock.Advance(TimeSpan.FromDays(31));
        clock.Advance(TimeSpan.FromDays(31));
        (await Reverse(limit)).ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2026-02");
    }

    [Fact]
    public async Task ReversingARaise_IsAllowed_ThoughEarlierDepositsAreNowAboveTheLimit()
    {
        await StoredLimit(holiday, 100m, Today.AddDays(-10));
        var raise = await StoredLimit(holiday, 200m, Today.AddDays(-5));
        (await Deposit(holiday, 150m, Today.AddDays(-4))).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await Reverse(raise)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        State().LimitBreaches.ShouldHaveSingleItem().BucketId.ShouldBe(holiday.BucketId);
        (await Deposit(holiday, 1m, Today)).ShouldFailWith(BudgetErrorCodes.BucketLimitExceeded, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task ALimit_HasNoDependents_AndItsReversalTouchesItsBucket()
    {
        var limit = await StoredLimit(cushion, 100m, Today);
        var other = await StoredLimit(holiday, 100m, Today);
        store.Buckets[1] = StoredBuckets.Of(holiday.Id, "Holiday", Currency.Pln, 2, FakeClock.DefaultStart, BucketStatus.Archived);

        (await Reverse(other)).ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
        (await Reverse(limit)).IsSuccess.ShouldBeTrue();
        new JournalEntryDependencies().HasDependents(store.Journal.Single(entry => entry.Id == limit), (await new BudgetStateLoader(ledger, store).LoadAsync(Cancellation)).Value)
            .ShouldBeFalse();
    }

    [Fact]
    public async Task APlanAtItsLimit_StillBlocksArchiving()
    {
        var plan = await NewPlan(holiday, 100m, new YearMonth(2026, 1));
        (await Deposit(holiday, 1m, new DateOnly(2025, 12, 31))).IsSuccess.ShouldBeTrue();
        StoreCommits();
        await StoredLimit(holiday, 1m, new DateOnly(2026, 1, 1));

        Standing(plan).Status.ShouldBe(DomainPlans.PlanStatus.LimitReached);
        (await new ArchiveBucketHandler(new BudgetStateLoader(ledger, store), ledger, clock).Handle(new ArchiveBucket(holiday.Id), Cancellation))
            .ShouldFailWith(BudgetErrorCodes.BucketHasActivePlan, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task TheJournal_ShowsLimitsWithTheirBucketAndLimit_AndTheBucketFilterKeepsThem()
    {
        var set = await StoredLimit(cushion, 250m, Today.AddDays(-1));
        var removed = Guid.CreateVersion7();
        (await Send(new SetBucketLimit(removed, cushion.Id, null, Today, null, []))).IsSuccess.ShouldBeTrue();
        StoreCommits();
        var reversal = Guid.CreateVersion7();
        (await new ReverseEntryHandler(Writer(), new JournalEntryDependencies()).Handle(new ReverseEntry(reversal, removed, Today, null, []), Cancellation)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        var page = (await Journal(cushion.Id)).Entries.ToDictionary(entry => entry.Id);
        page.Keys.ShouldBe([set, removed, reversal], ignoreOrder: true);
        var first = page[set];
        (first.Type, first.BucketId, first.Amount, first.Limit, first.PlanId, first.FromBucketId).ShouldBe((JournalEntryType.LimitChanged, cushion.Id, (Money?)null, Pln(250m), (Guid?)null, (Guid?)null));
        var second = page[removed];
        (second.Type, second.BucketId, second.Amount, second.Limit, second.ReversedBy).ShouldBe((JournalEntryType.LimitChanged, cushion.Id, (Money?)null, (Money?)null, reversal));
        (await Journal(holiday.Id)).Entries.ShouldBeEmpty();
    }

    // A plan created through the handler, dated two weeks back, and stored so later commands see it.
    private async Task<DomainPlans.PlanId> NewPlan(Bucket bucket, decimal amount, YearMonth from)
    {
        var id = Guid.CreateVersion7();
        (await new CreatePlanHandler(Writer()).Handle(new CreatePlan(id, bucket.Id, Pln(amount), from, null, Today.AddDays(-14), null, []), Cancellation)).IsSuccess.ShouldBeTrue();
        StoreCommits();
        return DomainPlans.PlanId.From(id);
    }

    // A limit set through the handler and stored.
    private async Task<Guid> StoredLimit(Bucket bucket, decimal? limit, DateOnly on)
    {
        var id = Guid.CreateVersion7();
        (await Send(new SetBucketLimit(id, bucket.Id, limit is { } value ? Pln(value) : null, on, null, []))).IsSuccess.ShouldBeTrue();
        StoreCommits();
        return id;
    }

    private void StoreCommits()
    {
        foreach (var commit in ledger.Commits.Skip(stored))
        {
            store.Journal.AddRange(commit.Appends.Cast<JournalEntry>());
        }

        stored = ledger.Commits.Count;
    }

    private BudgetState State() => BudgetState.Replay(store.Buckets, store.Journal, Today);

    private DomainPlans.PlanStanding Standing(DomainPlans.PlanId plan) => State().StandingOf(State().FindPlan(plan)!);

    private async Task<JournalPageDto> Journal(Guid bucketId) =>
        (await new GetJournalHandler(new BudgetStateLoader(ledger, store)).Handle(new GetJournal(Limit: 50, BucketId: bucketId), Cancellation)).Value;

    private Task<FluentResults.Result> SetLimit(Bucket bucket, decimal? limit, DateOnly? on = null) =>
        Send(new SetBucketLimit(Guid.CreateVersion7(), bucket.Id, limit is { } value ? Pln(value) : null, on ?? Today, null, []));

    private Task<FluentResults.Result> Deposit(Bucket bucket, decimal amount, DateOnly on) =>
        Send(new AddDeposit(Guid.CreateVersion7(), Pln(amount), on, bucket.Id, null, null, []));

    private Task<FluentResults.Result> Send(SetBucketLimit command) => new SetBucketLimitHandler(Writer()).Handle(command, Cancellation).AsTask();

    private Task<FluentResults.Result> Send(AddDeposit command) => new AddDepositHandler(Entries()).Handle(command, Cancellation).AsTask();

    private Task<FluentResults.Result> Send(AddTransfer command) => new AddTransferHandler(Writer()).Handle(command, Cancellation).AsTask();

    private Task<FluentResults.Result> Send(AddBorrow command) => new AddBorrowHandler(Writer()).Handle(command, Cancellation).AsTask();

    private Task<FluentResults.Result> Send(AddOpeningBalance command) => new AddOpeningBalanceHandler(Entries()).Handle(command, Cancellation).AsTask();

    private Task<FluentResults.Result> Reverse(Guid target) =>
        new ReverseEntryHandler(Writer(), new JournalEntryDependencies()).Handle(new ReverseEntry(Guid.CreateVersion7(), target, Today, null, []), Cancellation).AsTask();

    private JournalWriter Writer() => new(new BudgetStateLoader(ledger, store), ledger, new FakeOwnerContext(), clock);

    private BucketEntryWriter Entries() => new(new BudgetStateLoader(ledger, store), ledger, new FakeOwnerContext(), clock);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
