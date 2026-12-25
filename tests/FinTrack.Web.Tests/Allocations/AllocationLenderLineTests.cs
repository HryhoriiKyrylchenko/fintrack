using System.Text.Json;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Allocations;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>
/// The line "all loans of a bucket" (plan 2 step 13, C13): when it is offered, what it excludes, the preview request and the Api's nested
/// shares read by index, what is sent (one ordinary loan line per share above zero, each with an ID that stays) and what the summary says.
/// </summary>
public class AllocationLenderLineTests
{
    private static readonly LoanDto LargeLoan = Loan(Cushion, Car, 1000m, 0m, LoanStatus.Open);
    private static readonly LoanDto SmallLoan = Loan(Cushion, null, 250m, 0m, LoanStatus.Open);

    private static string LenderKey => AllocationTarget.LenderKey(Cushion.Id);

    private static AllocationFormModel LenderModel(string amount = "1000", string lineAmount = "1000")
    {
        var model = Model(loans: [LargeLoan, SmallLoan, CarLoan, ClosedLoan]);
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AmountText = amount;
        Fill(model, (LenderKey, lineAmount));
        return model;
    }

    private static AllocationPreviewDto LenderAnswer(AllocationDraft draft, decimal remainder, decimal proposed, AllocationCap? cap, params (LoanDto Loan, decimal Share)[] shares) =>
        Answer(
            draft.Amount,
            Pln(remainder),
            new AllocationPreviewLineDto(
                null, null, null, null, draft.Lines[0].Amount, Pln(proposed), cap, Cushion.Id,
                [.. shares.Select(share => new AllocationPreviewLoanDto(share.Loan.Id, Pln(share.Share)))]));

    private static FinalAllocation FinalOf(AllocationFormModel model, AllocationDraft draft, params (LoanDto Loan, decimal Share)[] shares)
    {
        var preview = AllocationPreview.From(draft, LenderAnswer(draft, 0m, shares.Sum(share => share.Share), null, shares))!;
        return FinalAllocation.Build(draft, preview, null, model.RemainderId)!;
    }

    // ---- what is offered ----

    [Fact]
    public void TheLender_IsOffered_ForAnActiveBucketWithAnOpenLoanInThePaymentsCurrency_JustBeforeTheSingleLoans()
    {
        var model = Model(loans: [LargeLoan, SmallLoan, CarLoan]);
        model.SourceKey = AllocationFormModel.OutsideKey;

        var keys = model.AllTargets.Select(target => target.Key).ToList();

        keys.ShouldContain(LenderKey);
        keys.IndexOf(AllocationTarget.LenderKey(Car.Id)).ShouldBe(keys.IndexOf(LoanKey(LargeLoan)) - 1);
        keys.IndexOf(LenderKey).ShouldBeLessThan(keys.IndexOf(LoanKey(LargeLoan)));
        keys.IndexOf(LenderKey).ShouldBeGreaterThan(keys.IndexOf(PlanKey(CushionPlan)));
        var lender = model.AllTargets.Single(target => target.Key == LenderKey);
        lender.Kind.ShouldBe(AllocationTargetKind.LoansOfBucket);
        lender.LenderLoans.Select(loan => loan.Loan.Id).ShouldBe([LargeLoan.Id, SmallLoan.Id]);
        keys.ShouldContain(AllocationTarget.LenderKey(Car.Id));
    }

    [Fact]
    public void TheLender_IsNotOffered_WhenItIsTheSource()
    {
        var model = Model(loans: [LargeLoan, SmallLoan]);
        model.SourceKey = Cushion.Id.ToString();

        model.AllTargets.ShouldNotContain(target => target.Key == LenderKey);
    }

    [Fact]
    public void TheLender_IsNotOffered_WithoutAnOpenLoan()
    {
        var model = Model(loans: [ClosedLoan]);

        model.AllTargets.ShouldNotContain(target => target.Kind == AllocationTargetKind.LoansOfBucket);
    }

