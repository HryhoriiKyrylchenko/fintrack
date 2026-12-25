using System.Text.Json;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Allocations;
using FinTrack.Web.Formatting;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>
/// What is sent once the owner confirms (plan 1b step 18, B16): the lines at their proposed amounts plus the remainder as one more line (or
/// less money when it stays in the source), the final check of exactly that request, "Raise the limit to X?" and the refusals.
/// </summary>
public class AllocationConfirmationTests
{
    // 2 000,00 PLN of new money: Car's plan asked 800 (due 700), the Cushion loan 1 000; 300 is left.
    private static (AllocationFormModel Model, AllocationDraft Draft, AllocationPreview Preview) Scenario()
    {
        var model = Outside("2000", (PlanKey(CarPlan), "800"), (LoanKey(CushionLoan), "1000"));
        var draft = model.ToDraft()!;
        return (model, draft, PreviewOf(draft, 300m, (700m, AllocationCap.PlanDue), (null, null)));
    }

    private static AllocationRemainderChoice Choice(AllocationFormModel model, AllocationDraft draft, string key) =>
        model.RemainderChoices(draft).Single(choice => choice.Key == key);

    private static FinalAllocation Final(string remainderKey = UnallocatedKey)
    {
        var (model, draft, preview) = Scenario();
        return FinalAllocation.Build(draft, preview, Choice(model, draft, remainderKey), model.RemainderId)!;
    }

    [Fact]
    public void TheRemainderLine_IsTheLastLine_WithThePreviewsRemainder_AndTheFormsRemainderId()
    {
        var (model, draft, preview) = Scenario();

        var final = FinalAllocation.Build(draft, preview, Choice(model, draft, UnallocatedKey), model.RemainderId)!;

        final.Lines.Select(line => (line.Target.Key, line.Amount, line.IsRemainder)).ShouldBe(
        [
            (PlanKey(CarPlan), Pln(700m), false),
            (LoanKey(CushionLoan), Pln(1000m), false),
            (UnallocatedKey, Pln(300m), true),
        ]);
        final.Lines.Select(line => line.Id).ShouldBe([model.Lines[0].Id, model.Lines[1].Id, model.RemainderId]);
        final.Amount.ShouldBe(Pln(2000m));
        final.RemainderLine!.Target.Key.ShouldBe(UnallocatedKey);
        final.StaysInSource.ShouldBeFalse();
    }

    [Fact]
    public void WithARemainder_ACarefulChoiceIsRequired_ThereIsNoDefault()
    {
        var (model, draft, preview) = Scenario();

        FinalAllocation.Build(draft, preview, null, model.RemainderId).ShouldBeNull();
    }

    [Fact]
    public void WithoutARemainder_NoChoiceIsNeeded_AndNoRemainderLineIsMade()
    {
        var model = Outside("1700", (PlanKey(CarPlan), "700"), (LoanKey(CushionLoan), "1000"));
        var draft = model.ToDraft()!;
        var preview = PreviewOf(draft, 0m, (null, null), (null, null));

        var final = FinalAllocation.Build(draft, preview, null, model.RemainderId)!;

        final.Lines.Count.ShouldBe(2);
        final.RemainderLine.ShouldBeNull();
        final.Choice.ShouldBeNull();
        final.Amount.ShouldBe(Pln(1700m));
    }

    [Fact]
    public void ALineProposedAtZero_IsLeftOut_AndItsAskedAmountIsNotSent()
    {
        var model = Outside("100", (PlanKey(CarPlan), "800"), (LoanKey(CushionLoan), "1000"));
        var draft = model.ToDraft()!;
        var preview = PreviewOf(draft, 0m, (100m, AllocationCap.PaymentUsedUp), (0m, AllocationCap.PaymentUsedUp));

        var final = FinalAllocation.Build(draft, preview, null, model.RemainderId)!;

        final.Lines.ShouldHaveSingleItem().Amount.ShouldBe(Pln(100m));
        final.Lines[0].Target.Key.ShouldBe(PlanKey(CarPlan));
    }

