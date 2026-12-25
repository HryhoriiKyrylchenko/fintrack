using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Web.Allocations;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;
using static FinTrack.Web.Tests.Allocations.AutomaticTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>
/// "Propose for me" (plan 2 step 29, C15): the draft that ignores empty lines, the Api's planned lines, the preselected place for the rest
/// and every answer that is not one.
/// </summary>
public class AllocationAutomaticTests
{
    [Fact]
    public void AProposalByPriority_NeedsNoLine_AndSaysItsMode()
    {
        var model = Proposal("500");

        var request = model.Automatic().ToPreviewRequest();

        request.Mode.ShouldBe(AllocationMode.Automatic);
        request.Lines.ShouldBeEmpty();
        model.Validate(AllocationMode.Automatic).ShouldBeEmpty();
    }

    [Fact]
    public void Preview_StaysManual_AndStillNeedsEveryLine()
    {
        var model = Proposal("500");

        model.ToDraft().ShouldBeNull();
        model.Validate().Keys.ShouldBe([AllocationField.LineTarget(0), AllocationField.LineAmount(0)], ignoreOrder: true);
        Proposal("500", (UnallocatedKey, "500")).ToDraft()!.ToPreviewRequest().Mode.ShouldBe(AllocationMode.Manual);
    }

    [Theory]
    [InlineData(UnallocatedKey, "", "lines[1].amount")]
    [InlineData(null, "5", "lines[1].target")]
    public void AHalfFilledLine_IsAnError_UnderItsOwnIndex_AfterAnEmptyOne(string? target, string amount, string field)
    {
        var model = Proposal("500");
        model.AddLine();
        model.Lines[1].TargetKey = target;
        model.Lines[1].AmountText = amount;

        model.Validate(AllocationMode.Automatic).Keys.ShouldBe([field]);
        model.ToDraft(AllocationMode.Automatic).ShouldBeNull();
    }

    [Fact]
    public void PlannedLines_FollowTheOwners_AreMarked_AndHaveOneIdPerTargetAndForm()
    {
        var model = Proposal("2000", (UnallocatedKey, "100"));
        var draft = model.Automatic();
        var answer = Dto(draft, 200m, Line(draft.Lines[0]), PlannedPlan(CarPlan, 700m), PlannedLoan(CushionLoan.Id, 1000m));

        var preview = Read(draft, answer);
        var again = Read(model.Automatic(), answer);

        preview.Rows.Select(row => (row.Target.Key, row.Proposed, row.IsPlanned)).ShouldBe(
            [(UnallocatedKey, Pln(100m), false), (PlanKey(CarPlan), Pln(700m), true), (LoanKey(CushionLoan), Pln(1000m), true)]);
        preview.Rows[1].LineId.Version.ShouldBe(7);
        preview.Rows[1].LineId.ShouldNotBe(preview.Rows[2].LineId);
        again.Rows.Select(row => row.LineId).ShouldBe(preview.Rows.Select(row => row.LineId));
        preview.NothingPlanned.ShouldBeFalse();

        model.StartAnother();
        model.AmountText = "2000";
        model.Lines[0].TargetKey = UnallocatedKey;
        model.Lines[0].AmountText = "100";
        var next = model.Automatic();
        Read(next, Dto(next, 200m, Line(next.Lines[0]), PlannedPlan(CarPlan, 700m), PlannedLoan(CushionLoan.Id, 1000m)))
            .Rows[1].LineId.ShouldNotBe(preview.Rows[1].LineId);
    }

    [Fact]
    public void NothingPlanned_IsSaid_AndTheRemainderCanStillBePlaced()
    {
        var draft = Proposal("500").Automatic();

        var preview = Read(draft, Dto(draft, 500m));

        preview.NothingPlanned.ShouldBeTrue();
        preview.Rows.ShouldBeEmpty();
        preview.HasRemainder.ShouldBeTrue();
    }

    [Fact]
    public void TheRemainderList_NeverOffersAPlannedTarget()
    {
        var model = Proposal("2000");
        var draft = model.Automatic();
        var preview = Read(draft, Dto(draft, 1300m, PlannedPlan(CarPlan, 700m)));

        var keys = model.RemainderChoices(draft, preview).Select(choice => choice.Key).ToList();

        keys.ShouldNotContain(PlanKey(CarPlan));
        keys.ShouldContain(PlanKey(CushionPlan));
        model.RemainderKey = PlanKey(CarPlan);
        model.ChosenRemainder(draft, preview).ShouldBeNull();
        model.KeepRemainderIfOffered(draft, preview);
        model.RemainderKey.ShouldBeNull();
    }

