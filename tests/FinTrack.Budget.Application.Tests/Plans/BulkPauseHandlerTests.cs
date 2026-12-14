using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Application.Tests.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using ContractPauseMode = FinTrack.Budget.Contracts.V1.Plans.PauseMode;
using DomainPlans = FinTrack.Budget.Domain.Plans;

namespace FinTrack.Budget.Application.Tests.Plans;

/// <summary>
/// <c>PausePlans</c> and <c>ChangePlanPauses</c> (plan 2 step 10, C12) through the real handlers and writer against an in-memory Budget:
/// scenario row 6, every per-line refusal with its <c>planId</c> and which line is named first, invariant 6 with the plan named, the shared
/// refusals without one, the single commands' answers unchanged, every repeat case, and the bulk and single pauses changed and reversed
/// each other's way. Today is 8 December 2026 (M); M-1 is November and M-2 October.
/// </summary>
public class BulkPauseHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly YearMonth M = new(2026, 12);
    private static readonly YearMonth M1 = new(2026, 11);
    private static readonly YearMonth M2 = new(2026, 10);
    private static readonly YearMonth Next = new(2027, 1);
    private static readonly YearMonth NextButOne = new(2027, 2);
    private static readonly YearMonth Later = new(2027, 3);
    private static readonly YearMonth Latest = new(2027, 4);

    // Rows 1 to 5 of the scenario: Cushion, Car (PLN) and Holiday (EUR) with their openings, plans of Car (500,00) and Holiday (100,00)
    // from M-2 with their deposits. Car and Holiday accrued in M-1, so a pause from M-1 changes a month that has passed.
    private sealed class Scenario
    {
        public Scenario()
        {
            Budget = new ReportBudget(Now).WithSettings(Currency.Pln);
            Cushion = Budget.Bucket("Cushion", Currency.Pln);
            Car = Budget.Bucket("Car", Currency.Pln);
            Holiday = Budget.Bucket("Holiday", Currency.Eur);
            Budget.Opening(Cushion, 10_000m, new DateOnly(2026, 10, 1));
            Budget.Opening(Car, 2_000m, new DateOnly(2026, 10, 1));
            Budget.Opening(Holiday, 500m, new DateOnly(2026, 10, 1));
            CarPlan = Budget.Plan(Car, 500m, M2, Today);
            HolidayPlan = Budget.Plan(Holiday, 100m, M2, Today);
            Budget.Deposit(Car, 500m, new DateOnly(2026, 10, 15), CarPlan);
            Budget.Deposit(Car, 300m, new DateOnly(2026, 11, 15), CarPlan);
        }

        public ReportBudget Budget { get; }

        public Guid Cushion { get; }

        public Guid Car { get; }

        public Guid Holiday { get; }

        public Guid CarPlan { get; }

        public Guid HolidayPlan { get; }

        public int Entries => Budget.Budget.Journal.Count;

        public long Version => Budget.Budget.Version;

        public IEnumerable<T> Written<T>()
            where T : JournalEntry => Budget.Budget.Journal.OfType<T>();

        public BudgetState State() => BudgetState.Replay(Budget.Budget.Buckets, Budget.Budget.Journal, Today);

        public DomainPlans.Plan PlanOf(Guid plan) => State().FindPlan(DomainPlans.PlanId.From(plan))!;
    }

    private static PausePlans Pause(YearMonth from, YearMonth? to, ContractPauseMode mode, params (Guid Plan, Guid Pause)[] lines) =>
        new(Guid.CreateVersion7(), from, to, mode, Today, [.. lines.Select(line => new PausePlansLine(line.Plan, line.Pause))], null, []);

    private static (Guid Plan, Guid Pause) Line(Guid plan) => (plan, Guid.CreateVersion7());

    private static string Id(Guid id) => id.ToString("D");

    private static ChangePlanPausesLine Change(Guid plan, Guid pause, YearMonth from, YearMonth? to, ContractPauseMode mode = ContractPauseMode.Skip) =>
        new(Guid.CreateVersion7(), plan, pause, from, mode, to);

    private static ChangePlanPauses Changes(params ChangePlanPausesLine[] lines) => new(Guid.CreateVersion7(), Today, lines, null, []);

    // ---- PausePlans: scenario row 6 -----------------------------------------------------------------------------------------------------

    [Fact]
    public void PausingAllPlansFromLastMonth_IsRefusedNamingThatMonthAndTheFirstPlan_AndNothingIsWritten()
    {
        var scenario = new Scenario();
        var entries = scenario.Entries;
        var version = scenario.Version;

        var error = scenario.Budget.Send(Pause(M1, null, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(scenario.HolidayPlan)))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);

        error.Parameters["month"].ShouldBe("2026-11");
        error.Parameters["planId"].ShouldBe(Id(scenario.CarPlan));
        error.Parameters.Count.ShouldBe(2);
        (scenario.Entries, scenario.Version).ShouldBe((entries, version));
    }

    [Fact]
    public void PausingAllPlansForTheCurrentMonthOnly_WritesTwoEntriesInOneGroup_AndBothPlansAreSkipped()
    {
        var scenario = new Scenario();
        var group = Guid.CreateVersion7();
        var carPause = Guid.CreateVersion7();
        var holidayPause = Guid.CreateVersion7();
        var command = new PausePlans(
            group, M, M, ContractPauseMode.Skip, Today,
            [new PausePlansLine(scenario.CarPlan, carPause), new PausePlansLine(scenario.HolidayPlan, holidayPause)], "Quiet month", ["pause"]);

        scenario.Budget.Ok(command);

        var written = scenario.Written<PlanPaused>().ToList();
        written.Select(entry => entry.Id).ShouldBe([carPause, holidayPause]);
        written.ShouldAllBe(entry => entry.GroupId == group && entry.Note == "Quiet month" && entry.Tags.SequenceEqual(new[] { "pause" }) && entry.Source == EntrySource.Manual);
        written.Select(entry => entry.PlanId.Value).ShouldBe([scenario.CarPlan, scenario.HolidayPlan]);
        written.ShouldAllBe(entry => entry.From == M && entry.To == M && entry.Mode == DomainPlans.PauseMode.Skip && entry.OccurredOn == Today);
        foreach (var plan in new[] { scenario.CarPlan, scenario.HolidayPlan })
        {
            var current = scenario.PlanOf(plan);
            scenario.State().StandingOf(current).Status.ShouldBe(DomainPlans.PlanStatus.Paused);
            current.PauseIn(M)!.Mode.ShouldBe(DomainPlans.PauseMode.Skip);
        }
    }

    [Fact]
    public void ThePauseOfEachPlanInABulk_IsTheLinesPauseId()
    {
        var scenario = new Scenario();
        var command = Pause(Next, null, ContractPauseMode.Shift, Line(scenario.CarPlan), Line(scenario.HolidayPlan));

        scenario.Budget.Ok(command);

        scenario.PlanOf(scenario.CarPlan).Pauses.ShouldHaveSingleItem().PauseId.Value.ShouldBe(command.Lines[0].PauseId);
        scenario.PlanOf(scenario.HolidayPlan).Pauses.ShouldHaveSingleItem().PauseId.Value.ShouldBe(command.Lines[1].PauseId);
    }

    // ---- PausePlans: invariant 6 names the first plan that alone changes a month -------------------------------------------------------

    [Fact]
    public void WhenOnlyALaterPlanChangesAMonthThatHasPassed_ThatPlanIsNamed_NotTheFirstLine()
    {
        var scenario = new Scenario();
        var fresh = scenario.Budget.Plan(scenario.Cushion, 100m, M, Today);

        var error = scenario.Budget.Send(Pause(M1, null, ContractPauseMode.Skip, Line(fresh), Line(scenario.HolidayPlan), Line(scenario.CarPlan)))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);

        error.Parameters["month"].ShouldBe("2026-11");
        error.Parameters["planId"].ShouldBe(Id(scenario.HolidayPlan));
    }

    [Fact]
    public void WhenEveryPlanChangesAMonthAlone_TheFirstLineIsNamed_WithItsOwnMonth()
    {
        var scenario = new Scenario();

        // Car accrued from M-2, the fresh plan from M-1: from M-2 only Car changes October, so Car is named for 2026-10 although the fresh
        // plan is first; from M-1 both change November and the first line, the fresh one, is named.
        var fresh = scenario.Budget.Plan(scenario.Cushion, 100m, M1, Today);
        var october = scenario.Budget.Send(Pause(M2, M2, ContractPauseMode.Skip, Line(fresh), Line(scenario.CarPlan)))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);
        (october.Parameters["month"], october.Parameters["planId"]).ShouldBe(("2026-10", Id(scenario.CarPlan)));

        var november = scenario.Budget.Send(Pause(M1, M1, ContractPauseMode.Skip, Line(fresh), Line(scenario.CarPlan)))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);
        (november.Parameters["month"], november.Parameters["planId"]).ShouldBe(("2026-11", Id(fresh)));
    }

    // ---- PausePlans: each line's refusal carries its planId, the first refused line wins -----------------------------------------------

    [Fact]
    public void AnUnknownPlan_IsNotFound_WithItsPlanId()
    {
        var scenario = new Scenario();
        var unknown = Guid.CreateVersion7();

        var error = scenario.Budget.Send(Pause(M, M, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(unknown)))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);

        error.Parameters.ShouldBe(new Dictionary<string, object> { ["planId"] = Id(unknown) });
    }

    [Fact]
    public void AnEndedPlan_AndAPlanOfAnArchivedBucket_AreRefused_WithTheirPlanId()
    {
        var scenario = new Scenario();
        var ended = scenario.Budget.Plan(scenario.Cushion, 100m, M2, Today, M1);
        var archived = ArchivedPlan(scenario).Plan;

        scenario.Budget.Send(Pause(M, M, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(ended)))
            .ShouldFailWith(BudgetErrorCodes.PlanEnded, ErrorKind.BusinessRule)
            .Parameters["planId"].ShouldBe(Id(ended));
        scenario.Budget.Send(Pause(M, M, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(archived)))
            .ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule)
            .Parameters["planId"].ShouldBe(Id(archived));
    }

    [Fact]
    public void APlanWithAPauseThatSharesAMonth_IsRefusedAsOverlapping_WithItsPlanId()
    {
        var scenario = new Scenario();
        scenario.Budget.Pause(scenario.CarPlan, M, Next, ContractPauseMode.Skip, Today);

        scenario.Budget.Send(Pause(Next, NextButOne, ContractPauseMode.Shift, Line(scenario.HolidayPlan), Line(scenario.CarPlan)))
            .ShouldFailWith(BudgetErrorCodes.PlanPauseOverlaps, ErrorKind.BusinessRule)
            .Parameters["planId"].ShouldBe(Id(scenario.CarPlan));
        scenario.Budget.Send(Pause(NextButOne, null, ContractPauseMode.Shift, Line(scenario.HolidayPlan), Line(scenario.CarPlan))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void WhenSeveralLinesAreRefused_TheFirstInRequestOrderIsNamed()
    {
        var scenario = new Scenario();
        var unknown = Guid.CreateVersion7();
        var ended = scenario.Budget.Plan(scenario.Cushion, 100m, M2, Today, M1);

        scenario.Budget.Send(Pause(M, M, ContractPauseMode.Skip, Line(scenario.HolidayPlan), Line(ended), Line(unknown)))
            .ShouldFailWith(BudgetErrorCodes.PlanEnded, ErrorKind.BusinessRule)
            .Parameters["planId"].ShouldBe(Id(ended));
        scenario.Budget.Send(Pause(M, M, ContractPauseMode.Skip, Line(scenario.HolidayPlan), Line(unknown), Line(ended)))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound)
            .Parameters["planId"].ShouldBe(Id(unknown));
    }

    [Fact]
    public void TheLinesRulesComeBeforeTheEntriesOwnRules_AndThoseBeforeInvariantSix()
    {
        var scenario = new Scenario();
        var unknown = Guid.CreateVersion7();

        // Months in the wrong order and a plan that does not exist: the plan is the answer.
        scenario.Budget.Send(Pause(Next, M, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(unknown)))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);

        // Months in the wrong order from a month that has passed: the order is the answer, not the past period.
        scenario.Budget.Send(Pause(M, M1, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(scenario.HolidayPlan)))
            .ShouldFailWith(BudgetErrorCodes.PlanMonthsInvalid, ErrorKind.Validation);
    }

    [Fact]
    public void TheSharedRefusals_AreListedOnce_AndNameNoPlan()
    {
        var scenario = new Scenario();
        var lines = new[] { Line(scenario.CarPlan), Line(scenario.HolidayPlan) };

        scenario.Budget.Send(Pause(Next, M, ContractPauseMode.Skip, lines))
            .ShouldFailWith(BudgetErrorCodes.PlanMonthsInvalid, ErrorKind.Validation)
            .Parameters.ShouldBeEmpty();
        scenario.Budget.Send(Pause(M, M, ContractPauseMode.Skip, lines) with { OccurredOn = Today.AddDays(1) })
            .ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule)
            .Parameters.ShouldBeEmpty();

        var both = scenario.Budget.Send(Pause(Next, M, ContractPauseMode.Skip, lines) with { OccurredOn = Today.AddDays(1) });
        both.Errors.Select(error => ((AppError)error).Code).ShouldBe([BudgetErrorCodes.PlanMonthsInvalid, BudgetErrorCodes.EntryDateInFuture]);
    }

    // ---- The single commands are unchanged ---------------------------------------------------------------------------------------------

    [Fact]
    public void TheSingleCommands_AnswerAsBefore_WithoutAPlanId()
    {
        var scenario = new Scenario();
        var pause = scenario.Budget.Pause(scenario.CarPlan, Next, Next, ContractPauseMode.Skip, Today);

        scenario.Budget.Send(new PausePlan(Guid.CreateVersion7(), scenario.CarPlan, M1, M1, ContractPauseMode.Skip, Today, null, []))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule)
            .Parameters.ShouldBe(new Dictionary<string, object> { ["month"] = "2026-11" });
        scenario.Budget.Send(new ChangePlanPause(Guid.CreateVersion7(), scenario.CarPlan, pause, M1, M, ContractPauseMode.Skip, Today, null, []))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule)
            .Parameters.ShouldBe(new Dictionary<string, object> { ["month"] = "2026-11" });
        scenario.Budget.Send(new PausePlan(Guid.CreateVersion7(), Guid.CreateVersion7(), M, null, ContractPauseMode.Skip, Today, null, []))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound).Parameters.ShouldBeEmpty();
        scenario.Budget.Send(new PausePlan(Guid.CreateVersion7(), scenario.CarPlan, Next, Next, ContractPauseMode.Skip, Today, null, []))
            .ShouldFailWith(BudgetErrorCodes.PlanPauseOverlaps, ErrorKind.BusinessRule).Parameters.ShouldBeEmpty();
        scenario.Budget.Send(new ChangePlanPause(Guid.CreateVersion7(), scenario.CarPlan, Guid.CreateVersion7(), M, M, ContractPauseMode.Skip, Today, null, []))
            .ShouldFailWith(BudgetErrorCodes.PlanPauseNotFound, ErrorKind.NotFound).Parameters.ShouldBeEmpty();
    }

    // ---- Repeats ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheWholeGroupAgain_IsAnswered204_AndWritesNothing()
    {
        var scenario = new Scenario();
        var command = Pause(M, M, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(scenario.HolidayPlan));
        scenario.Budget.Ok(command);
        var (entries, version) = (scenario.Entries, scenario.Version);

        scenario.Budget.Ok(command);

        (scenario.Entries, scenario.Version).ShouldBe((entries, version));
    }

    [Fact]
    public void TheSameIdsWithOtherContent_APartOfTheGroup_AndNewLinesUnderTheGroup_AreIdReused()
    {
        var scenario = new Scenario();
        var fresh = scenario.Budget.Plan(scenario.Cushion, 100m, M, Today);
        var command = Pause(M, M, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(scenario.HolidayPlan));
        scenario.Budget.Ok(command);
        var (entries, version) = (scenario.Entries, scenario.Version);

        // Other content under the same IDs and group.
        scenario.Budget.Send(command with { Mode = ContractPauseMode.Shift }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        scenario.Budget.Send(command with { Note = "Other" }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);

        // The same pauses under another group.
        scenario.Budget.Send(command with { GroupId = Guid.CreateVersion7() }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);

        // A part of the group, under its group and under a new one.
        scenario.Budget.Send(command with { Lines = [command.Lines[0]] }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        scenario.Budget.Send(command with { GroupId = Guid.CreateVersion7(), Lines = [command.Lines[1]] }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);

        // New lines under the stored group, with or without the stored ones.
        var extra = new PausePlansLine(fresh, Guid.CreateVersion7());
        scenario.Budget.Send(command with { Lines = [.. command.Lines, extra] }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        scenario.Budget.Send(command with { Lines = [extra] }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);

        (scenario.Entries, scenario.Version).ShouldBe((entries, version));
    }

    [Fact]
    public void APauseIdAlreadyUsedByASinglePause_IsIdReused()
    {
        var scenario = new Scenario();
        var single = scenario.Budget.Pause(scenario.CarPlan, M, M, ContractPauseMode.Skip, Today);
        var entries = scenario.Entries;

        scenario.Budget.Send(Pause(M, M, ContractPauseMode.Skip, (scenario.HolidayPlan, single)))
            .ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        scenario.Budget.Send(Pause(M, M, ContractPauseMode.Skip, Line(scenario.HolidayPlan), (scenario.CarPlan, single)))
            .ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);

        scenario.Entries.ShouldBe(entries);
    }

    [Fact]
    public void ARepeat_IsRecognisedBeforeAnyRule_EvenAfterThePlansAndTheirPausesWereReversed()
    {
        var scenario = new Scenario();
        var first = scenario.Budget.Plan(scenario.Cushion, 100m, M, Today);
        var second = scenario.Budget.Plan(scenario.Cushion, 200m, M, Today);
        var command = Pause(Next, null, ContractPauseMode.Shift, Line(first), Line(second));
        scenario.Budget.Ok(command);
        foreach (var line in command.Lines)
        {
            scenario.Budget.Reverse(line.PauseId, Today);
        }

        scenario.Budget.Reverse(first, Today);
        scenario.Budget.Reverse(second, Today);
        var (entries, version) = (scenario.Entries, scenario.Version);

        // A new command naming a plan that was reversed fails; the same command again is a repeat and succeeds.
        scenario.Budget.Send(Pause(Next, null, ContractPauseMode.Shift, Line(first))).ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound);
        scenario.Budget.Ok(command);

        (scenario.Entries, scenario.Version).ShouldBe((entries, version));
    }

    // ---- Bulk and single pauses change and reverse each other's way ---------------------------------------------------------------------

    [Fact]
    public void ABulkPause_CanBeChangedAlone_AndReversedAlone()
    {
        var scenario = new Scenario();
        var command = Pause(Next, null, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(scenario.HolidayPlan));
        scenario.Budget.Ok(command);
        var carPause = command.Lines[0].PauseId;
        var holidayPause = command.Lines[1].PauseId;

        scenario.Budget.Ok(new ChangePlanPause(Guid.CreateVersion7(), scenario.CarPlan, carPause, Next, NextButOne, ContractPauseMode.Shift, Today, null, []));
        scenario.PlanOf(scenario.CarPlan).Pauses.Single().ShouldBe(new DomainPlans.PlanPause(DomainPlans.PauseId.From(carPause), Next, NextButOne, DomainPlans.PauseMode.Shift));

        // The other pause has no change yet, so it can be reversed alone; the first has a dependent.
        scenario.Budget.Send(new ReverseEntry(Guid.CreateVersion7(), carPause, Today, null, [])).ShouldFailWith(BudgetErrorCodes.EntryHasDependents, ErrorKind.BusinessRule);
        scenario.Budget.Ok(new ReverseEntry(Guid.CreateVersion7(), holidayPause, Today, null, []));
        scenario.PlanOf(scenario.HolidayPlan).Pauses.ShouldBeEmpty();
        scenario.PlanOf(scenario.CarPlan).Pauses.ShouldHaveSingleItem();
    }

    [Fact]
    public void ASinglePause_CanBeChangedInBulk_AndSoCanABulkPause()
    {
        var scenario = new Scenario();
        var single = scenario.Budget.Pause(scenario.CarPlan, Next, null, ContractPauseMode.Skip, Today);
        var bulk = Pause(Next, null, ContractPauseMode.Skip, Line(scenario.HolidayPlan));
        scenario.Budget.Ok(bulk);
        var group = Guid.CreateVersion7();

        scenario.Budget.Ok(new ChangePlanPauses(
            group, Today,
            [Change(scenario.CarPlan, single, Next, NextButOne), Change(scenario.HolidayPlan, bulk.Lines[0].PauseId, Next, Later, ContractPauseMode.Shift)],
            "Resume", ["resume"]));

        var changes = scenario.Written<PlanPauseChanged>().ToList();
        changes.Count.ShouldBe(2);
        changes.ShouldAllBe(entry => entry.GroupId == group && entry.Note == "Resume" && entry.Tags.SequenceEqual(new[] { "resume" }));
        scenario.PlanOf(scenario.CarPlan).Pauses.Single().To.ShouldBe(NextButOne);
        scenario.PlanOf(scenario.HolidayPlan).Pauses.Single().ShouldBe(
            new DomainPlans.PlanPause(DomainPlans.PauseId.From(bulk.Lines[0].PauseId), Next, Later, DomainPlans.PauseMode.Shift));
    }

    [Fact]
    public void ResumingAllInOneGroup_ThenChangingOneAlone_AndReversingAChange_WorksAsForSingleCommands()
    {
        var scenario = new Scenario();
        var open = Pause(Next, null, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(scenario.HolidayPlan));
        scenario.Budget.Ok(open);
        var resume = Changes(
            Change(scenario.CarPlan, open.Lines[0].PauseId, Next, NextButOne),
            Change(scenario.HolidayPlan, open.Lines[1].PauseId, Next, NextButOne));
        scenario.Budget.Ok(resume);

        scenario.Budget.Ok(new ChangePlanPause(Guid.CreateVersion7(), scenario.CarPlan, open.Lines[0].PauseId, Next, Later, ContractPauseMode.Skip, Today, null, []));
        scenario.PlanOf(scenario.CarPlan).Pauses.Single().To.ShouldBe(Later);
        scenario.PlanOf(scenario.HolidayPlan).Pauses.Single().To.ShouldBe(NextButOne);

        // One entry of the group reversed alone brings that pause back to what it was before the group.
        scenario.Budget.Ok(new ReverseEntry(Guid.CreateVersion7(), resume.Lines[1].Id, Today, null, []));
        scenario.PlanOf(scenario.HolidayPlan).Pauses.Single().To.ShouldBeNull();
    }

    // ---- ChangePlanPauses: each line's refusal carries its planId ------------------------------------------------------------------------

    [Fact]
    public void AChangeOfAnUnknownPlan_OrAPauseOfAnotherPlan_IsNotFound_WithTheLinesPlanId()
    {
        var scenario = new Scenario();
        var pause = scenario.Budget.Pause(scenario.CarPlan, Next, null, ContractPauseMode.Skip, Today);
        var unknown = Guid.CreateVersion7();

        scenario.Budget.Send(Changes(Change(scenario.CarPlan, pause, Next, NextButOne), Change(unknown, pause, Next, NextButOne)))
            .ShouldFailWith(BudgetErrorCodes.PlanNotFound, ErrorKind.NotFound)
            .Parameters["planId"].ShouldBe(Id(unknown));
        scenario.Budget.Send(Changes(Change(scenario.HolidayPlan, pause, Next, NextButOne)))
            .ShouldFailWith(BudgetErrorCodes.PlanPauseNotFound, ErrorKind.NotFound)
            .Parameters["planId"].ShouldBe(Id(scenario.HolidayPlan));
        scenario.Budget.Send(Changes(Change(scenario.CarPlan, Guid.CreateVersion7(), Next, NextButOne)))
            .ShouldFailWith(BudgetErrorCodes.PlanPauseNotFound, ErrorKind.NotFound)
            .Parameters["planId"].ShouldBe(Id(scenario.CarPlan));
    }

    [Fact]
    public void AChangeOfAPauseOfAnArchivedBucket_IsRefused_WithThePlanId()
    {
        var scenario = new Scenario();
        var carPause = scenario.Budget.Pause(scenario.CarPlan, Next, null, ContractPauseMode.Skip, Today);
        var (plan, pause) = ArchivedPlan(scenario);

        scenario.Budget.Send(Changes(Change(scenario.CarPlan, carPause, Next, NextButOne), Change(plan, pause, M, M)))
            .ShouldFailWith(BudgetErrorCodes.BucketArchived, ErrorKind.BusinessRule)
            .Parameters["planId"].ShouldBe(Id(plan));
    }

    [Fact]
    public void ThePausesOfOnePlan_AreHeldAgainstEachOtherAsTheRequestLeavesThem()
    {
        var scenario = new Scenario();
        var first = scenario.Budget.Pause(scenario.CarPlan, Next, Next, ContractPauseMode.Skip, Today);
        var second = scenario.Budget.Pause(scenario.CarPlan, Later, Later, ContractPauseMode.Skip, Today);

        // Moved onto a pause the request leaves where it is: refused, the plan named.
        scenario.Budget.Send(Changes(Change(scenario.CarPlan, first, Later, Later)))
            .ShouldFailWith(BudgetErrorCodes.PlanPauseOverlaps, ErrorKind.BusinessRule)
            .Parameters["planId"].ShouldBe(Id(scenario.CarPlan));

        // Two new values that share a month: refused.
        scenario.Budget.Send(Changes(Change(scenario.CarPlan, first, Later, Latest), Change(scenario.CarPlan, second, Latest, Latest)))
            .ShouldFailWith(BudgetErrorCodes.PlanPauseOverlaps, ErrorKind.BusinessRule);

        // Swapped: the second leaves the first one's place and the first takes it, so nothing overlaps.
        scenario.Budget.Ok(Changes(Change(scenario.CarPlan, first, Later, Later), Change(scenario.CarPlan, second, Next, Next)));
        scenario.PlanOf(scenario.CarPlan).Pauses.Select(pause => (pause.PauseId.Value, pause.From)).ShouldBe([(first, Later), (second, Next)]);
    }

    [Fact]
    public void TheMonthsOfALine_AreInvalidWithItsPlanId_ButADateInTheFutureNamesNoPlan()
    {
        var scenario = new Scenario();
        var carPause = scenario.Budget.Pause(scenario.CarPlan, Next, null, ContractPauseMode.Skip, Today);
        var holidayPause = scenario.Budget.Pause(scenario.HolidayPlan, Next, null, ContractPauseMode.Skip, Today);

        scenario.Budget.Send(Changes(Change(scenario.CarPlan, carPause, Next, NextButOne), Change(scenario.HolidayPlan, holidayPause, NextButOne, Next)))
            .ShouldFailWith(BudgetErrorCodes.PlanMonthsInvalid, ErrorKind.Validation)
            .Parameters.ShouldBe(new Dictionary<string, object> { ["planId"] = Id(scenario.HolidayPlan) });

        scenario.Budget.Send(Changes(Change(scenario.CarPlan, carPause, Next, NextButOne), Change(scenario.HolidayPlan, holidayPause, Next, NextButOne)) with { OccurredOn = Today.AddDays(1) })
            .ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule)
            .Parameters.ShouldBeEmpty();
    }

    [Fact]
    public void AChangeThatReachesBackToAMonthThatHasPassed_IsRefusedNamingTheFirstChangeThatDoesIt()
    {
        var scenario = new Scenario();
        var open = Pause(M, M, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(scenario.HolidayPlan));
        scenario.Budget.Ok(open);
        var (carPause, holidayPause) = (open.Lines[0].PauseId, open.Lines[1].PauseId);
        var (entries, version) = (scenario.Entries, scenario.Version);

        // Both start in M-1: Car is first.
        var both = scenario.Budget.Send(Changes(Change(scenario.CarPlan, carPause, M1, M), Change(scenario.HolidayPlan, holidayPause, M1, M)))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);
        (both.Parameters["month"], both.Parameters["planId"]).ShouldBe(("2026-11", Id(scenario.CarPlan)));

        // Only the second does: it is named although it is not the first line.
        var second = scenario.Budget.Send(Changes(Change(scenario.CarPlan, carPause, M, M), Change(scenario.HolidayPlan, holidayPause, M1, M)))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);
        (second.Parameters["month"], second.Parameters["planId"]).ShouldBe(("2026-11", Id(scenario.HolidayPlan)));

        // The single change of the same pause is refused with the month alone.
        scenario.Budget.Send(new ChangePlanPause(Guid.CreateVersion7(), scenario.HolidayPlan, holidayPause, M1, M, ContractPauseMode.Skip, Today, null, []))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule)
            .Parameters.ShouldBe(new Dictionary<string, object> { ["month"] = "2026-11" });

        (scenario.Entries, scenario.Version).ShouldBe((entries, version));
    }

    // A budget whose pauses were written on <paramref name="then"/>, so that they lie in months that have passed by today (8 December 2026):
    // the clock is moved forward once the plans and pauses exist.
    private static ReportBudget BudgetOn(DateOnly then) =>
        new ReportBudget(new DateTimeOffset(then.Year, then.Month, then.Day, 10, 0, 0, TimeSpan.Zero)).WithSettings(Currency.Pln);

    private static void BackToToday(ReportBudget budget, DateOnly then) => budget.Clock.Advance(TimeSpan.FromDays(Today.DayNumber - then.DayNumber));

    [Fact]
    public void LinesOfOnePlanThatAreOnlyValidTogether_AreNotBlamed_ThePlanThatReallyChangesAMonthIsNamed()
    {
        // X: pauses in M-2 and M-1; the lines swap them (together nothing changes for X). Y: a pause M-1..M moved to M..M, which changes M-1.
        var then = new DateOnly(2026, 9, 8);
        var budget = BudgetOn(then);
        var bucket = budget.Bucket("Main", Currency.Pln);
        var x = budget.Plan(bucket, 100m, new YearMonth(2026, 8), then);
        var y = budget.Plan(bucket, 200m, new YearMonth(2026, 8), then);
        var (p1, p2, py) = (budget.Pause(x, M2, M2, ContractPauseMode.Skip, then), budget.Pause(x, M1, M1, ContractPauseMode.Skip, then), budget.Pause(y, M1, M, ContractPauseMode.Skip, then));
        BackToToday(budget, then);
        var entries = budget.Budget.Journal.Count;

        // X's two lines come first; line 1 alone would change M-2, but together they change nothing, so Y is named.
        var error = budget.Send(Changes(Change(x, p1, M1, M1), Change(x, p2, M2, M2), Change(y, py, M, M)))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);

        (error.Parameters["month"], error.Parameters["planId"]).ShouldBe(("2026-11", Id(y)));
        budget.Budget.Journal.Count.ShouldBe(entries);
    }

    [Fact]
    public void TwoLinesOfOnePlanThatTogetherChangeAMonthThatHasPassed_AreRefusedNamingThatPlan()
    {
        // An ended plan (M-8 to M-3) with a pause in M-6 and one in M-2: both changed to Shift extend the plan into months that have passed.
        var then = new DateOnly(2026, 2, 8);
        var budget = BudgetOn(then);
        var bucket = budget.Bucket("Main", Currency.Pln);
        var plan = budget.Plan(bucket, 100m, new YearMonth(2026, 4), then, new YearMonth(2026, 9));
        var (p2, p1) = (budget.Pause(plan, new YearMonth(2026, 6), new YearMonth(2026, 6), ContractPauseMode.Skip, then), budget.Pause(plan, M2, M2, ContractPauseMode.Skip, then));
        BackToToday(budget, then);
        var entries = budget.Budget.Journal.Count;

        var error = budget.Send(Changes(
                Change(plan, p2, new YearMonth(2026, 6), new YearMonth(2026, 6), ContractPauseMode.Shift),
                Change(plan, p1, M2, M2, ContractPauseMode.Shift)))
            .ShouldFailWith(BudgetErrorCodes.PlanPastPeriodChanged, ErrorKind.BusinessRule);

        (error.Parameters["month"], error.Parameters["planId"]).ShouldBe(("2026-11", Id(plan)));
        budget.Budget.Journal.Count.ShouldBe(entries);
    }

    [Fact]
    public void ChangesRepeated_AreAnswered204_AndOtherContentOrAPartOfTheGroupIsIdReused()
    {
        var scenario = new Scenario();
        var open = Pause(Next, Next, ContractPauseMode.Skip, Line(scenario.CarPlan), Line(scenario.HolidayPlan));
        scenario.Budget.Ok(open);
        var third = scenario.Budget.Pause(scenario.CarPlan, Latest, Latest, ContractPauseMode.Skip, Today);
        var command = Changes(Change(scenario.CarPlan, open.Lines[0].PauseId, Next, NextButOne), Change(scenario.HolidayPlan, open.Lines[1].PauseId, Next, NextButOne));
        scenario.Budget.Ok(command);
        var (entries, version) = (scenario.Entries, scenario.Version);

        scenario.Budget.Ok(command);
        scenario.Budget.Send(command with { Lines = [command.Lines[0] with { To = Later }, command.Lines[1]] }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        scenario.Budget.Send(command with { Lines = [command.Lines[0]] }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        scenario.Budget.Send(command with { Lines = [.. command.Lines, Change(scenario.CarPlan, third, Latest, null)] })
            .ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);
        scenario.Budget.Send(command with { GroupId = Guid.CreateVersion7() }).ShouldFailWith(BudgetErrorCodes.EntryIdReused, ErrorKind.Conflict);

        (scenario.Entries, scenario.Version).ShouldBe((entries, version));
    }

    // An ended plan of an archived bucket with a pause: the plan ends the month before the current one, is paid in full and its bucket
    // emptied and archived.
    private static (Guid Plan, Guid Pause) ArchivedPlan(Scenario scenario)
    {
        var budget = scenario.Budget;
        var old = budget.Bucket("Old", Currency.Pln);
        var plan = budget.Plan(old, 100m, M2, Today, M);
        var pause = budget.Pause(plan, M, M, ContractPauseMode.Skip, Today);
        budget.Ok(new SetPlanEnd(Guid.CreateVersion7(), plan, M1, Today, null, []));
        budget.Deposit(old, 100m, new DateOnly(2026, 10, 15), plan);
        budget.Deposit(old, 100m, new DateOnly(2026, 11, 15), plan);
        budget.Spend(old, 200m, Today);
        budget.Archive(old);
        return (plan, pause);
    }
}