    [Fact]
    public void LeavingTheRemainderInABucketSource_SendsLessMoney_AndNoRemainderLine()
    {
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();
        model.AmountText = "2000";
        Fill(model, (PlanKey(CarPlan), "800"), (LoanKey(CarLoan), "400"));
        var draft = model.ToDraft()!;
        var preview = PreviewOf(draft, 900m, (700m, AllocationCap.PlanDue), (400m, null));

        var final = FinalAllocation.Build(draft, preview, Choice(model, draft, AllocationRemainderChoice.LeaveKey), model.RemainderId)!;

        final.Amount.ShouldBe(Pln(1100m));
        final.RemainderLine.ShouldBeNull();
        final.StaysInSource.ShouldBeTrue();
        final.Lines.Select(line => line.Amount).ShouldBe([Pln(700m), Pln(400m)]);
        final.Lines.Sum(line => line.Amount.Amount).ShouldBe(final.Amount.Amount);
    }

    [Fact]
    public void WhenNothingIsSentAndTheRestStays_TheAllocationIsEmpty()
    {
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();
        model.AmountText = "50";
        Fill(model, (PlanKey(CarPlan), "50"));
        var draft = model.ToDraft()!;
        var preview = PreviewOf(draft, 50m, (0m, AllocationCap.PlanDue));

        var final = FinalAllocation.Build(draft, preview, Choice(model, draft, AllocationRemainderChoice.LeaveKey), model.RemainderId)!;

        final.IsEmpty.ShouldBeTrue();
        final.Amount.ShouldBe(Pln(0m));
    }

    [Fact]
    public void TheFinalCheckRequest_IsExactlyWhatWouldBeSent()
    {
        var final = Final();

        var json = JsonSerializer.Serialize(final.ToPreviewRequest(), FinTrackJson.Options);

        json.ShouldBe(
            "{\"amount\":{\"amount\":\"2000.00\",\"currency\":\"PLN\"},\"lines\":["
            + "{\"amount\":{\"amount\":\"700.00\",\"currency\":\"PLN\"},\"planId\":\"" + CarPlan.Id + "\",\"loanId\":null,\"bucketId\":null,\"unallocated\":null,\"loansOfBucketId\":null},"
            + "{\"amount\":{\"amount\":\"1000.00\",\"currency\":\"PLN\"},\"planId\":null,\"loanId\":\"" + CushionLoan.Id + "\",\"bucketId\":null,\"unallocated\":null,\"loansOfBucketId\":null},"
            + "{\"amount\":{\"amount\":\"300.00\",\"currency\":\"PLN\"},\"planId\":null,\"loanId\":null,\"bucketId\":null,\"unallocated\":\"PLN\",\"loansOfBucketId\":null}],"
            + "\"fromBucketId\":null,\"fromUnallocated\":null,\"mode\":\"Manual\"}");
    }

    [Fact]
    public void TheCommand_IsExactlyTheApisBody_WithOneGroupIdAndOneIdPerLine()
    {
        var (model, draft, preview) = Scenario();
        var final = FinalAllocation.Build(draft, preview, Choice(model, draft, UnallocatedKey), model.RemainderId)!;

        var json = JsonSerializer.Serialize(final.ToCommand(null), FinTrackJson.Options);

        json.ShouldBe(
            "{\"groupId\":\"" + model.GroupId + "\",\"amount\":{\"amount\":\"2000.00\",\"currency\":\"PLN\"},\"occurredOn\":\"2026-11-29\",\"lines\":["
            + "{\"id\":\"" + model.Lines[0].Id + "\",\"amount\":{\"amount\":\"700.00\",\"currency\":\"PLN\"},\"planId\":\"" + CarPlan.Id + "\",\"loanId\":null,\"bucketId\":null,\"unallocated\":null,\"raiseLimit\":null},"
            + "{\"id\":\"" + model.Lines[1].Id + "\",\"amount\":{\"amount\":\"1000.00\",\"currency\":\"PLN\"},\"planId\":null,\"loanId\":\"" + CushionLoan.Id + "\",\"bucketId\":null,\"unallocated\":null,\"raiseLimit\":null},"
            + "{\"id\":\"" + model.RemainderId + "\",\"amount\":{\"amount\":\"300.00\",\"currency\":\"PLN\"},\"planId\":null,\"loanId\":null,\"bucketId\":null,\"unallocated\":\"PLN\",\"raiseLimit\":null}],"
            + "\"fromBucketId\":null,\"fromUnallocated\":null,\"note\":null,\"tags\":[]}");
    }