    [Fact]
    public void TheLender_IsNotOffered_InAnotherCurrency()
    {
        var model = Model(loans: [LargeLoan, SmallLoan]);
        model.SourceKey = Trip.Id.ToString();

        model.AllTargets.ShouldNotContain(target => target.Kind == AllocationTargetKind.LoansOfBucket);
    }

    [Fact]
    public void TheLender_IsNotOffered_WhenItsBucketIsArchived()
    {
        var model = Model(loans: [Loan(Old, null, 100m, 0m, LoanStatus.Open), Loan(Old, null, 50m, 0m, LoanStatus.Open)]);

        model.AllTargets.ShouldNotContain(target => target.Kind == AllocationTargetKind.LoansOfBucket);
    }

    [Fact]
    public void ALenderLineIsCleared_WhenAChangeOfSourceMakesItNotOffered()
    {
        var model = LenderModel();

        model.SourceKey = Cushion.Id.ToString();

        model.Lines[0].TargetKey.ShouldBeNull();
    }

    // ---- the conflicts ----

    [Fact]
    public void ALenderAndItsLoans_AreNotOfferedTogether_InEitherOrder()
    {
        var model = Model(loans: [LargeLoan, SmallLoan, CarLoan]);
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AddLine();
        model.Lines[0].TargetKey = LenderKey;

        var second = model.OfferedFor(model.Lines[1]).Select(target => target.Key).ToList();
        second.ShouldNotContain(LenderKey);
        second.ShouldNotContain(LoanKey(LargeLoan));
        second.ShouldNotContain(LoanKey(SmallLoan));
        second.ShouldContain(LoanKey(CarLoan));
        second.ShouldContain(AllocationTarget.LenderKey(Car.Id));

        model.Lines[0].TargetKey = LoanKey(SmallLoan);
        var other = model.OfferedFor(model.Lines[1]).Select(target => target.Key).ToList();
        other.ShouldNotContain(LenderKey);
        other.ShouldNotContain(LoanKey(SmallLoan));
        other.ShouldContain(LoanKey(LargeLoan));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALenderLineAndALoanOfThatLender_AreRefusedAsDuplicateLines_InEitherOrder(bool lenderFirst)
    {
        var model = Model(loans: [LargeLoan, SmallLoan]);
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AmountText = "500";
        Fill(model, lenderFirst ? [(LenderKey, "300"), (LoanKey(SmallLoan), "200")] : [(LoanKey(SmallLoan), "200"), (LenderKey, "300")]);

        var errors = model.Validate();

        errors[AllocationField.LineTarget(1)].Code.ShouldBe("allocation.duplicate_line");
        errors.ShouldNotContainKey(AllocationField.LineTarget(0));
        model.ToDraft().ShouldBeNull();
    }

    [Fact]
    public void ALenderLineAndALoanOfAnotherLender_AreNotInConflict()
    {
        var model = Model(loans: [LargeLoan, SmallLoan, CarLoan]);
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AmountText = "500";
        Fill(model, (LenderKey, "300"), (LoanKey(CarLoan), "200"));

        model.Validate().ShouldBeEmpty();
    }

    [Fact]
    public void TheRemainderChoices_NeverOfferALender_NorALoanOfALenderThatIsALine()
    {
        var model = Model(loans: [LargeLoan, SmallLoan, CarLoan]);
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AmountText = "1500";
        Fill(model, (LenderKey, "1000"));
        var draft = model.ToDraft()!;

        var keys = model.RemainderChoices(draft).Select(choice => choice.Key).ToList();

        keys.ShouldNotContain(LenderKey);
        keys.ShouldNotContain(AllocationTarget.LenderKey(Car.Id));
        keys.ShouldNotContain(LoanKey(LargeLoan));
        keys.ShouldNotContain(LoanKey(SmallLoan));
        keys.ShouldContain(LoanKey(CarLoan));
    }

    [Fact]
    public void TheRemainderChoices_OfferALoanWhoseLenderIsNotALine_ButNoLender()
    {
        var model = Model(loans: [LargeLoan, SmallLoan]);
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AmountText = "500";
        Fill(model, (BucketKey(Car), "100"));
        var draft = model.ToDraft()!;

        var keys = model.RemainderChoices(draft).Select(choice => choice.Key).ToList();

        keys.ShouldContain(LoanKey(LargeLoan));
        keys.ShouldNotContain(LenderKey);
    }

    // ---- the preview request ----

    [Fact]
    public void ThePreviewRequest_NamesTheLender_InTheApisBody()
    {
        var model = LenderModel(lineAmount: "900");

        var json = JsonSerializer.Serialize(model.ToDraft()!.ToPreviewRequest(), FinTrackJson.Options);

        json.ShouldBe(
            "{\"amount\":{\"amount\":\"1000.00\",\"currency\":\"PLN\"},\"lines\":["
            + "{\"amount\":{\"amount\":\"900.00\",\"currency\":\"PLN\"},\"planId\":null,\"loanId\":null,\"bucketId\":null,\"unallocated\":null,\"loansOfBucketId\":\"" + Cushion.Id + "\"}],"
            + "\"fromBucketId\":null,\"fromUnallocated\":null,\"mode\":\"Manual\"}");
    }

    // ---- reading the Api's answer ----

    [Fact]
    public void TheNestedShares_AreReadInTheApisOrder_WithTheirOutstandingFromTheLoadedLoans()
    {
        var draft = LenderModel().ToDraft()!;

        var preview = AllocationPreview.From(draft, LenderAnswer(draft, 0m, 1000m, null, (LargeLoan, 800m), (SmallLoan, 200m)))!;

        var row = preview.Rows.ShouldHaveSingleItem();
        row.IsLenderLine.ShouldBeTrue();
        row.Target.Kind.ShouldBe(AllocationTargetKind.LoansOfBucket);
        row.Proposed.ShouldBe(Pln(1000m));
        row.Shares!.Select(share => share.Loan.Loan.Id).ShouldBe([LargeLoan.Id, SmallLoan.Id]);
        row.Shares!.Select(share => share.Proposed).ShouldBe([Pln(800m), Pln(200m)]);
        row.Shares!.Select(share => share.Outstanding).ShouldBe([Pln(1000m), Pln(250m)]);
    }

    [Fact]
    public void AShareOfALoanThatIsNotAmongTheLoadedLoans_IsReadAsTheFiguresChanged()
    {
        var draft = LenderModel().ToDraft()!;
        var unknown = Loan(Cushion, null, 90m, 0m, LoanStatus.Open);
        var answer = LenderAnswer(draft, 0m, 1000m, null, (LargeLoan, 900m), (unknown, 100m));

        AllocationPreview.Read(draft, answer, out var preview).ShouldBe(PreviewReadOutcome.FiguresChanged);

        preview.ShouldBeNull();
        AllocationPreview.From(draft, answer).ShouldBeNull();
    }

    [Fact]
    public void ALenderLineAnswered_WithoutLoans_IsUnexpected()
    {
        var draft = LenderModel().ToDraft()!;
        var answer = Answer(draft.Amount, Pln(0m), new AllocationPreviewLineDto(null, null, null, null, Pln(1000m), Pln(1000m), null, Cushion.Id, null));

        AllocationPreview.Read(draft, answer, out _).ShouldBe(PreviewReadOutcome.Unexpected);
    }

    [Fact]
    public void ALenderLineAnswered_ForAnotherLender_IsUnexpected()
    {
        var draft = LenderModel().ToDraft()!;
        var answer = Answer(draft.Amount, Pln(0m), new AllocationPreviewLineDto(null, null, null, null, Pln(1000m), Pln(1000m), null, Car.Id, []));

        AllocationPreview.Read(draft, answer, out _).ShouldBe(PreviewReadOutcome.Unexpected);
    }

    [Fact]
    public void ALenderWithoutOpenLoans_IsProposedAtZero_WithNoShares_AndItsCap()
    {
        var draft = LenderModel().ToDraft()!;

        var preview = AllocationPreview.From(draft, LenderAnswer(draft, 1000m, 0m, AllocationCap.LoanOutstanding))!;

        var row = preview.Rows.ShouldHaveSingleItem();
        row.Shares.ShouldNotBeNull().ShouldBeEmpty();
        row.IsNotSent.ShouldBeTrue();
        row.CappedBy.ShouldBe(AllocationCap.LoanOutstanding);
        AllocationCapLabels.Text(L, AllocationCap.LoanOutstanding, row.Target).ShouldBe("Capped at what the loans of Cushion still owe");
        AllocationCapLabels.Text(L, AllocationCap.LoanOutstanding, draft.Lines[0].Target).ShouldNotBe(L["Allocation.Cap.LoanOutstanding"].Value);
    }

    [Fact]
    public void TheLoanCapOfASingleLoan_KeepsItsOwnText()
    {
        var target = AllocationTarget.ForLoan(new FinTrack.Web.Loans.LoanRow(LargeLoan, new Dictionary<Guid, FinTrack.Budget.Contracts.V1.Buckets.BucketDto> { [Cushion.Id] = Cushion }));

        AllocationCapLabels.Text(L, AllocationCap.LoanOutstanding, target).ShouldBe("Capped at what the loan still owes");
    }

    // ---- what is sent ----

    [Fact]
    public void ALenderLine_IsSentAsOneOrdinaryLoanLinePerShareAboveZero_InTheApisOrder()
    {
        var model = LenderModel();
        var draft = model.ToDraft()!;

        var final = FinalOf(model, draft, (LargeLoan, 800m), (SmallLoan, 200m));

        final.Lines.Select(line => (line.Target.LoanId, line.Amount)).ShouldBe([((Guid?)LargeLoan.Id, Pln(800m)), ((Guid?)SmallLoan.Id, Pln(200m))]);
        final.Lines.ShouldAllBe(line => line.Target.Kind == AllocationTargetKind.Loan && !line.IsRemainder && line.PartOf!.Key == LenderKey);
        final.Lines.Sum(line => line.Amount.Amount).ShouldBe(1000m);
    }

    [Fact]
    public void AShareOfZero_IsLeftOutOfWhatIsSent_AndOfTheCommand()
    {
        var model = LenderModel();
        var draft = model.ToDraft()!;

        var final = FinalOf(model, draft, (LargeLoan, 1000m), (SmallLoan, 0m));

        final.Lines.ShouldHaveSingleItem().Target.LoanId.ShouldBe(LargeLoan.Id);
        var command = final.ToCommand(null);
        command.Lines.ShouldHaveSingleItem().LoanId.ShouldBe(LargeLoan.Id);
        command.Lines[0].Amount.ShouldBe(Pln(1000m));
        final.ToPreviewRequest().Lines.ShouldHaveSingleItem().LoanId.ShouldBe(LargeLoan.Id);
    }

    [Fact]
    public void TheCommand_IsAnOrdinaryAllocation_WithOneEntryIdPerShare_AndTheLenderNowhereInIt()
    {
        var model = LenderModel();
        var draft = model.ToDraft()!;
        var final = FinalOf(model, draft, (LargeLoan, 800m), (SmallLoan, 200m));

        var command = final.ToCommand(null);
        var json = JsonSerializer.Serialize(command, FinTrackJson.Options);

        command.Lines.Select(line => line.LoanId).ShouldBe([LargeLoan.Id, SmallLoan.Id]);
        command.Lines.Select(line => line.Id).Distinct().Count().ShouldBe(2);
        command.Lines.ShouldAllBe(line => line.Id != model.Lines[0].Id && line.Id != Guid.Empty);
        command.GroupId.ShouldBe(model.GroupId);
        json.ShouldNotContain("loansOfBucketId");
    }

    [Fact]
    public void TheShareIds_AreTheSame_ForTwoBuildsOfTheSameFinalAllocation_AndForALaterPreview()
    {
        var model = LenderModel();
        var draft = model.ToDraft()!;

        var first = FinalOf(model, draft, (LargeLoan, 800m), (SmallLoan, 200m));
        var second = FinalOf(model, draft, (LargeLoan, 800m), (SmallLoan, 200m));
        var again = FinalOf(model, model.ToDraft()!, (LargeLoan, 800m), (SmallLoan, 200m));

        second.Lines.Select(line => line.Id).ShouldBe(first.Lines.Select(line => line.Id));
        again.Lines.Select(line => line.Id).ShouldBe(first.Lines.Select(line => line.Id));
        first.ToCommand(null).Lines.Select(line => line.Id).ShouldBe(second.ToCommand(null).Lines.Select(line => line.Id));
    }

    [Fact]
    public void TheShareIds_AreRenewed_ForTheNextAllocation()
    {
        var model = LenderModel();
        var first = FinalOf(model, model.ToDraft()!, (LargeLoan, 800m), (SmallLoan, 200m));

        model.StartAnother();
        model.AmountText = "1000";
        Fill(model, (LenderKey, "1000"));
        var next = FinalOf(model, model.ToDraft()!, (LargeLoan, 800m), (SmallLoan, 200m));

        next.Lines.Select(line => line.Id).Intersect(first.Lines.Select(line => line.Id)).ShouldBeEmpty();
    }

    [Fact]
    public void TheFinalCheck_IsAnOrdinaryPreviewOfTheLoanLines_AndACappedShareIsStale()
    {
        var model = LenderModel();
        var draft = model.ToDraft()!;
        var final = FinalOf(model, draft, (LargeLoan, 800m), (SmallLoan, 200m));
        var request = final.ToPreviewRequest();

        request.Lines.Select(line => (line.LoanId, line.LoansOfBucketId)).ShouldBe([((Guid?)LargeLoan.Id, (Guid?)null), ((Guid?)SmallLoan.Id, (Guid?)null)]);

        var asLoans = Answer(
            final.Amount,
            Pln(0m),
            new AllocationPreviewLineDto(null, LargeLoan.Id, null, null, Pln(800m), Pln(800m), null),
            new AllocationPreviewLineDto(null, SmallLoan.Id, null, null, Pln(200m), Pln(200m), null));
        FinalCheck.Decide(final, asLoans).Outcome.ShouldBe(FinalCheckOutcome.Confirm);

        var capped = Answer(
            final.Amount,
            Pln(50m),
            new AllocationPreviewLineDto(null, LargeLoan.Id, null, null, Pln(800m), Pln(800m), null),
            new AllocationPreviewLineDto(null, SmallLoan.Id, null, null, Pln(200m), Pln(150m), AllocationCap.LoanOutstanding));
        FinalCheck.Decide(final, capped).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Fact]
    public void MoreThanFiftyLinesToSend_AreRefused_WithTheCountAndTheLimit()
    {
        var loans = Enumerable.Range(0, 51).Select(_ => Loan(Cushion, null, 10m, 0m, LoanStatus.Open)).ToList();
        var model = Model(loans: loans);
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AmountText = "510";
        Fill(model, (LenderKey, "510"));
        var draft = model.ToDraft()!;
        var shares = loans.Select(loan => new AllocationPreviewLoanDto(loan.Id, Pln(10m))).ToList();
        var answer = Answer(draft.Amount, Pln(0m), new AllocationPreviewLineDto(null, null, null, null, Pln(510m), Pln(510m), null, Cushion.Id, shares));
        var preview = AllocationPreview.From(draft, answer)!;

        var final = FinalAllocation.Build(draft, preview, null, model.RemainderId)!;

        final.Lines.Count.ShouldBe(51);
        var error = final.TooManyLines.ShouldNotBeNull();
        error.Code.ShouldBe("input.lines_too_many");
        error.Parameters["count"].ShouldBe("51");
        error.Parameters["max"].ShouldBe("50");
    }

    [Fact]
    public void FiftyLinesToSend_AreAccepted()
    {
        var loans = Enumerable.Range(0, 50).Select(_ => Loan(Cushion, null, 10m, 0m, LoanStatus.Open)).ToList();
        var model = Model(loans: loans);
        model.SourceKey = AllocationFormModel.OutsideKey;
        model.AmountText = "500";
        Fill(model, (LenderKey, "500"));
        var draft = model.ToDraft()!;
        var shares = loans.Select(loan => new AllocationPreviewLoanDto(loan.Id, Pln(10m))).ToList();
        var answer = Answer(draft.Amount, Pln(0m), new AllocationPreviewLineDto(null, null, null, null, Pln(500m), Pln(500m), null, Cushion.Id, shares));

        var final = FinalAllocation.Build(draft, AllocationPreview.From(draft, answer)!, null, model.RemainderId)!;

        final.TooManyLines.ShouldBeNull();
    }

    // ---- the summary ----

    [Fact]
    public void TheSummary_HasOneRowPerShare_NamedAsALoanLine_WithThePartOfNote_AndZeroSharesAsNotSent()
    {
        var model = LenderModel();
        var draft = model.ToDraft()!;
        var final = FinalOf(model, draft, (LargeLoan, 1000m), (SmallLoan, 0m));

        var summary = AllocationSummary.From(final, new FinalCheck(FinalCheckOutcome.Confirm), null);

        summary.Rows.Count.ShouldBe(2);
        var sent = summary.Rows[0];
        sent.Kind.ShouldBe(SummaryRowKind.Line);
        sent.Target.Describe(L, English).ShouldStartWith("Loan: ");
        sent.Amount.ShouldBe(Pln(1000m));
        sent.Notes(L, English).ShouldBe(["Part of: all loans of Cushion"]);

        var notSent = summary.Rows[1];
        notSent.Kind.ShouldBe(SummaryRowKind.NotSent);
        notSent.Target.LoanId.ShouldBe(SmallLoan.Id);
        notSent.Amount.ShouldBe(Pln(0m));
        notSent.Notes(L, English).ShouldBe(["Not sent", "Part of: all loans of Cushion"]);
    }

    [Fact]
    public void TheTargetOfALenderLine_ReadsAsAllLoansOfTheBucket()
    {
        var target = LenderModel().AllTargets.Single(candidate => candidate.Key == LenderKey);

        target.Describe(L, English).ShouldBe("All loans of Cushion (PLN)");
    }

    // ---- the link from the Loans screen ----

    [Fact]
    public void Preselect_WithALender_FillsTheFirstLine_TheAmountAndOutsideMoney()
    {
        var model = Model(loans: [LargeLoan, SmallLoan]);

        model.Preselect("outside", "1250.50", null, null, Cushion.Id.ToString());

        model.IsOutside.ShouldBeTrue();
        model.Currency.ShouldBe(Currency.Pln);
        model.Lines.ShouldHaveSingleItem().TargetKey.ShouldBe(LenderKey);
        model.Lines[0].AmountText.ShouldBe(model.AmountText);
        model.AmountText.ShouldNotBeNullOrEmpty();
        model.Validate().ShouldBeEmpty();
    }

    [Fact]
    public void Preselect_WithALenderInAnotherCurrency_ChoosesThatCurrencyForOutsideMoney()
    {
        var tripLoans = new[] { Loan(Trip, null, 100m, 0m, LoanStatus.Open), Loan(Trip, null, 50m, 0m, LoanStatus.Open) };
        var model = Model(loans: tripLoans);

        model.Preselect("outside", "150", null, null, Trip.Id.ToString());

        model.Currency.ShouldBe(Currency.Eur);
        model.Lines[0].TargetKey.ShouldBe(AllocationTarget.LenderKey(Trip.Id));
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData(null)]
    [InlineData("")]
    public void Preselect_IgnoresAnUnreadableLender_ButKeepsTheAmountAndSource(string? lender)
    {
        var model = Model(loans: [LargeLoan, SmallLoan]);

        model.Preselect("outside", "300", null, null, lender);

        model.IsOutside.ShouldBeTrue();
        model.AmountText.ShouldNotBeNullOrEmpty();
        model.Lines[0].TargetKey.ShouldBeNull();
    }

    [Fact]
    public void Preselect_IgnoresAnUnknownLender_AnArchivedOne_AndOneWithoutAnOpenLoan()
    {
        var model = Model(loans: [LargeLoan, SmallLoan, Loan(Old, null, 100m, 0m, LoanStatus.Open), ClosedLoan]);

        model.Preselect("outside", "300", null, null, Guid.CreateVersion7().ToString());
        model.Lines[0].TargetKey.ShouldBeNull();

        model.Preselect("outside", "300", null, null, Old.Id.ToString());
        model.Lines[0].TargetKey.ShouldBeNull();

        var withoutOpen = Model(loans: [ClosedLoan]);
        withoutOpen.Preselect("outside", "300", null, null, Cushion.Id.ToString());
        withoutOpen.Lines[0].TargetKey.ShouldBeNull();
        withoutOpen.AmountText.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void Preselect_WithALoanAndALender_TakesTheLoan()
    {
        var model = Model(loans: [LargeLoan, SmallLoan]);

        model.Preselect("outside", "300", SmallLoan.Id.ToString(), null, Cushion.Id.ToString());

        model.Lines.ShouldHaveSingleItem().TargetKey.ShouldBe(LoanKey(SmallLoan));
    }

    [Fact]
    public void SharesThatDoNotAddUpToTheLinesProposal_AreUnexpected()
    {
        var draft = LenderModel().ToDraft()!;

        AllocationPreview.Read(draft, LenderAnswer(draft, 0m, 1000m, null, (LargeLoan, 800m), (SmallLoan, 100m)), out var preview).ShouldBe(PreviewReadOutcome.Unexpected);

        preview.ShouldBeNull();
    }

    [Fact]
    public void ALoanNamedTwiceInOneLine_IsUnexpected()
    {
        var draft = LenderModel().ToDraft()!;

        AllocationPreview.Read(draft, LenderAnswer(draft, 0m, 1000m, null, (LargeLoan, 500m), (LargeLoan, 500m)), out _).ShouldBe(PreviewReadOutcome.Unexpected);
    }

    [Fact]
    public void TheLinesCheck_FollowsTheRemainderChoice_SoLeavingTheRestInTheSourceCanLiftIt()
    {
        var loans = Enumerable.Range(0, 50).Select(_ => Loan(Cushion, null, 10m, 0m, LoanStatus.Open)).ToList();
        var model = Model(loans: loans);
        model.SourceKey = Car.Id.ToString();
        model.AmountText = "600";
        Fill(model, (LenderKey, "500"));
        var draft = model.ToDraft()!;
        var shares = loans.Select(loan => new AllocationPreviewLoanDto(loan.Id, Pln(10m))).ToList();
        var answer = Answer(draft.Amount, Pln(100m), new AllocationPreviewLineDto(null, null, null, null, Pln(500m), Pln(500m), null, Cushion.Id, shares));
        var preview = AllocationPreview.From(draft, answer)!;

        FinalAllocation.TooManyLinesOf(preview, null).ShouldBeNull();
        var toBucket = model.RemainderChoices(draft).First(choice => !choice.IsLeave);
        var tooMany = FinalAllocation.TooManyLinesOf(preview, toBucket).ShouldNotBeNull();
        tooMany.Parameters["count"].ShouldBe("51");
        FinalAllocation.TooManyLinesOf(preview, model.RemainderChoices(draft).Single(choice => choice.IsLeave)).ShouldBeNull();
    }
}
