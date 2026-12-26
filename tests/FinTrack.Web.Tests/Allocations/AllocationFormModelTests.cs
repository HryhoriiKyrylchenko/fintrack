using System.Text.Json;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Allocations;
using FinTrack.Web.Formatting;
using FinTrack.Web.Entries;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>
/// The "Allocate a payment" form (plan 1b step 18): the sources and what each line may pay, every rule checked before the preview with the
/// server's own codes, the exact preview request, one ID per form and per line, and the start from the Repay form's link.
/// </summary>
public class AllocationFormModelTests
{
    [Fact]
    public void NewForm_HasOneEmptyLine_IsDatedToday_AndHasNoSourceYet()
    {
        var model = Model();

        model.OccurredOn.ShouldBe(Today);
        model.Today.ShouldBe(Today);
        model.SourceKey.ShouldBeNull();
        model.Lines.ShouldHaveSingleItem().TargetKey.ShouldBeNull();
        model.RemainderKey.ShouldBeNull();
        model.Currency.ShouldBe(Currency.Pln);
        model.Tags.ShouldBeEmpty();
    }

    [Fact]
    public void Sources_AreTheActiveUserBuckets_OfAnyKind_ThenUnallocatedWhereTheOverviewListsIt()
    {
        var model = Model();

        model.Sources.Select(source => source.Key).ShouldBe(
            [Cushion.Id.ToString(), Car.Id.ToString(), Trip.Id.ToString(), Stocks.Id.ToString(), UnallocatedKey]);
    }

    [Fact]
    public void Unallocated_IsNotASource_WhenTheOverviewDoesNotListIt()
    {
        var withoutMoney = Model(overview: OverviewBuckets(unallocated: 0m));
        var notThere = Model(overview: [Summary(Cushion, 9000m, 10000m)]);

        withoutMoney.Sources.ShouldNotContain(source => source.IsUnallocated);
        notThere.Sources.ShouldNotContain(source => source.IsUnallocated);
    }

    [Fact]
    public void TheCurrency_FollowsABucketSource_AndIsChosenForMoneyFromOutside()
    {
        var model = Model();
        model.Currency.ShouldBe(Currency.Pln);

        model.SourceKey = Trip.Id.ToString();
        model.Currency.ShouldBe(Currency.Eur);

        model.SourceKey = AllocationFormModel.OutsideKey;
        model.Currency.ShouldBe(Currency.Pln);
        model.OutsideCurrency = Currency.Usd;
        model.Currency.ShouldBe(Currency.Usd);
        model.IsOutside.ShouldBeTrue();
        model.Source.ShouldBeNull();
    }

    [Fact]
    public void Targets_AreInThePaymentsCurrency_PlansLendersLoansBucketsThenUnallocated()
    {
        var model = Model();
        model.SourceKey = AllocationFormModel.OutsideKey;

        model.AllTargets.Select(target => target.Key).ShouldBe(
        [
            PlanKey(CarPlan), PlanKey(CushionPlan),
            AllocationTarget.LenderKey(Cushion.Id), AllocationTarget.LenderKey(Car.Id),
            LoanKey(CushionLoan), LoanKey(CarLoan),
            BucketKey(Cushion), BucketKey(Car), BucketKey(Stocks),
            UnallocatedKey,
        ]);
    }

    [Fact]
    public void Targets_LeaveOutAPlanOfAnArchivedBucket_ClosedLoans_AndOtherCurrencies()
    {
        var model = Model();
        model.SourceKey = AllocationFormModel.OutsideKey;

        var keys = model.AllTargets.Select(target => target.Key).ToList();

        keys.ShouldNotContain(PlanKey(OldPlan));
        keys.ShouldNotContain(PlanKey(TripPlan));
        keys.ShouldNotContain(LoanKey(ClosedLoan));
        keys.ShouldNotContain(BucketKey(Old));
        keys.ShouldNotContain(BucketKey(Trip));

        model.OutsideCurrency = Currency.Eur;
        model.AllTargets.Select(target => target.Key).ShouldBe([PlanKey(TripPlan), BucketKey(Trip), "unallocated:EUR"]);
    }

