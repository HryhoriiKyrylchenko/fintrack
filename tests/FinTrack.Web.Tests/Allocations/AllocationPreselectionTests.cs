using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Web.Allocations;
using FinTrack.Web.Formatting;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;
using static FinTrack.Web.Tests.Allocations.AutomaticTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>
/// The preselected part of the remainder (plan 2 step 29, C14): a ticked choice added to its target's line or to a new one, what is left
/// placed by the owner, the final check of exactly that request and the summary.
/// </summary>
public class AllocationPreselectionTests
{
    // 1 000,00 PLN: Car's plan is planned at its due of 700, 300 is left, of which `amount` is preselected for `target`.
    private static (AllocationFormModel Model, AllocationPreview Preview) Preselected(AllocationPreselectedDto suggestion, params (string Key, string Amount)[] lines)
    {
        var model = Proposal("1000", lines);
        var draft = model.Automatic();
        var answer = Dto(draft, 300m, [.. draft.Lines.Select(line => Line(line)), PlannedPlan(CarPlan, 700m - draft.Lines.Sum(line => line.Amount.Amount))]);
        return (model, Read(draft, answer with { Preselected = suggestion }));
    }

    private static AllocationPreselectedDto ForPlan(Guid id, decimal amount) => new(id, null, null, Pln(amount));

    private static FinalAllocation Build(AllocationFormModel model, AllocationPreview preview, string? remainder = null)
    {
        model.RemainderKey = remainder;
        return FinalAllocation.Build(preview.Draft, preview, model.ChosenRemainder(preview.Draft, preview), model.RemainderId, model.UsePreselected)!;
    }

    [Fact]
    public void ThePreselection_IsTicked_AndTickedAgainAfterEachPreview()
    {
        var (model, preview) = Preselected(ForPlan(CarPlan.Id, 300m));

        model.UsePreselected.ShouldBeTrue();
        model.UsePreselected = false;
        model.KeepRemainderIfOffered(preview.Draft, preview);
        model.UsePreselected.ShouldBeTrue();
        model.UsePreselected = false;
        model.StartAnother();
        model.UsePreselected.ShouldBeTrue();
    }

    [Fact]
    public void ItIsAddedToTheTargetsLine_NeverASecondOne_AndNeedsNoChoiceWhenItCoversAll()
    {
        var (model, preview) = Preselected(ForPlan(CarPlan.Id, 300m));

        var final = Build(model, preview);

        var line = final.Lines.ShouldHaveSingleItem();
        (line.Target.Key, line.Amount, line.Preselected, line.Id).ShouldBe((PlanKey(CarPlan), Pln(1000m), Pln(300m), preview.Rows[0].LineId));
        final.Amount.ShouldBe(Pln(1000m));
        final.LeftOver.ShouldBe(Pln(0m));
        final.Choice.ShouldBeNull();
    }

    [Fact]
    public void WhatItDoesNotCover_StillNeedsAChoice()
    {
        var (model, preview) = Preselected(ForPlan(CushionPlan.Id, 100m));

        FinalAllocation.Build(preview.Draft, preview, null, model.RemainderId, usePreselected: true).ShouldBeNull();
        var final = Build(model, preview, UnallocatedKey);

        final.Lines.Select(line => (line.Target.Key, line.Amount, line.IsRemainder)).ShouldBe(
            [(PlanKey(CarPlan), Pln(700m), false), (PlanKey(CushionPlan), Pln(100m), false), (UnallocatedKey, Pln(200m), true)]);
        final.Lines[1].Id.ShouldBe(Build(model, preview, UnallocatedKey).Lines[1].Id);
        final.Lines[1].Id.ShouldNotBe(model.RemainderId);
    }

    [Fact]
    public void Unticked_TheWholeRemainderIsChosen_AndTheTargetIsOfferedAgain()
    {
        var (model, preview) = Preselected(ForPlan(CushionPlan.Id, 100m));
        model.RemainderChoices(preview.Draft, preview).Select(choice => choice.Key).ShouldNotContain(PlanKey(CushionPlan));

        model.UsePreselected = false;

        model.RemainderChoices(preview.Draft, preview).Select(choice => choice.Key).ShouldContain(PlanKey(CushionPlan));
        var final = Build(model, preview, PlanKey(CushionPlan));
        final.Lines[^1].Amount.ShouldBe(Pln(300m));
        final.Lines.Count.ShouldBe(2);
        final.LeftOver.ShouldBe(Pln(300m));
    }

    [Fact]
    public void AChoiceThatIsTheTickedTarget_IsNoChoice()
    {
        var (model, preview) = Preselected(ForPlan(CushionPlan.Id, 100m));
        var stale = AllocationRemainderChoice.To(preview.Draft.Targets.Single(target => target.Key == PlanKey(CushionPlan)));

        FinalAllocation.Build(preview.Draft, preview, stale, model.RemainderId, usePreselected: true).ShouldBeNull();
    }

