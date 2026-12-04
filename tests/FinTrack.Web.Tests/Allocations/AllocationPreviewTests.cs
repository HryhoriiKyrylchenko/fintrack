using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Allocations;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>
/// The preview as the owner reads it (plan 1b step 18): every figure the Api's, a reason with an icon for every cap, "Not sent" for a line
/// proposed at zero, and the targets named alike everywhere.
/// </summary>
public class AllocationPreviewTests
{
    private static AllocationDraft Draft() =>
        Outside("2000", (PlanKey(CarPlan), "800"), (LoanKey(CushionLoan), "1000"), (UnallocatedKey, "400")).ToDraft()!;

    [Fact]
    public void ThePreview_HasOneRowPerLine_InTheOrderAsked_WithTheApisFigures()
    {
        var draft = Draft();
        var preview = PreviewOf(draft, 0m, (700m, AllocationCap.PlanDue), (null, null), (300m, AllocationCap.PaymentUsedUp));

        preview.Amount.ShouldBe(Pln(2000m));
        preview.Rows.Select(row => (row.Target.Key, row.Requested, row.Proposed, row.CappedBy)).ShouldBe(
        [
            (PlanKey(CarPlan), Pln(800m), Pln(700m), (AllocationCap?)AllocationCap.PlanDue),
            (LoanKey(CushionLoan), Pln(1000m), Pln(1000m), null),
            (UnallocatedKey, Pln(400m), Pln(300m), (AllocationCap?)AllocationCap.PaymentUsedUp),
        ]);
        preview.Rows.Select(row => row.LineId).ShouldBe(draft.Lines.Select(line => line.Id));
        preview.Rows.Select(row => row.IsCapped).ShouldBe([true, false, true]);
    }

    [Fact]
    public void ALineProposedAtZero_IsMarkedNotSent()
    {
        var draft = Draft();
        var preview = PreviewOf(draft, 300m, (700m, AllocationCap.PlanDue), (1000m, null), (0m, AllocationCap.PaymentUsedUp));

        preview.Rows.Select(row => row.IsNotSent).ShouldBe([false, false, true]);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(300, true)]
    public void TheRemainder_NeedsAChoice_OnlyAboveZero(int remainder, bool expected)
    {
        var draft = Draft();

        var preview = PreviewOf(draft, remainder, (null, null), (null, null), (null, null));

        preview.HasRemainder.ShouldBe(expected);
        preview.Remainder.ShouldBe(Pln(remainder));
    }

    [Fact]
    public void AnAnswerWithAnotherNumberOfLines_OrAnotherTarget_IsNotAPreviewOfTheDraft()
    {
        var draft = Draft();
        var lines = draft.Lines.Select(line => Line(line)).ToArray();

        AllocationPreview.From(draft, Answer(Pln(2000m), Pln(0m), lines[..2])).ShouldBeNull();
        AllocationPreview.From(draft, Answer(Pln(2000m), Pln(0m), [lines[1], lines[0], lines[2]])).ShouldBeNull();
        AllocationPreview.From(draft, Answer(Pln(2000m), Pln(0m), lines)).ShouldNotBeNull();
    }

    [Fact]
    public void EveryCap_HasItsOwnTextAndIcon()
    {
        var caps = Enum.GetValues<AllocationCap>();

        caps.Select(AllocationCapLabels.Key).Distinct().Count().ShouldBe(caps.Length);
        caps.Select(AllocationCapLabels.Icon).Distinct().Count().ShouldBe(caps.Length);
        caps.ShouldAllBe(cap => !L[AllocationCapLabels.Key(cap)].ResourceNotFound);
    }

    [Theory]
    [InlineData(AllocationCap.PlanDue, "Capped at what the plan asks now")]
    [InlineData(AllocationCap.LoanOutstanding, "Capped at what the loan still owes")]
    [InlineData(AllocationCap.LimitRoom, "Capped by the bucket's limit")]
    [InlineData(AllocationCap.PaymentUsedUp, "Nothing left of the payment")]
    public void TheReasons_AreInPlainWords(AllocationCap cap, string text) =>
        L[AllocationCapLabels.Key(cap)].Value.ShouldBe(text);

    [Fact]
    public void AnUnknownCap_IsABug()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => AllocationCapLabels.Key((AllocationCap)99));
        Should.Throw<ArgumentOutOfRangeException>(() => AllocationCapLabels.Icon((AllocationCap)99));
    }

    [Fact]
    public void Targets_AreNamedByKind_AndUnallocatedWithItsCurrency()
    {
        var model = Outside("10", (UnallocatedKey, "1"));
        model.OutsideCurrency = Currency.Pln;
        var byKey = model.AllTargets.ToDictionary(target => target.Key);

        byKey[PlanKey(CarPlan)].Describe(L, English).ShouldStartWith("Plan: Car: ");
        byKey[LoanKey(CushionLoan)].Describe(L, English).ShouldStartWith("Loan: Cushion \u2192 Car: ");
        byKey[BucketKey(Car)].Describe(L, English).ShouldBe("One-time: Car (PLN)");
        byKey[UnallocatedKey].Describe(L, English).ShouldBe("Unallocated (PLN)");
    }

    [Fact]
    public void ATargetKnowsTheBucketWhoseLimitItWouldChange_OnlyForPlansAndBuckets()
    {
        var model = Outside("10", (UnallocatedKey, "1"));
        var byKey = model.AllTargets.ToDictionary(target => target.Key);

        byKey[PlanKey(CarPlan)].ReceivingBucketId.ShouldBe(Car.Id);
        byKey[BucketKey(Cushion)].ReceivingBucketId.ShouldBe(Cushion.Id);
        byKey[LoanKey(CushionLoan)].ReceivingBucketId.ShouldBeNull();
        byKey[UnallocatedKey].ReceivingBucketId.ShouldBeNull();
    }
}