    [Fact]
    public void Targets_LeaveOutTheSourceBucket_ItsPlans_AndTheLoansItLent()
    {
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();

        var keys = model.AllTargets.Select(target => target.Key).ToList();

        keys.ShouldNotContain(PlanKey(CushionPlan));
        keys.ShouldNotContain(LoanKey(CushionLoan));
        keys.ShouldNotContain(BucketKey(Cushion));
        keys.ShouldContain(PlanKey(CarPlan));
        keys.ShouldContain(LoanKey(CarLoan));
        keys.ShouldContain(BucketKey(Car));
        keys.ShouldContain(UnallocatedKey);
    }

    [Fact]
    public void Targets_LeaveOutUnallocatedWhenItIsTheSource()
    {
        var model = Model();
        model.SourceKey = UnallocatedKey;

        model.AllTargets.ShouldNotContain(target => target.Kind == AllocationTargetKind.Unallocated);
        model.AllTargets.ShouldContain(target => target.Kind == AllocationTargetKind.Plan);
        model.Currency.ShouldBe(Currency.Pln);
    }

    [Fact]
    public void ALine_IsNotOfferedWhatAnotherLineHas_ButKeepsItsOwnChoice()
    {
        var model = Outside("100", (PlanKey(CarPlan), "50"), (LoanKey(CushionLoan), "50"));

        var first = model.Lines[0];
        var second = model.Lines[1];

        model.OfferedFor(first).Select(target => target.Key).ShouldContain(PlanKey(CarPlan));
        model.OfferedFor(first).Select(target => target.Key).ShouldNotContain(LoanKey(CushionLoan));
        model.OfferedFor(second).Select(target => target.Key).ShouldNotContain(PlanKey(CarPlan));
        model.OfferedFor(second).Select(target => target.Key).ShouldContain(LoanKey(CushionLoan));
    }

    [Fact]
    public void APlanAndItsBucket_AreTwoTargets_SoBothCanBeLines()
    {
        var model = Outside("100", (PlanKey(CarPlan), "50"), (BucketKey(Car), "50"));

        model.ToDraft().ShouldNotBeNull();
        model.OfferedFor(model.Lines[1]).Select(target => target.Key).ShouldContain(BucketKey(Car));
    }

    [Fact]
    public void ChangingTheSource_ClearsTheTargetsThatAreNoLongerOffered_AndKeepsTheOthers()
    {
        var model = Outside("100", (BucketKey(Cushion), "20"), (BucketKey(Car), "30"));
        model.RemainderKey = UnallocatedKey;

        model.SourceKey = Cushion.Id.ToString();

        model.Lines[0].TargetKey.ShouldBeNull();
        model.Lines[1].TargetKey.ShouldBe(BucketKey(Car));
        model.Lines[0].AmountText.ShouldBe("20");
        model.RemainderKey.ShouldBeNull();
    }

    [Fact]
    public void ChangingTheCurrency_ClearsEveryTarget_OfTheOldCurrency()
    {
        var model = Outside("100", (PlanKey(CarPlan), "20"), (UnallocatedKey, "30"));

        model.OutsideCurrency = Currency.Eur;

        model.Lines.ShouldAllBe(line => line.TargetKey == null);
    }

    [Fact]
    public void PlansAndLoansReadAgain_ClearALineWhosePlanIsGone()
    {
        var model = Outside("100", (PlanKey(CarPlan), "20"), (LoanKey(CarLoan), "30"));

        model.ReplacePlansAndLoans([CushionPlan], [CarLoan with { Status = LoanStatus.Closed }]);

        model.Lines.ShouldAllBe(line => line.TargetKey == null);
        model.AllTargets.Select(target => target.Key).ShouldNotContain(PlanKey(CarPlan));
    }