    [Fact]
    public void LeftInTheSource_MeansWhatIsLeftAfterTheTickedPart()
    {
        var model = Proposal("1000");
        model.SourceKey = Car.Id.ToString();
        var draft = model.Automatic();
        var preview = Read(draft, Dto(draft, 1000m) with { Preselected = new AllocationPreselectedDto(null, null, Cushion.Id, Pln(400m)) });

        var final = Build(model, preview, AllocationRemainderChoice.LeaveKey);

        final.Amount.ShouldBe(Pln(400m));
        final.StaysInSource.ShouldBeTrue();
        AllocationSummary.From(final, new FinalCheck(FinalCheckOutcome.Confirm), null).StaysInSource.ShouldBe(Pln(600m));
    }

    [Fact]
    public void UnallocatedNamedByItsId_IsAddedToTheLineByCurrency()
    {
        var (model, preview) = Preselected(new AllocationPreselectedDto(null, null, UnallocatedPln.Id, Pln(300m)), (UnallocatedKey, "200"));

        var final = Build(model, preview);

        final.Lines.Select(line => (line.Target.Key, line.Amount)).ShouldBe([(UnallocatedKey, Pln(500m)), (PlanKey(CarPlan), Pln(500m))]);
    }

    [Theory]
    [InlineData(60, 160)]
    [InlineData(0, 100)]
    public void ALoanThatIsAShareOfALenderLine_GetsItOnItsOwnLine(int share, int expected)
    {
        var model = Proposal("1000", ($"lender:{Cushion.Id:D}", "60"));
        var draft = model.Automatic();
        var lender = Line(draft.Lines[0], share) with { LoansOfBucketId = Cushion.Id, Loans = [new(CushionLoan.Id, Pln(share))] };
        var preview = Read(draft, Dto(draft, 1000m - share, lender) with { Preselected = new AllocationPreselectedDto(null, CushionLoan.Id, null, Pln(100m)) });

        var final = Build(model, preview, UnallocatedKey);

        var line = final.Lines.Single(sent => sent.Target.Key == LoanKey(CushionLoan));
        line.Amount.ShouldBe(Pln(expected));
        line.PartOf!.Key.ShouldBe($"lender:{Cushion.Id:D}");
        line.Id.ShouldBe(draft.Lines[0].ShareIds!.For(CushionLoan.Id));
        final.Lines.Count.ShouldBe(2);
        final.ToCommand(null).Lines.ShouldAllBe(sent => sent.Amount.Amount > 0m);
        AllocationSummary.From(final, new FinalCheck(FinalCheckOutcome.Confirm), null).Rows.Count.ShouldBe(2);
    }

    [Fact]
    public void ARowProposedAtZero_GetsANewLineWithItsId_AndIsNoLongerShownAsNotSent()
    {
        var model = Proposal("1000", (BucketKey(Cushion), "50"), (BucketKey(Car), "70"));
        var draft = model.Automatic();
        var preview = Read(draft, Dto(draft, 1000m, Line(draft.Lines[0], 0m, AllocationCap.LimitRoom), Line(draft.Lines[1], 0m, AllocationCap.LimitRoom)) with
        {
            Preselected = new AllocationPreselectedDto(null, null, Cushion.Id, Pln(10m)),
        });

        var final = Build(model, preview, UnallocatedKey);
        var summary = AllocationSummary.From(final, new FinalCheck(FinalCheckOutcome.Confirm), null);

        final.Lines[0].ShouldSatisfyAllConditions(
            line => line.Id.ShouldBe(model.Lines[0].Id),
            line => line.Amount.ShouldBe(Pln(10m)));
        summary.Rows.Select(row => (row.Target.Key, row.Kind)).ShouldBe(
            [(BucketKey(Cushion), SummaryRowKind.Line), (UnallocatedKey, SummaryRowKind.Remainder), (BucketKey(Car), SummaryRowKind.NotSent)]);
    }

    private static AllocationPreviewDto Check(FinalAllocation final, decimal remainder, params (decimal? Proposed, AllocationCap? Cap)[] proposals) =>
        new(final.Amount, [.. final.Lines.Select((line, index) => new AllocationPreviewLineDto(
            line.Target.PlanId, line.Target.LoanId, line.Target.BucketId, line.Target.UnallocatedCurrency, line.Amount,
            proposals[index].Proposed is { } proposed ? Pln(proposed) : line.Amount, proposals[index].Cap))], Pln(remainder));