    [Fact]
    public void APlannedTargetThatIsNotLoaded_MeansTheFiguresChanged()
    {
        var draft = Proposal("2000").Automatic();

        AllocationPreview.Read(draft, Dto(draft, 1900m, PlannedLoan(Guid.CreateVersion7(), 100m)), out var preview)
            .ShouldBe(PreviewReadOutcome.FiguresChanged);
        preview.ShouldBeNull();
    }

    [Fact]
    public void PlannedLines_AreNotAnAnswer_ToAManualPreview_NorIsATie()
    {
        var draft = Proposal("2000", (UnallocatedKey, "100")).ToDraft()!;
        var tie = new AllocationAskDto(1, AllocationStage.Due, [Wants(CarPlan, 700m), Wants(CushionPlan, 100m)]);

        AllocationPreview.From(draft, Dto(draft, 1200m, Line(draft.Lines[0]), PlannedPlan(CarPlan, 700m))).ShouldBeNull();
        AllocationPreview.From(draft, Dto(draft, 500m, Line(draft.Lines[0])) with { Ask = tie }).ShouldBeNull();
    }

    [Fact]
    public void FewerLinesThanAsked_IsNotAnAnswer()
    {
        var draft = Proposal("2000", (UnallocatedKey, "100")).Automatic();

        AllocationPreview.From(draft, Dto(draft, 2000m)).ShouldBeNull();
    }

    [Theory]
    [InlineData("both")]
    [InlineData("neither")]
    [InlineData("bucket")]
    [InlineData("capped")]
    [InlineData("less than asked")]
    [InlineData("zero")]
    [InlineData("currency")]
    [InlineData("twice")]
    [InlineData("the owner's own")]
    public void AMalformedPlannedLine_IsNotAnAnswer(string wrong)
    {
        var draft = Proposal("2000", (PlanKey(CushionPlan), "100")).Automatic();
        var good = PlannedPlan(CarPlan, 700m);
        AllocationPreviewLineDto[] planned = wrong switch
        {
            "both" => [good with { LoanId = CushionLoan.Id }],
            "neither" => [good with { PlanId = null }],
            "bucket" => [good with { BucketId = Car.Id }],
            "capped" => [good with { CappedBy = AllocationCap.PlanDue }],
            "less than asked" => [good with { Proposed = Pln(1m) }],
            "zero" => [PlannedPlan(CarPlan, 0m)],
            "currency" => [good with { Requested = Eur(700m), Proposed = Eur(700m) }],
            "twice" => [good, good],
            _ => [PlannedPlan(CushionPlan, 100m)],
        };

        AllocationPreview.Read(draft, Dto(draft, 500m, [Line(draft.Lines[0]), .. planned]), out _).ShouldBe(PreviewReadOutcome.Unexpected);
    }

    [Fact]
    public void APlannedLoanOfALenderTheOwnerRepaysAsAWhole_IsNotAnAnswer()
    {
        var draft = Proposal("2000", ($"lender:{Cushion.Id:D}", "100")).Automatic();
        var lender = Line(draft.Lines[0]) with
        {
            LoansOfBucketId = Cushion.Id,
            Loans = [new AllocationPreviewLoanDto(CushionLoan.Id, Pln(100m))],
        };

        AllocationPreview.Read(draft, Dto(draft, 1800m, lender, PlannedLoan(CushionLoan.Id, 100m)), out _)
            .ShouldBe(PreviewReadOutcome.Unexpected);
    }