    [Fact]
    public void PlansAndLoansReadAgain_KeepARemainderChoiceThatIsStillOffered_OrLeaveIt_AndDropOneThatIsGone()
    {
        var model = Outside("100", (UnallocatedKey, "10"));

        model.RemainderKey = PlanKey(CarPlan);
        model.ReplacePlansAndLoans(AllPlans, AllLoans);
        model.RemainderKey.ShouldBe(PlanKey(CarPlan));

        model.RemainderKey = AllocationRemainderChoice.LeaveKey;
        model.ReplacePlansAndLoans(AllPlans, AllLoans);
        model.RemainderKey.ShouldBe(AllocationRemainderChoice.LeaveKey);

        model.RemainderKey = LoanKey(CarLoan);
        model.ReplacePlansAndLoans(AllPlans, [CushionLoan]);
        model.RemainderKey.ShouldBeNull();
    }

    [Fact]
    public void ASourceOrCurrencyChange_AlwaysClearsTheRemainderChoice()
    {
        var model = Outside("100", (UnallocatedKey, "10"));
        model.RemainderKey = BucketKey(Car);
        model.OutsideCurrency = Currency.Pln;
        model.RemainderKey.ShouldBeNull();

        model.RemainderKey = BucketKey(Car);
        model.SourceKey = Cushion.Id.ToString();
        model.RemainderKey.ShouldBeNull();
    }

    [Fact]
    public void ALineIsAddedWithItsOwnVersion7Id_UpToTheMostTheApiAllows_AndRemovedByItself()
    {
        var model = Model();
        while (model.CanAddLine)
        {
            model.AddLine().ShouldBeTrue();
        }

        model.Lines.Count.ShouldBe(PreviewAllocation.MaxLines);
        model.CanAddLine.ShouldBeFalse();
        model.AddLine().ShouldBeFalse();
        model.Lines.Select(line => line.Id).Distinct().Count().ShouldBe(PreviewAllocation.MaxLines);
        model.Lines.ShouldAllBe(line => line.Id.Version == 7);

        var removed = model.Lines[3];
        model.RemoveLine(removed);

        model.Lines.ShouldNotContain(removed);
        model.CanAddLine.ShouldBeTrue();
    }

    [Fact]
    public void AValidForm_BecomesADraft_WithTheTargetsAndAmountsInTheCurrency()
    {
        var model = Outside("1 000,50", (PlanKey(CarPlan), "800"), (LoanKey(CushionLoan), "1 000"));
        model.Note = "Bonus";
        model.AddTag("work").ShouldBeNull();

        var draft = model.ToDraft()!;

        draft.GroupId.ShouldBe(model.GroupId);
        draft.Amount.ShouldBe(Pln(1000.50m));
        draft.Source.ShouldBeNull();
        draft.OccurredOn.ShouldBe(Today);
        draft.Note.ShouldBe("Bonus");
        draft.Tags.ShouldBe(["work"]);
        draft.Lines.Select(line => (line.Target.Key, line.Amount, line.Id)).ShouldBe(
        [
            (PlanKey(CarPlan), Pln(800m), model.Lines[0].Id),
            (LoanKey(CushionLoan), Pln(1000m), model.Lines[1].Id),
        ]);
    }

    [Fact]
    public void ASourceIsRequired_ForMoneyFromOutsideToo()
    {
        var model = Model();
        model.AmountText = "10";
        Fill(model, (UnallocatedKey, "10"));

        model.Validate().Keys.ShouldBe([AllocationField.Source]);
        model.Validate()[AllocationField.Source].Code.ShouldBe("input.target_required");
        model.ToDraft().ShouldBeNull();
    }

    [Theory]
    [InlineData(null, "input.amount_required")]
    [InlineData("", "input.amount_required")]
    [InlineData("abc", "input.amount_invalid")]
    [InlineData("1,005", "money.too_many_decimals")]
    [InlineData("0", "money.amount_not_positive")]
    [InlineData("-5", "money.amount_not_positive")]
    public void ThePaymentsAmount_IsReadStrictly_WithTheServersCodes(string? text, string code)
    {
        var model = Outside("1", (UnallocatedKey, "1"));
        model.AmountText = text;

        model.Validate()[AllocationField.Amount].Code.ShouldBe(code);
        model.ToDraft().ShouldBeNull();
    }