    [Fact]
    public void TheCommand_CarriesTheSource_TheNote_AndTheTags_AndTheRaiseOnlyOnTheRemaindersLine()
    {
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();
        model.AmountText = "500";
        model.Note = "Bonus";
        model.AddTag("work");
        Fill(model, (PlanKey(CarPlan), "200"));
        var draft = model.ToDraft()!;
        var preview = PreviewOf(draft, 300m, (null, null));
        var final = FinalAllocation.Build(draft, preview, Choice(model, draft, BucketKey(Car)), model.RemainderId)!;
        var raise = new AllocationRaise(model.RaiseId, Pln(1500m));

        var command = final.ToCommand(raise);

        command.FromBucketId.ShouldBe(Cushion.Id);
        command.FromUnallocated.ShouldBeNull();
        command.Note.ShouldBe("Bonus");
        command.Tags.ShouldBe(["work"]);
        command.Lines[0].RaiseLimit.ShouldBeNull();
        command.Lines[1].Id.ShouldBe(model.RemainderId);
        command.Lines[1].RaiseLimit!.Id.ShouldBe(model.RaiseId);
        command.Lines[1].RaiseLimit!.Limit.ShouldBe(Pln(1500m));
        command.Lines[1].BucketId.ShouldBe(Car.Id);
    }

    [Fact]
    public void FromUnallocated_TheCommandNamesTheCurrency()
    {
        var model = Model();
        model.SourceKey = UnallocatedKey;
        model.AmountText = "100";
        Fill(model, (BucketKey(Car), "100"));
        var draft = model.ToDraft()!;
        var final = FinalAllocation.Build(draft, PreviewOf(draft, 0m, (null, null)), null, model.RemainderId)!;

        var command = final.ToCommand(null);

        command.FromBucketId.ShouldBeNull();
        command.FromUnallocated.ShouldBe(Currency.Pln);
    }

    private static AllocationPreviewDto AnswerFor(FinalAllocation final, decimal remainder, params (decimal? Proposed, AllocationCap? Cap)[] proposals)
    {
        var lines = final.Lines.Select((line, index) =>
            new AllocationPreviewLineDto(line.Target.PlanId, line.Target.LoanId, line.Target.BucketId, line.Target.UnallocatedCurrency, line.Amount,
                Money.From(proposals[index].Proposed ?? line.Amount.Amount, line.Amount.Currency), proposals[index].Cap)).ToArray();
        return Answer(final.Amount, Money.From(remainder, final.Amount.Currency), lines);
    }

    private static FinalAllocation FinalWithRemainderTo(string key)
    {
        var model = Outside("2000", (LoanKey(CushionLoan), "1000"));
        var draft = model.ToDraft()!;
        var preview = PreviewOf(draft, 1000m, (null, null));
        return FinalAllocation.Build(draft, preview, Choice(model, draft, key), model.RemainderId)!;
    }

    [Fact]
    public void FinalCheck_EveryLineAsAsked_AndNothingLeft_Confirms()
    {
        var final = Final();

        var check = FinalCheck.Decide(final, AnswerFor(final, 0m, (null, null), (null, null), (null, null)));

        check.Outcome.ShouldBe(FinalCheckOutcome.Confirm);
        check.Prepayments.ShouldBeNull();
    }

    [Fact]
    public void FinalCheck_ARemainderToAPlanAboveWhatItAsksNow_IsAPrepayment_SentAtItsFullAmount()
    {
        var final = FinalWithRemainderTo(PlanKey(CarPlan));

        var check = FinalCheck.Decide(final, AnswerFor(final, 300m, (null, null), (700m, AllocationCap.PlanDue)));

        check.Outcome.ShouldBe(FinalCheckOutcome.Prepayment);
        check.DueNowOf(final.RemainderLine!.Id).ShouldBe(Pln(700m));
        final.RemainderLine!.Amount.ShouldBe(Pln(1000m));
        final.ToCommand(null).Lines[^1].Amount.ShouldBe(Pln(1000m));
    }

    [Fact]
    public void FinalCheck_ARemainderToAPlanWithinWhatItAsksNow_Confirms()
    {
        var final = FinalWithRemainderTo(PlanKey(CarPlan));

        FinalCheck.Decide(final, AnswerFor(final, 0m, (null, null), (null, null))).Outcome.ShouldBe(FinalCheckOutcome.Confirm);
    }

