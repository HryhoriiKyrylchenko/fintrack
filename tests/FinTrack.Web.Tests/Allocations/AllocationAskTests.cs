using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Web.Allocations;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;
using static FinTrack.Web.Tests.Allocations.AutomaticTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>The ask step (plan 2 step 29, C15): the owner orders the tied targets, who share only the remainder, and the Api confirms it.</summary>
public class AllocationAskTests
{
    // 500,00 PLN is left for two dues of priority 1: Car's 400 and the Cushion's 300. Car already has a line (its shortfall of 200).
    private static (AllocationFormModel Model, AllocationPreview Preview) Tie()
    {
        var model = Proposal("800", (UnallocatedKey, "100"));
        var draft = model.Automatic();
        var answer = Dto(draft, 500m, Line(draft.Lines[0]), PlannedPlan(CarPlan, 200m)) with
        {
            Ask = new AllocationAskDto(1, AllocationStage.Due, [Wants(CarPlan, 400m), Wants(CushionPlan, 300m)]),
        };
        return (model, Read(draft, answer));
    }

    [Fact]
    public void TheTiedTargets_StartInTheApisOrder_AndMoveUpAndDown()
    {
        var order = AllocationAskOrder.For(Tie().Preview)!;

        order.Priority.ShouldBe(1);
        order.Stage.ShouldBe(AllocationStage.Due);
        order.Remainder.ShouldBe(Pln(500m));
        order.Targets.Select(target => (target.Target.Key, target.Wanted)).ShouldBe([(PlanKey(CarPlan), Pln(400m)), (PlanKey(CushionPlan), Pln(300m))]);
        order.CanMoveUp(0).ShouldBeFalse();
        order.CanMoveDown(0).ShouldBeTrue();
        order.CanMoveDown(1).ShouldBeFalse();

        order.MoveDown(0);
        order.Targets[0].Target.Key.ShouldBe(PlanKey(CushionPlan));
        order.MoveUp(1);
        order.Targets[0].Target.Key.ShouldBe(PlanKey(CarPlan));
        order.MoveUp(0);
        order.MoveDown(1);
        order.Targets[0].Target.Key.ShouldBe(PlanKey(CarPlan));
    }

    [Fact]
    public void APreviewWithoutATie_HasNoOrderStep()
    {
        var draft = Proposal("500").Automatic();

        AllocationAskOrder.For(Read(draft, Dto(draft, 500m))).ShouldBeNull();
    }

    [Fact]
    public void WhileATieIsOpen_NothingCanBeConfirmed()
    {
        var (model, preview) = Tie();
        model.RemainderKey = BucketKey(Cushion);
        var choice = model.ChosenRemainder(preview.Draft, preview);

        choice.ShouldNotBeNull();
        FinalAllocation.Build(preview.Draft, preview, choice, model.RemainderId).ShouldBeNull();
    }

    [Fact]
    public void TheAnswer_AddsEachShareToItsLine_OrMakesOne_InTheOwnersOrder()
    {
        var (_, preview) = Tie();

        var answered = AllocationAskOrder.For(preview)!.Answer().Preview;

        answered.Rows.Select(row => (row.Target.Key, row.Proposed, row.IsPlanned)).ShouldBe(
            [(UnallocatedKey, Pln(100m), false), (PlanKey(CarPlan), Pln(600m), true), (PlanKey(CushionPlan), Pln(100m), true)]);
        answered.Rows[1].LineId.ShouldBe(preview.Rows[1].LineId);
        answered.Remainder.ShouldBe(Pln(0m));
        answered.Ask.ShouldBeNull();
        answered.Preselected.ShouldBeNull();
    }

    [Fact]
    public void ATargetThatGetsNothing_HasNoLine_AndTheExactLinesAreSentInAutomatic()
    {
        var model = Proposal("300", ($"lender:{Cushion.Id:D}", "100"));
        var draft = model.Automatic();
        var lender = Line(draft.Lines[0], 100m) with { LoansOfBucketId = Cushion.Id, Loans = [new(CushionLoan.Id, Pln(100m))] };
        var preview = Read(draft, Dto(draft, 200m, lender) with
        {
            Ask = new AllocationAskDto(2, AllocationStage.Due, [Wants(CarPlan, 700m), Wants(CushionPlan, 100m)]),
        });

        var answer = AllocationAskOrder.For(preview)!.Answer();
        var request = answer.ToPreviewRequest();

        answer.Preview.Rows.Count.ShouldBe(2);
        request.Mode.ShouldBe(AllocationMode.Automatic);
        request.Amount.ShouldBe(Pln(300m));
        request.Lines.ShouldBe([new PreviewAllocationLine(Pln(100m), LoanId: CushionLoan.Id), new PreviewAllocationLine(Pln(200m), PlanId: CarPlan.Id)]);
        answer.TooManyLines.ShouldBeNull();
    }

