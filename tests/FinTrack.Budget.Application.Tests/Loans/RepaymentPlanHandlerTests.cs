using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Loans;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;

namespace FinTrack.Budget.Application.Tests.Loans;

/// <summary>
/// <c>SetRepaymentPlan</c> (plan 1b B13) and the repayment-plan rules of <c>ReverseEntry</c> (B5, B8) against in-memory fakes: every
/// rule and its order, the first version from the past, later versions held to invariant 6 with the month, repeats, dependents and
/// the reversal's touched bucket. Today is 15 January 2026: December and November 2025 are past.
/// </summary>
public class RepaymentPlanHandlerTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly YearMonth January = new(2026, 1);
    private static readonly YearMonth December = new(2025, 12);
    private static readonly YearMonth November = new(2025, 11);

    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeBudgetStore store;
    private readonly FakeClock clock = new();
    private readonly Bucket cushion;
    private readonly Bucket holiday;
    private int stored;

    public RepaymentPlanHandlerTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeBudgetStore(log) { Settings = StoredSettings.Of(Currency.Pln, "Europe/Warsaw", "pl-PL") };
        cushion = StoredBuckets.Of(Guid.CreateVersion7(), "Cushion", Currency.Pln, 1, FakeClock.DefaultStart, BucketStatus.Active);
        holiday = StoredBuckets.Of(Guid.CreateVersion7(), "Holiday", Currency.Pln, 1, FakeClock.DefaultStart, BucketStatus.Active);
        store.Buckets.AddRange([cushion, holiday]);
        store.Journal.Add(Deposit.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, cushion.BucketId, Pln(5000m),
            new DateOnly(2025, 6, 1), Today, EntryInfo.None, FakeClock.DefaultStart.AddDays(-200)).Value);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SetRepaymentPlan_AppendsOneVersion_UnderTheVersionReadFirst()
    {
        var loan = Lend(1000m, new DateOnly(2025, 11, 10));
        ledger.Version = 7;
        var id = Guid.CreateVersion7();

        var result = await Send(new SetRepaymentPlan(id, loan.Id, Pln(250.5m), January, Today.AddDays(-1), "Back by summer", ["car"]));

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(["version", "settings", "buckets", "accounts", "journal", "version", "commit"]);
        var commit = ledger.Commits.ShouldHaveSingleItem();
        commit.ExpectedVersion.ShouldBe(7);
        commit.Saves.ShouldBeEmpty();
        var version = commit.Appends.ShouldHaveSingleItem().ShouldBeOfType<RepaymentPlanChanged>();
        version.Id.ShouldBe(id);
        version.LoanId.ShouldBe(loan.LoanId);
        version.Amount.ShouldBe(Pln(250.50m));
        version.From.ShouldBe(January);
        version.OccurredOn.ShouldBe(Today.AddDays(-1));
        version.Note.ShouldBe("Back by summer");
        version.Tags.ShouldBe(["car"]);
        version.GroupId.ShouldBeNull();
    }

    [Fact]
    public async Task AnUnknownLoan_AnotherEntry_AndAReversedBorrow_AreLoanNotFound()
    {
        var reversed = Lend(100m, new DateOnly(2025, 12, 1));
        Store(Reversal.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, reversed.EntryId, Today, Today, EntryInfo.None, FakeClock.DefaultStart.AddDays(-1)).Value);

        (await Set(Guid.CreateVersion7(), Pln(1m), January)).ShouldFailWith(BudgetErrorCodes.LoanNotFound, ErrorKind.NotFound);
        (await Set(store.Journal[0].Id, Pln(1m), January)).ShouldFailWith(BudgetErrorCodes.LoanNotFound, ErrorKind.NotFound);
        (await Set(reversed.Id, Pln(1m), January)).ShouldFailWith(BudgetErrorCodes.LoanNotFound, ErrorKind.NotFound);
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task AClosedLoan_IsRefused_BeforeEveryOtherRule()
    {
        var loan = Lend(100m, new DateOnly(2025, 12, 1));
        Store(Repayment.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, loan.LoanId, Pln(100m), null, Today.AddDays(-2), Today, EntryInfo.None,
            FakeClock.DefaultStart.AddDays(-2)).Value);

        (await Set(loan.Id, Pln(10m), January)).ShouldFailWith(BudgetErrorCodes.LoanClosed, ErrorKind.BusinessRule);
        (await Set(loan.Id, Money.From(0m, Currency.Eur), November)).ShouldFailWith(BudgetErrorCodes.LoanClosed, ErrorKind.BusinessRule);
        ledger.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheRules_AreCheckedInOrder_CurrencyMonthsThenTheEntrysOwn()
    {
        var loan = Lend(1000m, new DateOnly(2025, 12, 20));

        // Another currency before the months, the months before the entry's own rules (the writer checks the command's rules first).
        (await Set(loan.Id, Money.From(10m, Currency.Eur), November)).ShouldFailWith(BudgetErrorCodes.BucketCurrencyMismatch, ErrorKind.BusinessRule);
        (await Set(loan.Id, Pln(0m), November)).ShouldFailWith(BudgetErrorCodes.PlanMonthsInvalid, ErrorKind.Validation);
        (await Set(loan.Id, Pln(0m), December)).ShouldFailWith(ErrorCodes.MoneyAmountNotPositive, ErrorKind.Validation);
        (await Send(new SetRepaymentPlan(Guid.CreateVersion7(), loan.Id, Pln(10m), December, Today.AddDays(1), null, [])))
            .ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);
        ledger.Commits.ShouldBeEmpty();

        // The borrow's own month is the earliest start.
        (await Set(loan.Id, Pln(10m), December)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task TheFirstVersion_MayStartInThePast_AndALaterOneFromAPastMonthIsRefusedWithTheMonth()
    {
        var loan = Lend(1000m, new DateOnly(2025, 11, 10));
        (await Set(loan.Id, Pln(100m), November)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        var standing = State().RepaymentStandingOf(State().FindLoan(loan.LoanId)!)!;
        standing.ExpectedByNow.ShouldBe(Pln(300m));
        standing.Behind.ShouldBe(Pln(300m));

        (await Set(loan.Id, Pln(200m), December)).ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule)
            .Parameters["month"].ShouldBe("2025-12");
        (await Set(loan.Id, Pln(200m), January)).IsSuccess.ShouldBeTrue();
        ledger.Commits.Count.ShouldBe(2);
    }

    [Fact]
    public async Task APastVersionThatChangesNothingBelowThePrincipal_IsAccepted()
    {
        // 150 a month from November on 300: November 150, December 300. More from December changes nothing anyone sees.
        var loan = Lend(300m, new DateOnly(2025, 11, 10));
        (await Set(loan.Id, Pln(150m), November)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await Set(loan.Id, Pln(400m), December)).IsSuccess.ShouldBeTrue();
        (await Set(loan.Id, Pln(100m), December)).ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule)
            .Parameters["month"].ShouldBe("2025-12");
    }

    [Fact]
    public async Task ABackdatedRepayment_IsNotHeldToInvariant6()
    {
        var loan = Lend(1000m, new DateOnly(2025, 11, 10));
        (await Set(loan.Id, Pln(100m), November)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await new AddRepaymentHandler(Writer()).Handle(new AddRepayment(Guid.CreateVersion7(), loan.Id, Pln(250m), new DateOnly(2025, 11, 20), null, null, null, []), Cancellation))
            .IsSuccess.ShouldBeTrue();
        StoreCommits();
        State().RepaymentStandingOf(State().FindLoan(loan.LoanId)!)!.Behind.ShouldBe(Pln(50m));
    }

    [Fact]
    public async Task ARepeat_WritesNothing_OtherContentIsIdReused_AndARepeatAfterTheLoanWasReversedStillSucceeds()
    {
        var loan = Lend(1000m, new DateOnly(2025, 12, 10));
        var command = new SetRepaymentPlan(Guid.CreateVersion7(), loan.Id, Pln(100m), January, Today, null, []);
        (await Send(command)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await Send(command)).IsSuccess.ShouldBeTrue();
        (await Send(command with { Amount = Pln(101m) })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { From = new YearMonth(2026, 2) })).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        ledger.Commits.Count.ShouldBe(1);

        // The version starts this month, so it can be reversed; then the borrow can be too.
        (await Reverse(command.Id)).IsSuccess.ShouldBeTrue();
        StoreCommits();
        (await Reverse(loan.Id)).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await Send(command)).IsSuccess.ShouldBeTrue();
        ledger.Commits.Count.ShouldBe(3);
    }

    [Fact]
    public async Task ABorrowWithAnEffectiveVersion_HasDependents_AndTheVersionItselfHasNone()
    {
        var loan = Lend(1000m, new DateOnly(2025, 12, 10));
        var version = Guid.CreateVersion7();
        (await Send(new SetRepaymentPlan(version, loan.Id, Pln(100m), January, Today, null, []))).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await Reverse(loan.Id)).ShouldFailWith(BudgetErrorCodes.EntryHasDependents, ErrorKind.BusinessRule);
        (await Reverse(version)).IsSuccess.ShouldBeTrue();
        StoreCommits();
        (await Reverse(loan.Id)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ReversingAScheduleWithPastExpectedFigures_IsRefusedWithTheFirstMonth()
    {
        var loan = Lend(1000m, new DateOnly(2025, 11, 10));
        var version = Guid.CreateVersion7();
        (await Send(new SetRepaymentPlan(version, loan.Id, Pln(100m), December, Today, null, []))).IsSuccess.ShouldBeTrue();
        StoreCommits();

        (await Reverse(version)).ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule).Parameters["month"].ShouldBe("2025-12");
        (await Reverse(loan.Id)).ShouldFailWith(BudgetErrorCodes.EntryHasDependents, ErrorKind.BusinessRule);
        ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task ReversingAVersionOnAnArchivedLender_IsBucketArchived()
    {
        var old = StoredBuckets.Of(Guid.CreateVersion7(), "Old", Currency.Pln, 2, FakeClock.DefaultStart, BucketStatus.Archived);
        store.Buckets.Add(old);
        var borrow = Store(Domain.Journal.Borrow.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, old.BucketId, Pln(1m), null,
            Today.AddDays(-3), Today, EntryInfo.None, FakeClock.DefaultStart.AddDays(-3)).Value);
        var version = Store(RepaymentPlanChanged.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, borrow.LoanId, Pln(1m), January,
            Today.AddDays(-3), Today, EntryInfo.None, FakeClock.DefaultStart.AddDays(-3)).Value);

        (await Reverse(version.Id)).ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule);
    }

    [Fact]
    public void TheValidator_ChecksTheShapeOnly()
    {
        var valid = new SetRepaymentPlan(Guid.CreateVersion7(), Guid.CreateVersion7(), Pln(0m), November, Today, "Plan", ["car"]);
        var validator = new SetRepaymentPlanValidator();

        validator.Validate(valid).IsValid.ShouldBeTrue();
        validator.Validate(valid with { LoanId = Guid.Empty }).Errors.ShouldContain(error => error.PropertyName == "LoanId" && error.ErrorCode == "NotEmptyValidator");
        validator.Validate(valid with { Amount = null! }).Errors.ShouldContain(error => error.PropertyName == "Amount" && error.ErrorCode == "NotNullValidator");
        validator.Validate(valid with { Note = " x" }).Errors.ShouldContain(error => error.PropertyName == "Note" && error.ErrorCode == "NoSurroundingWhiteSpace");
        validator.Validate(valid with { Tags = ["a", "a"] }).IsValid.ShouldBeFalse();
    }

    // A borrow from Cushion into Holiday, stored as if committed earlier.
    private Borrow Lend(decimal principal, DateOnly on) =>
        Store(Domain.Journal.Borrow.Create(JournalEntryId.From(Guid.CreateVersion7()), FakeOwnerContext.Owner, cushion.BucketId, Pln(principal), holiday.BucketId,
            on, Today, EntryInfo.None, FakeClock.DefaultStart.AddDays(-100).AddSeconds(store.Journal.Count)).Value);

    private T Store<T>(T entry)
        where T : JournalEntry
    {
        store.Journal.Add(entry);
        return entry;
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

    private Task<FluentResults.Result> Set(Guid loan, Money amount, YearMonth from) =>
        Send(new SetRepaymentPlan(Guid.CreateVersion7(), loan, amount, from, Today, null, []));

    private Task<FluentResults.Result> Send(SetRepaymentPlan command) =>
        new SetRepaymentPlanHandler(Writer()).Handle(command, Cancellation).AsTask();

    private Task<FluentResults.Result> Reverse(Guid target)
    {
        clock.Advance(TimeSpan.FromSeconds(1));
        return new ReverseEntryHandler(Writer(), new JournalEntryDependencies()).Handle(new ReverseEntry(Guid.CreateVersion7(), target, Today, null, []), Cancellation).AsTask();
    }

    private JournalWriter Writer() => new(new BudgetStateLoader(ledger, store), ledger, new FakeOwnerContext(), clock);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