    [Fact]
    public void FinalCheck_ARemainderOverTheLimitsRoom_OffersTheRaise()
    {
        var final = FinalWithRemainderTo(BucketKey(Car));

        var check = FinalCheck.Decide(final, AnswerFor(final, 400m, (null, null), (600m, AllocationCap.LimitRoom)));

        check.Outcome.ShouldBe(FinalCheckOutcome.RaiseLimit);
    }

    [Fact]
    public void FinalCheck_ARemainderToALoanThatOwesLess_CannotBeConfirmed()
    {
        var final = FinalWithRemainderTo(LoanKey(CarLoan));

        var check = FinalCheck.Decide(final, AnswerFor(final, 600m, (null, null), (400m, AllocationCap.LoanOutstanding)));

        check.Outcome.ShouldBe(FinalCheckOutcome.LoanCannotTakeRemainder);
    }

    [Fact]
    public void FinalCheck_ARemainderLineUsedUp_IsStale()
    {
        var final = FinalWithRemainderTo(UnallocatedKey);

        FinalCheck.Decide(final, AnswerFor(final, 1000m, (null, null), (0m, AllocationCap.PaymentUsedUp))).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Theory]
    [InlineData(650, AllocationCap.PlanDue)]
    [InlineData(650, AllocationCap.LimitRoom)]
    [InlineData(650, AllocationCap.PaymentUsedUp)]
    public void FinalCheck_AnOriginalLineThatIsCappedNow_MeansTheFiguresChanged(int proposed, AllocationCap cap)
    {
        var final = Final();

        var check = FinalCheck.Decide(final, AnswerFor(final, 50m, (proposed, cap), (null, null), (null, null)));

        check.Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Fact]
    public void FinalCheck_AnOriginalLineBelowItsRequestWithoutACap_IsAlsoStale()
    {
        var final = Final();

        FinalCheck.Decide(final, AnswerFor(final, 0m, (650m, null), (null, null), (null, null))).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Fact]
    public void FinalCheck_SomethingLeftOver_WithNoRemainderLine_IsStale()
    {
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();
        model.AmountText = "1000";
        Fill(model, (PlanKey(CarPlan), "800"));
        var draft = model.ToDraft()!;
        var preview = PreviewOf(draft, 300m, (700m, AllocationCap.PlanDue));
        var final = FinalAllocation.Build(draft, preview, Choice(model, draft, AllocationRemainderChoice.LeaveKey), model.RemainderId)!;

        FinalCheck.Decide(final, AnswerFor(final, 0m, (null, null))).Outcome.ShouldBe(FinalCheckOutcome.Confirm);
        FinalCheck.Decide(final, AnswerFor(final, 5m, (null, null))).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Fact]
    public void FinalCheck_ARemainderLineUncappedButSomethingLeft_IsStale()
    {
        var final = Final();

        FinalCheck.Decide(final, AnswerFor(final, 1m, (null, null), (null, null), (null, null))).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Fact]
    public void FinalCheck_AnAnswerForAnotherRequestedAmount_IsStale_EvenWhenThatLineIsUncapped()
    {
        var final = Final();
        var answer = AnswerFor(final, 0m, (null, null), (null, null), (null, null));
        var other = Money.From(final.Lines[0].Amount.Amount + 1m, final.Lines[0].Amount.Currency);
        var changed = answer with { Lines = [answer.Lines[0] with { Requested = other, Proposed = other }, .. answer.Lines.Skip(1)] };

        FinalCheck.Decide(final, changed).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Fact]
    public void FinalCheck_ADifferentShapeOfAnswer_IsStale()
    {
        var final = Final();
        var answer = AnswerFor(final, 0m, (null, null), (null, null), (null, null));

        FinalCheck.Decide(final, answer with { Lines = answer.Lines.Take(2).ToList() }).Outcome.ShouldBe(FinalCheckOutcome.Stale);
        FinalCheck.Decide(final, answer with { Lines = [answer.Lines[1], answer.Lines[0], answer.Lines[2]] }).Outcome.ShouldBe(FinalCheckOutcome.Stale);
        FinalCheck.Decide(final, answer with { Lines = [answer.Lines[0] with { Requested = Pln(1m) }, answer.Lines[1], answer.Lines[2]] }).Outcome.ShouldBe(FinalCheckOutcome.Stale);
    }