    [Fact]
    public void TheAnswer_KeepsWhatWasAsked_ItsCap_AndTheRowsNotSent()
    {
        var model = Proposal("300", (BucketKey(Cushion), "900"), (UnallocatedKey, "50"));
        var draft = model.Automatic();
        var preview = Read(draft, Dto(draft, 200m, Line(draft.Lines[0], 100m, AllocationCap.LimitRoom), Line(draft.Lines[1], 0m, AllocationCap.LimitRoom)) with
        {
            Ask = new AllocationAskDto(1, AllocationStage.Due, [Wants(CarPlan, 150m), Wants(CushionPlan, 100m)]),
        });

        var rows = AllocationAskOrder.For(preview)!.Answer().Preview.Rows;

        rows[0].ShouldBe(preview.Rows[0]);
        rows[1].ShouldBe(preview.Rows[1]);
        rows.Skip(2).Select(row => row.Proposed).ShouldBe([Pln(150m), Pln(50m)]);
    }

    [Fact]
    public void TheAnswer_IsConfirmed_OnlyWhenItComesBackUnchanged()
    {
        var answer = AllocationAskOrder.For(Tie().Preview)!.Answer();
        var sent = answer.ToPreviewRequest().Lines;
        var lines = sent.Select(line => new AllocationPreviewLineDto(
            line.PlanId, line.LoanId, line.BucketId, line.Unallocated, line.Amount, line.Amount, null)).ToList();
        var same = new AllocationPreviewDto(Pln(800m), lines, Pln(0m));

        answer.IsConfirmedBy(same).ShouldBeTrue();
        answer.IsConfirmedBy(same with { Remainder = Pln(1m) }).ShouldBeFalse();
        answer.IsConfirmedBy(same with { Ask = new AllocationAskDto(1, AllocationStage.Due, []) }).ShouldBeFalse();
        answer.IsConfirmedBy(same with { Lines = [.. lines, PlannedPlan(TripPlan, 1m)] }).ShouldBeFalse();
        answer.IsConfirmedBy(same with { Lines = lines[..2] }).ShouldBeFalse();
        answer.IsConfirmedBy(same with { Lines = [lines[0], lines[1], lines[2] with { Proposed = Pln(99m) }] }).ShouldBeFalse();
        answer.IsConfirmedBy(same with { Lines = [lines[0], lines[1], lines[2] with { Requested = Pln(99m) }] }).ShouldBeFalse();
        answer.IsConfirmedBy(same with { Lines = [lines[0], lines[1], lines[2] with { CappedBy = AllocationCap.PlanDue }] }).ShouldBeFalse();
        answer.IsConfirmedBy(same with { Lines = [lines[1], lines[0], lines[2]] }).ShouldBeFalse();
    }

    [Fact]
    public void ATieOfLoans_IsOrderedAndConfirmedByTheirLoans()
    {
        var draft = Proposal("500").Automatic();
        var preview = Read(draft, Dto(draft, 500m) with
        {
            Ask = new AllocationAskDto(1, AllocationStage.Loan,
                [new(null, CushionLoan.Id, Cushion.Id, Pln(1000m)), new(null, CarLoan.Id, Car.Id, Pln(400m))]),
        });
        var order = AllocationAskOrder.For(preview)!;
        order.MoveUp(1);

        var answer = order.Answer();
        var request = answer.ToPreviewRequest();

        order.Stage.ShouldBe(AllocationStage.Loan);
        request.Lines.ShouldBe([new PreviewAllocationLine(Pln(400m), LoanId: CarLoan.Id), new PreviewAllocationLine(Pln(100m), LoanId: CushionLoan.Id)]);
        answer.IsConfirmedBy(Dto(draft, 0m, PlannedLoan(CarLoan.Id, 400m), PlannedLoan(CushionLoan.Id, 100m))).ShouldBeTrue();
    }

    [Fact]
    public void TheRemaindersChoices_AreThoseOfTheDraft_WhenTheFormChangedMeanwhile()
    {
        var model = Proposal("500");
        var draft = model.Automatic();
        var preview = Read(draft, Dto(draft, 500m));
        var before = model.RemainderChoices(draft, preview).Select(choice => choice.Key).ToList();

        model.SourceKey = Cushion.Id.ToString();

        model.RemainderChoices(draft, preview).Select(choice => choice.Key).ShouldBe(before);
    }

    [Fact]
    public void AfterTheAnswer_TheCommandHasEveryLineOnce()
    {
        var (model, preview) = Tie();
        var answered = AllocationAskOrder.For(preview)!.Answer().Preview;

        var final = FinalAllocation.Build(answered.Draft, answered, null, model.RemainderId)!;

        final.Lines.Select(line => (line.Target.Key, line.Amount)).ShouldBe(
            [(UnallocatedKey, Pln(100m)), (PlanKey(CarPlan), Pln(600m)), (PlanKey(CushionPlan), Pln(100m))]);
        final.Amount.ShouldBe(Pln(800m));
    }
}