    [Fact]
    public void ADateAfterToday_IsRefused_WithTheServersCode_AndTodayAndEarlierAreNot()
    {
        var model = Outside("10", (UnallocatedKey, "10"));

        model.OccurredOn = Today.AddDays(1);
        model.Validate()[AllocationField.Date].Code.ShouldBe("entry.date_in_future");

        model.OccurredOn = Today;
        model.Validate().ShouldBeEmpty();
        model.OccurredOn = Today.AddYears(-1);
        model.Validate().ShouldBeEmpty();
    }

    [Fact]
    public void WithoutALine_TheFormAsksForOne()
    {
        var model = Outside("10", (UnallocatedKey, "10"));
        model.RemoveLine(model.Lines[0]);

        model.Validate().Keys.ShouldBe([AllocationField.Lines]);
        model.Validate()[AllocationField.Lines].Code.ShouldBe("input.lines_required");
    }

    [Fact]
    public void EveryLine_NeedsATarget_AndAnAmountAboveZero_EachWithItsOwnMessage()
    {
        var model = Outside("100", (UnallocatedKey, "0"), (PlanKey(CarPlan), "x"));
        model.AddLine();
        model.Lines[2].AmountText = "5";

        var errors = model.Validate();

        errors.Keys.Order().ShouldBe(
            new[] { AllocationField.LineAmount(0), AllocationField.LineAmount(1), AllocationField.LineTarget(2) }.Order());
        errors[AllocationField.LineAmount(0)].Code.ShouldBe("money.amount_not_positive");
        errors[AllocationField.LineAmount(1)].Code.ShouldBe("input.amount_invalid");
        errors[AllocationField.LineTarget(2)].Code.ShouldBe("input.target_required");
    }

    [Fact]
    public void ATargetNotOfferedAnyMore_IsRefusedAsNoTarget()
    {
        var model = Outside("100", (UnallocatedKey, "10"));
        model.Lines[0].TargetKey = "plan:" + Guid.CreateVersion7();

        model.Validate()[AllocationField.LineTarget(0)].Code.ShouldBe("input.target_required");
    }

    [Fact]
    public void ATargetNamedTwice_IsRefusedAsTheServerWould_ASafetyNet()
    {
        var model = Outside("100", (UnallocatedKey, "10"), (UnallocatedKey, "20"));

        model.Validate().ShouldContainKey(AllocationField.LineTarget(1));
        model.Validate()[AllocationField.LineTarget(1)].Code.ShouldBe("allocation.duplicate_line");
        model.Validate().ShouldNotContainKey(AllocationField.LineTarget(0));
        model.ToDraft().ShouldBeNull();
    }

    [Fact]
    public void LinesThatDoNotAddUpToThePayment_AreNotRefused_TheApiCapsAnExcess()
    {
        var model = Outside("100", (PlanKey(CarPlan), "800"), (LoanKey(CushionLoan), "900"));

        model.Validate().ShouldBeEmpty();
        model.ToDraft().ShouldNotBeNull();
    }

    [Fact]
    public void TheNote_AndTags_FollowTheSameRulesAsAddEntry()
    {
        var model = Outside("10", (UnallocatedKey, "10"));
        model.Note = " padded";
        model.Validate()[AllocationField.Note].Code.ShouldBe("input.note_invalid");
        model.Note = new string('x', 501);
        model.Validate()[AllocationField.Note].Code.ShouldBe("input.note_invalid");
        model.Note = new string('x', 500);
        model.Validate().ShouldBeEmpty();

        model.AddTag(" ").ShouldNotBeNull().Code.ShouldBe("input.tag_invalid");
        model.AddTag("a").ShouldBeNull();
        model.AddTag("A").ShouldNotBeNull().Code.ShouldBe("input.tag_duplicate");
        model.RemoveTag("a");
        model.Tags.ShouldBeEmpty();
        for (var tag = 0; tag < EntryFormModel.MaxTags; tag++)
        {
            model.AddTag($"tag{tag}").ShouldBeNull();
        }

        model.AddTag("one more").ShouldNotBeNull().Code.ShouldBe("input.tags_too_many");
    }