    [Fact]
    public void TheRaise_IsTheBucketsNetContributedPlusEveryFinalLineToIt_WhenAboveTheLimit()
    {
        // The plan line sends 700 and the remainder 300 to Car: 1 000 + 700 + 300.
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();
        model.AmountText = "1000";
        Fill(model, (PlanKey(CarPlan), "700"));
        var draft = model.ToDraft()!;
        var final = FinalAllocation.Build(draft, PreviewOf(draft, 300m, (null, null)), Choice(model, draft, BucketKey(Car)), model.RemainderId)!;

        var offer = AllocationRaiseOffer.For(final, Summary(Car, 1000m, 1000m, limit: 1200m));

        offer.ShouldNotBeNull();
        offer.RaiseTo.ShouldBe(Pln(2000m));
        offer.Limit.ShouldBe(Pln(1200m));
    }

    [Fact]
    public void TheRaise_ForAPlanRemainder_IsForThePlansBucket()
    {
        var final = FinalWithRemainderTo(PlanKey(CarPlan));

        var offer = AllocationRaiseOffer.For(final, Summary(Car, 500m, 500m, limit: 1200m));

        offer!.RaiseTo.ShouldBe(Pln(1500m));
    }

    [Fact]
    public void TheRaise_IsOnlyOffered_WhenTheSumIsAboveTheLimit()
    {
        var final = FinalWithRemainderTo(BucketKey(Car));

        AllocationRaiseOffer.For(final, Summary(Car, 100m, 100m, limit: 1100m)).ShouldBeNull();
        AllocationRaiseOffer.For(final, Summary(Car, 100m, 100m, limit: 1099.99m))!.RaiseTo.ShouldBe(Pln(1100m));
        AllocationRaiseOffer.For(final, Summary(Car, 100m, 100m, limit: 5000m)).ShouldBeNull();
    }

    [Fact]
    public void NoRaise_WithoutALimitInForce_OrWithoutTheBucketsFigures_OrForAnotherBucket()
    {
        var final = FinalWithRemainderTo(BucketKey(Car));

        AllocationRaiseOffer.For(final, Summary(Car, 100m, 100m, limit: null)).ShouldBeNull();
        AllocationRaiseOffer.For(final, null).ShouldBeNull();
        AllocationRaiseOffer.For(final, Summary(Cushion, 100m, 100m, limit: 50m)).ShouldBeNull();
    }

    [Fact]
    public void NoRaise_WhenTheRemainderGoesToALoanOrUnallocated_OrThereIsNoRemainderLine()
    {
        AllocationRaiseOffer.For(FinalWithRemainderTo(LoanKey(CarLoan)), Summary(Car, 100m, 100m, limit: 50m)).ShouldBeNull();
        AllocationRaiseOffer.For(FinalWithRemainderTo(UnallocatedKey), Summary(UnallocatedPln, 100m, 100m, limit: 50m)).ShouldBeNull();

        var model = Outside("700", (PlanKey(CarPlan), "700"));
        var draft = model.ToDraft()!;
        var noRemainder = FinalAllocation.Build(draft, PreviewOf(draft, 0m, (null, null)), null, model.RemainderId)!;
        AllocationRaiseOffer.For(noRemainder, Summary(Car, 1000m, 1000m, limit: 50m)).ShouldBeNull();
    }

    [Theory]
    [InlineData("plan.not_found", true)]
    [InlineData("loan.not_found", true)]
    [InlineData("loan.closed", true)]
    [InlineData("bucket.limit_exceeded", false)]
    [InlineData("bucket.insufficient_funds", false)]
    public void AMissingPlanOrLoan_ReadsThemAgain(string code, bool expected) =>
        AllocationRefusal.ReadsPlansAndLoansAgain(code).ShouldBe(expected);