    [Fact]
    public void TheCheck_APlanLineWithTheTickedPart_CappedAtItsDue_IsAPrepayment()
    {
        var (model, preview) = Preselected(ForPlan(CarPlan.Id, 300m));
        var final = Build(model, preview);

        var check = FinalCheck.Decide(final, Check(final, 300m, (700m, AllocationCap.PlanDue)));

        check.Outcome.ShouldBe(FinalCheckOutcome.Prepayment);
        check.DueNowOf(final.Lines[0].Id).ShouldBe(Pln(700m));
        AllocationSummary.From(final, check, null).Rows[0].Notes(L, English).ShouldBe(
        [
            "Includes " + MoneyFormatter.Format(Pln(300m), English) + " left over, placed as your setting suggests.",
            MoneyFormatter.Format(Pln(700m), English) + " is due now; the rest prepays later months.",
        ]);
    }

    [Theory]
    [InlineData(AllocationCap.LimitRoom)]
    [InlineData(AllocationCap.LoanOutstanding)]
    [InlineData(AllocationCap.PaymentUsedUp)]
    public void TheCheck_AnyOtherCapOnTheTickedLine_MeansTheFiguresChanged(AllocationCap cap)
    {
        var (model, preview) = Preselected(ForPlan(CarPlan.Id, 300m));
        var final = Build(model, preview);

        FinalCheck.Decide(final, Check(final, 300m, (700m, cap))).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Fact]
    public void TheCheck_APlanDueCapOnALineWithoutTheTickedPart_IsStale()
    {
        var (model, preview) = Preselected(ForPlan(CushionPlan.Id, 300m));
        var final = Build(model, preview);

        FinalCheck.Decide(final, Check(final, 100m, (600m, AllocationCap.PlanDue), (null, null))).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(299)]
    [InlineData(301)]
    public void TheCheck_LeftOverOtherThanWhatTheCapsCut_IsStale(int remainder)
    {
        var (model, preview) = Preselected(ForPlan(CarPlan.Id, 300m));
        var final = Build(model, preview);

        FinalCheck.Decide(final, Check(final, remainder, (700m, AllocationCap.PlanDue))).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Fact]
    public void TheCheck_BothTheTickedLineAndTheRemaindersLine_CanBePrepayments()
    {
        var (model, preview) = Preselected(ForPlan(CarPlan.Id, 100m));
        var final = Build(model, preview, PlanKey(CushionPlan));

        var check = FinalCheck.Decide(final, Check(final, 200m, (700m, AllocationCap.PlanDue), (100m, AllocationCap.PlanDue)));

        check.Outcome.ShouldBe(FinalCheckOutcome.Prepayment);
        check.DueNowOf(final.Lines[0].Id).ShouldBe(Pln(700m));
        check.DueNowOf(final.RemainderLine!.Id).ShouldBe(Pln(100m));
        var rows = AllocationSummary.From(final, check, null).Rows;
        rows.Select(row => row.DueNow).ShouldBe([Pln(700m), Pln(100m)]);
    }

    [Fact]
    public void TheCheck_ARaiseForTheRemaindersLine_KeepsTheTickedLinesPrepayment_AndCountsBothLinesIntoTheBucket()
    {
        var (model, preview) = Preselected(ForPlan(CarPlan.Id, 100m));
        var final = Build(model, preview, BucketKey(Car));

        var check = FinalCheck.Decide(final, Check(final, 250m, (700m, AllocationCap.PlanDue), (50m, AllocationCap.LimitRoom)));
        var offer = AllocationRaiseOffer.For(final, Summary(Car, 0m, 500m, limit: 1250m));

        check.Outcome.ShouldBe(FinalCheckOutcome.RaiseLimit);
        check.DueNowOf(final.Lines[0].Id).ShouldBe(Pln(700m));
        offer.ShouldBe(new AllocationRaiseOffer(Pln(1250m), Pln(1500m)));
    }

    [Fact]
    public void TheLineCount_IncludesTheTickedPartsNewLine()
    {
        var model = Proposal("1000");
        var draft = model.Automatic();
        var loans = Enumerable.Range(0, 50).Select(_ => Guid.CreateVersion7()).ToList();
        var targets = loans.Select(id => AllocationTarget.ForLoan(new FinTrack.Web.Loans.LoanRow(
            CarLoan with { Id = id }, new Dictionary<Guid, FinTrack.Budget.Contracts.V1.Buckets.BucketDto> { [Car.Id] = Car })));
        var wide = draft with { Targets = [.. draft.Targets, .. targets] };
        var preview = Read(wide, Dto(wide, 950m, [.. loans.Select(id => PlannedLoan(id, 1m))]) with
        {
            Preselected = new AllocationPreselectedDto(null, null, Cushion.Id, Pln(950m)),
        });

        FinalAllocation.TooManyLinesOf(preview, null).ShouldBeNull();
        var tooMany = FinalAllocation.TooManyLinesOf(preview, null, usePreselected: true)!;
        tooMany.Code.ShouldBe(FinalAllocation.LinesTooManyCode);
        tooMany.Parameters["count"].ShouldBe("51");
        FinalAllocation.Build(wide, preview, null, model.RemainderId, usePreselected: true)!.TooManyLines.ShouldNotBeNull();
    }
}