    [Fact]
    public void ThePreviewRequest_ForMoneyFromOutside_IsExactlyTheApisBody()
    {
        var model = Outside("1000", (PlanKey(CarPlan), "800"), (LoanKey(CushionLoan), "1000"), (BucketKey(Car), "5"), (UnallocatedKey, "1"));

        var json = JsonSerializer.Serialize(model.ToDraft()!.ToPreviewRequest(), FinTrackJson.Options);

        json.ShouldBe(
            "{\"amount\":{\"amount\":\"1000.00\",\"currency\":\"PLN\"},\"lines\":["
            + "{\"amount\":{\"amount\":\"800.00\",\"currency\":\"PLN\"},\"planId\":\"" + CarPlan.Id + "\",\"loanId\":null,\"bucketId\":null,\"unallocated\":null,\"loansOfBucketId\":null},"
            + "{\"amount\":{\"amount\":\"1000.00\",\"currency\":\"PLN\"},\"planId\":null,\"loanId\":\"" + CushionLoan.Id + "\",\"bucketId\":null,\"unallocated\":null,\"loansOfBucketId\":null},"
            + "{\"amount\":{\"amount\":\"5.00\",\"currency\":\"PLN\"},\"planId\":null,\"loanId\":null,\"bucketId\":\"" + Car.Id + "\",\"unallocated\":null,\"loansOfBucketId\":null},"
            + "{\"amount\":{\"amount\":\"1.00\",\"currency\":\"PLN\"},\"planId\":null,\"loanId\":null,\"bucketId\":null,\"unallocated\":\"PLN\",\"loansOfBucketId\":null}],"
            + "\"fromBucketId\":null,\"fromUnallocated\":null,\"mode\":\"Manual\"}");
    }

    [Fact]
    public void ThePreviewRequest_NamesABucketSource_OrTheCurrencyOfAnUnallocatedSource()
    {
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();
        model.AmountText = "50";
        Fill(model, (BucketKey(Car), "50"));
        var fromBucket = model.ToDraft()!.ToPreviewRequest();

        fromBucket.FromBucketId.ShouldBe(Cushion.Id);
        fromBucket.FromUnallocated.ShouldBeNull();

        model.SourceKey = UnallocatedKey;
        Fill(model, (BucketKey(Car), "50"));
        var fromUnallocated = model.ToDraft()!.ToPreviewRequest();

        fromUnallocated.FromBucketId.ShouldBeNull();
        fromUnallocated.FromUnallocated.ShouldBe(Currency.Pln);
    }

    [Fact]
    public void TheIds_AreVersion7_AndStayTheSameForEveryDraft()
    {
        var model = Outside("10", (UnallocatedKey, "10"));
        var lineId = model.Lines[0].Id;

        var first = model.ToDraft()!;
        model.Lines[0].AmountText = "9";
        model.AmountText = "11";
        var second = model.ToDraft()!;

        new[] { model.GroupId, model.RemainderId, model.RaiseId, lineId }.ShouldAllBe(id => id.Version == 7);
        new[] { model.GroupId, model.RemainderId, model.RaiseId, lineId }.Distinct().Count().ShouldBe(4);
        first.GroupId.ShouldBe(second.GroupId);
        first.Lines[0].Id.ShouldBe(second.Lines[0].Id);
        model.Lines[0].Id.ShouldBe(lineId);
    }

    [Fact]
    public void StartAnother_RenewsEveryId_ClearsWhatWasTyped_AndKeepsTheSourceAndTheDate()
    {
        var model = Outside("10", (UnallocatedKey, "10"));
        model.OccurredOn = Today.AddDays(-2);
        model.Note = "x";
        model.AddTag("t");
        model.RemainderKey = "leave";
        var before = (model.GroupId, model.RemainderId, model.RaiseId, Line: model.Lines[0].Id);

        model.StartAnother();

        model.GroupId.ShouldNotBe(before.GroupId);
        model.RemainderId.ShouldNotBe(before.RemainderId);
        model.RaiseId.ShouldNotBe(before.RaiseId);
        model.Lines.ShouldHaveSingleItem().Id.ShouldNotBe(before.Line);
        model.Lines[0].TargetKey.ShouldBeNull();
        model.AmountText.ShouldBeNull();
        model.Note.ShouldBeNull();
        model.Tags.ShouldBeEmpty();
        model.RemainderKey.ShouldBeNull();
        model.SourceKey.ShouldBe(AllocationFormModel.OutsideKey);
        model.OccurredOn.ShouldBe(Today.AddDays(-2));
    }