    [Theory]
    [InlineData("bucket.limit_exceeded", false, true, true)]
    [InlineData("bucket.limit_exceeded", true, true, false)]
    [InlineData("bucket.limit_exceeded", false, false, false)]
    [InlineData("loan.repayment_exceeds_outstanding", false, true, false)]
    public void TheRaise_IsOfferedOnlyForTheLimitRefusal_OnceAndOnlyWithAnOffer(string code, bool raiseWasSent, bool offerAvailable, bool expected) =>
        AllocationRefusal.OffersRaise(code, raiseWasSent, offerAvailable).ShouldBe(expected);

    [Theory]
    [InlineData("bucket.limit_exceeded", false, true)]
    [InlineData("bucket.limit_exceeded", true, false)]
    [InlineData("bucket.insufficient_funds", false, false)]
    public void TheOverviewIsWorthReading_OnlyForALimitRefusalWithoutASentRaise(string code, bool raiseWasSent, bool expected) =>
        AllocationRefusal.MayOfferRaise(code, raiseWasSent).ShouldBe(expected);

    [Fact]
    public void TheSummary_ListsTheLinesThenTheRemainderThenTheLinesNotSent_WithTheAmountTaken()
    {
        var model = Outside("2000", (PlanKey(CarPlan), "800"), (LoanKey(CushionLoan), "1000"), (BucketKey(Cushion), "100"));
        var draft = model.ToDraft()!;
        var preview = PreviewOf(draft, 300m, (700m, AllocationCap.PlanDue), (null, null), (0m, AllocationCap.LimitRoom));
        var final = FinalAllocation.Build(draft, preview, Choice(model, draft, UnallocatedKey), model.RemainderId)!;

        var summary = AllocationSummary.From(final, new FinalCheck(FinalCheckOutcome.Confirm), null);

        summary.Rows.Select(row => (row.Target.Key, row.Amount, row.Kind)).ShouldBe(
        [
            (PlanKey(CarPlan), Pln(700m), SummaryRowKind.Line),
            (LoanKey(CushionLoan), Pln(1000m), SummaryRowKind.Line),
            (UnallocatedKey, Pln(300m), SummaryRowKind.Remainder),
            (BucketKey(Cushion), Pln(100m), SummaryRowKind.NotSent),
        ]);
        summary.AmountTaken.ShouldBe(Pln(2000m));
        summary.StaysInSource.ShouldBeNull();
        summary.Rows[3].Notes(L, English).ShouldBe(["Not sent"]);
        summary.Rows[0].Notes(L, English).ShouldBeEmpty();
    }

    [Fact]
    public void TheSummary_ExplainsAPrepayment_AndARaise_OnTheRemaindersLine()
    {
        var final = FinalWithRemainderTo(PlanKey(CarPlan));
        var raise = new AllocationRaise(Guid.CreateVersion7(), Pln(3000m));

        var prepaying = new FinalCheck(FinalCheckOutcome.Prepayment, new Dictionary<Guid, Money> { [final.RemainderLine!.Id] = Pln(700m) });
        var row = AllocationSummary.From(final, prepaying, raise).Rows[^1];

        row.Notes(L, English).ShouldBe(
        [
            MoneyFormatter.Format(Pln(700m), English) + " is due now; the rest prepays later months.",
            "Raises the bucket's limit to " + MoneyFormatter.Format(Pln(3000m), English) + ".",
        ]);
        AllocationSummary.From(final, new FinalCheck(FinalCheckOutcome.Confirm), null).Rows[^1].Notes(L, English).ShouldBeEmpty();
    }

    [Fact]
    public void TheSummary_ForARemainderLeftInTheSource_SaysWhatStays_AndTakesLess()
    {
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();
        model.AmountText = "1000";
        Fill(model, (PlanKey(CarPlan), "800"));
        var draft = model.ToDraft()!;
        var preview = PreviewOf(draft, 300m, (700m, AllocationCap.PlanDue));
        var final = FinalAllocation.Build(draft, preview, Choice(model, draft, AllocationRemainderChoice.LeaveKey), model.RemainderId)!;

        var summary = AllocationSummary.From(final, new FinalCheck(FinalCheckOutcome.Confirm), null);

        summary.StaysInSource.ShouldBe(Pln(300m));
        summary.AmountTaken.ShouldBe(Pln(700m));
        summary.Source!.Key.ShouldBe(Cushion.Id.ToString());
        summary.Rows.ShouldAllBe(row => row.Kind != SummaryRowKind.Remainder);
    }
}