    [Theory]
    [InlineData("one target")]
    [InlineData("both")]
    [InlineData("neither")]
    [InlineData("loan at a plan stage")]
    [InlineData("zero")]
    [InlineData("currency")]
    [InlineData("twice")]
    [InlineData("the owner's own")]
    [InlineData("nothing left")]
    [InlineData("with a preselection")]
    public void AMalformedTie_IsNotAnAnswer(string wrong)
    {
        var draft = Proposal("2000", wrong == "the owner's own" ? (PlanKey(CushionPlan), "100") : (UnallocatedKey, "100")).Automatic();
        var car = Wants(CarPlan, 700m);
        var cushion = Wants(CushionPlan, 100m);
        AllocationAskTargetDto[] targets = wrong switch
        {
            "one target" => [car],
            "both" => [car with { LoanId = CushionLoan.Id }, cushion],
            "neither" => [car with { PlanId = null }, cushion],
            "loan at a plan stage" => [new AllocationAskTargetDto(null, CushionLoan.Id, Cushion.Id, Pln(1m)), cushion],
            "zero" => [Wants(CarPlan, 0m), cushion],
            "currency" => [car with { Amount = Eur(700m) }, cushion],
            "twice" => [car, car],
            "the owner's own" => [car, cushion],
            _ => [car, cushion],
        };
        var remainder = wrong == "nothing left" ? 0m : 500m;
        var answer = Dto(draft, remainder, Line(draft.Lines[0])) with { Ask = new AllocationAskDto(1, AllocationStage.Due, targets) };
        if (wrong == "with a preselection")
        {
            answer = answer with { Preselected = new AllocationPreselectedDto(null, null, Car.Id, Pln(1m)) };
        }

        AllocationPreview.Read(draft, answer, out _).ShouldBe(PreviewReadOutcome.Unexpected);
    }

    [Fact]
    public void ATiedTargetThatIsNotLoaded_MeansTheFiguresChanged()
    {
        var draft = Proposal("500").Automatic();
        var unknown = new AllocationAskTargetDto(Guid.CreateVersion7(), null, Car.Id, Pln(400m));
        var answer = Dto(draft, 500m) with { Ask = new AllocationAskDto(1, AllocationStage.Due, [Wants(CarPlan, 700m), unknown]) };

        AllocationPreview.Read(draft, answer, out _).ShouldBe(PreviewReadOutcome.FiguresChanged);
    }

    [Fact]
    public void ThePreselection_IsNamedByItsTarget_AlsoUnallocatedByItsId()
    {
        var draft = Proposal("500").Automatic();

        var byId = Read(draft, Dto(draft, 500m) with { Preselected = new AllocationPreselectedDto(null, null, UnallocatedPln.Id, Pln(200m)) });
        var loan = Read(draft, Dto(draft, 500m) with { Preselected = new AllocationPreselectedDto(null, CarLoan.Id, null, Pln(400m)) });

        byId.Preselected!.Target.Key.ShouldBe(UnallocatedKey);
        byId.Preselected.Amount.ShouldBe(Pln(200m));
        byId.LeftAfter(true).ShouldBe(Pln(300m));
        byId.LeftAfter(false).ShouldBe(Pln(500m));
        loan.Preselected!.Target.Key.ShouldBe(LoanKey(CarLoan));
    }

    [Fact]
    public void Unallocated_CreatedSinceTheBucketsWereRead_IsKnownFromTheOverview()
    {
        var model = AllocationFormModel.Create([Cushion, Car], [], AllPlans, Array.Empty<LoanDto>(), FinTrack.Shared.Kernel.Monetary.Currency.Pln, Today, Polish);
        model.ReplaceOverview(OverviewBuckets());
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AmountText = "500";
        var draft = model.Automatic();

        var preview = Read(draft, Dto(draft, 500m) with { Preselected = new AllocationPreselectedDto(null, null, UnallocatedPln.Id, Pln(500m)) });

        preview.Preselected!.Target.Key.ShouldBe(UnallocatedKey);
    }

    [Theory]
    [InlineData("two")]
    [InlineData("none")]
    [InlineData("zero")]
    [InlineData("above the remainder")]
    [InlineData("currency")]
    public void AMalformedPreselection_IsNotAnAnswer(string wrong)
    {
        var draft = Proposal("500").Automatic();
        var good = new AllocationPreselectedDto(null, null, Car.Id, Pln(200m));
        var preselected = wrong switch
        {
            "two" => good with { LoanId = CarLoan.Id },
            "none" => good with { BucketId = null },
            "zero" => good with { Amount = Pln(0m) },
            "above the remainder" => good with { Amount = Pln(500.01m) },
            _ => good with { Amount = Eur(200m) },
        };

        AllocationPreview.Read(draft, Dto(draft, 500m) with { Preselected = preselected }, out _).ShouldBe(PreviewReadOutcome.Unexpected);
    }

    [Fact]
    public void APreselectedBucketThatIsNotLoaded_MeansTheFiguresChanged()
    {
        var draft = Proposal("500").Automatic();

        AllocationPreview.Read(draft, Dto(draft, 500m) with { Preselected = new AllocationPreselectedDto(null, null, Guid.CreateVersion7(), Pln(1m)) }, out _)
            .ShouldBe(PreviewReadOutcome.FiguresChanged);
    }
}