    [Fact]
    public void TheRepayLink_StartsTheFormWithTheSource_TheAmount_TheLoanAsTheFirstLine_AndTheDate()
    {
        var model = Model();

        model.Preselect(Cushion.Id.ToString(), "1500.50", CarLoan.Id.ToString(), "2026-11-20");

        model.SourceKey.ShouldBe(Cushion.Id.ToString());
        model.AmountText.ShouldBe("1500,50");
        model.Lines[0].TargetKey.ShouldBe(LoanKey(CarLoan));
        model.Lines[0].AmountText.ShouldBe("1500,50");
        model.OccurredOn.ShouldBe(new DateOnly(2026, 11, 20));
    }

    [Fact]
    public void TheRepayLink_FromOutside_TakesTheLoansCurrency()
    {
        var eurLender = Trip;
        var eurLoan = Loan(eurLender, null, 300m, 0m, LoanStatus.Open);
        var model = Model(loans: [eurLoan]);

        model.Preselect("outside", "300.00", eurLoan.Id.ToString(), null);

        model.IsOutside.ShouldBeTrue();
        model.Currency.ShouldBe(Currency.Eur);
        model.Lines[0].TargetKey.ShouldBe(LoanKey(eurLoan));
        model.AmountText.ShouldBe("300,00");
    }

    [Fact]
    public void TheRepayLink_IgnoresWhatIsNotOffered()
    {
        var model = Model();

        model.Preselect("unknown-bucket", "0", Guid.CreateVersion7().ToString(), "2099-01-01");

        model.SourceKey.ShouldBeNull();
        model.AmountText.ShouldBeNull();
        model.Lines[0].TargetKey.ShouldBeNull();
        model.OccurredOn.ShouldBe(Today);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1,5")]
    [InlineData("10.005")]
    [InlineData("")]
    public void TheRepayLink_IgnoresAnAmountThatIsNotAValidPositiveInvariantDecimal(string amount)
    {
        var model = Model();

        model.Preselect("outside", amount, CarLoan.Id.ToString(), null);

        model.AmountText.ShouldBeNull();
        model.Lines[0].TargetKey.ShouldBe(LoanKey(CarLoan));
        model.Lines[0].AmountText.ShouldBeNull();
    }

    [Fact]
    public void TheRepayLink_DoesNotOfferALoanTheSourceLent()
    {
        var model = Model();

        model.Preselect(Cushion.Id.ToString(), "100", CushionLoan.Id.ToString(), null);

        model.SourceKey.ShouldBe(Cushion.Id.ToString());
        model.AmountText.ShouldBe("100,00");
        model.Lines[0].TargetKey.ShouldBeNull();
    }

    [Fact]
    public void TheRepayLink_IgnoresAClosedLoan_AndADateAfterToday()
    {
        var model = Model();

        model.Preselect("outside", "10", ClosedLoan.Id.ToString(), Today.AddDays(1).ToString("yyyy-MM-dd"));

        model.Lines[0].TargetKey.ShouldBeNull();
        model.OccurredOn.ShouldBe(Today);
    }

    [Fact]
    public void WhenTheOverviewIsReadAgain_UnallocatedFollowsIt_AndAGoneSourceIsDropped()
    {
        var model = Model();
        model.SourceKey = UnallocatedKey;
        model.AmountText = "10";
        Fill(model, (BucketKey(Car), "10"));

        model.ReplaceOverview(OverviewBuckets(unallocated: 0m));

        model.Sources.ShouldNotContain(source => source.IsUnallocated);
        model.SourceKey.ShouldBeNull();
        model.Lines[0].TargetKey.ShouldBe(BucketKey(Car));
        model.AmountText.ShouldBe("10");

        model.ReplaceOverview(OverviewBuckets(unallocated: 50m));
        model.Sources.ShouldContain(source => source.Key == UnallocatedKey);
    }

    [Fact]
    public void WhenTheOverviewIsReadAgain_AChosenBucketOrOutsideSourceStays()
    {
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();
        model.ReplaceOverview(OverviewBuckets(unallocated: 0m));
        model.SourceKey.ShouldBe(Cushion.Id.ToString());

        model.SourceKey = AllocationFormModel.OutsideKey;
        model.ReplaceOverview([]);
        model.SourceKey.ShouldBe(AllocationFormModel.OutsideKey);
    }

    [Fact]
    public void TheRemainderChoices_AreOnlyTargetsNotAmongTheLines_WithUnallocatedFirstAndLeaveLast()
    {
        var model = Model();
        model.SourceKey = Cushion.Id.ToString();
        model.AmountText = "100";
        Fill(model, (PlanKey(CarPlan), "10"), (LoanKey(CarLoan), "10"));
        var draft = model.ToDraft()!;

        var choices = model.RemainderChoices(draft);

        choices.Select(choice => choice.Key).ShouldBe([UnallocatedKey, BucketKey(Car), BucketKey(Stocks), "leave"]);
        choices[^1].IsLeave.ShouldBeTrue();
        choices[^1].Source!.Key.ShouldBe(Cushion.Id.ToString());
    }

    [Fact]
    public void TheRemainderChoices_FromOutside_HaveNoLeaveChoice_AndOfferLoansAndPlansLast()
    {
        var model = Outside("100", (UnallocatedKey, "10"));

        var choices = model.RemainderChoices(model.ToDraft()!);

        choices.ShouldNotContain(choice => choice.IsLeave);
        choices.Select(choice => choice.Key).ShouldBe(
            [BucketKey(Cushion), BucketKey(Car), BucketKey(Stocks), LoanKey(CushionLoan), LoanKey(CarLoan), PlanKey(CarPlan), PlanKey(CushionPlan)]);
    }

    [Fact]
    public void ARemainderChoice_IsKept_WhileItIsStillOffered_AndForgotten_Otherwise()
    {
        var model = Outside("100", (PlanKey(CarPlan), "10"));
        var draft = model.ToDraft()!;
        model.RemainderKey = UnallocatedKey;

        model.KeepRemainderIfOffered(draft);
        model.RemainderKey.ShouldBe(UnallocatedKey);
        model.ChosenRemainder(draft)!.Target!.Key.ShouldBe(UnallocatedKey);

        model.RemainderKey = PlanKey(CarPlan);
        model.ChosenRemainder(draft).ShouldBeNull();
        model.KeepRemainderIfOffered(draft);
        model.RemainderKey.ShouldBeNull();
    }

    [Fact]
    public void MoneyFromOutside_MayBeInAnyListedCurrency()
    {
        var model = Model();
        model.SourceKey = AllocationFormModel.OutsideKey;

        model.OutsideCurrencies.ShouldBe(CurrencyChoices.All);
        model.OutsideCurrency = Currency.Sek;

        model.AllTargets.Select(target => target.Key).ShouldBe([AllocationTarget.ForUnallocated(Currency.Sek).Key]);
    }

    [Fact]
    public void ALinkToALoanInACurrencyWithoutDecimals_ChoosesThatCurrency_AndAWholeAmount()
    {
        var lender = Plans.PlanTestSupport.Bucket("Japan", Currency.Jpy);
        var yenLoan = Loan(lender, null, 300m, 0m, LoanStatus.Open);
        var model = Model(loans: [yenLoan]);

        model.Preselect("outside", "300", yenLoan.Id.ToString(), null);

        model.Currency.ShouldBe(Currency.Jpy);
        model.Lines[0].TargetKey.ShouldBe(LoanKey(yenLoan));
        model.AmountText.ShouldBe("300");
    }
}
