using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Application.Tests.Allocations;

/// <summary>
/// The shape checks of <c>PreviewAllocation</c> and <c>AllocatePayment</c> (plan 1b B16): 1 to 50 lines, exactly one target each, at
/// most one source, a group and IDs all different, a raise only on a plan or bucket line and at most one per bucket line's bucket,
/// note and tags. The sum and duplicate targets are rules of the write path, not shape.
/// </summary>
public class AllocationValidatorTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly Guid Car = Guid.CreateVersion7();

    [Fact]
    public void APreview_WithOneTargetPerLine_IsValid_AndALineWithNoneOrTwo_IsNot()
    {
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), BucketId: Car), new(Pln(5m), Unallocated: Currency.Pln)])).ShouldBeEmpty();
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m))])).ShouldBe([("Lines[0]", PreviewAllocationValidator.ExactlyOneTarget)]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), PlanId: Car, LoanId: Car)])).ShouldBe([("Lines[0]", PreviewAllocationValidator.ExactlyOneTarget)]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), BucketId: Guid.Empty)])).ShouldBe([("Lines[0].BucketId", "NotEqualValidator")]);
    }

    [Fact]
    public void APreview_HasOneTo50Lines_AtMostOneSource_AndItsAmounts()
    {
        PreviewFailures(new PreviewAllocation(Pln(10m), [])).ShouldBe([("Lines", "NotEmptyValidator")]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [.. Enumerable.Range(0, 50).Select(_ => new PreviewAllocationLine(Pln(1m), BucketId: Car))])).ShouldBeEmpty();
        PreviewFailures(new PreviewAllocation(Pln(10m), [.. Enumerable.Range(0, 51).Select(_ => new PreviewAllocationLine(Pln(1m), BucketId: Car))]))
            .ShouldBe([("Lines", PreviewAllocationValidator.TooManyLines)]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), BucketId: Car)], Car, Currency.Pln)).ShouldBe([("FromBucketId", EntryRules.AtMostOneTarget)]);
        PreviewFailures(new PreviewAllocation(null!, [null!])).ShouldBe([("Amount", "NotNullValidator"), ("Lines[0]", "NotNullValidator")]);
        PreviewFailures(new PreviewAllocation(Pln(1m), [new(null!, BucketId: Car)])).ShouldBe([("Lines[0].Amount", "NotNullValidator")]);
    }

    [Fact]
    public void AnAllocation_WithAGroupAndDistinctIds_IsValid()
    {
        Failures(Allocate([Line(bucket: Car, raise: new RaiseLimit(Guid.CreateVersion7(), Pln(1m))), Line(unallocated: Currency.Pln)])).ShouldBeEmpty();
        Failures(Allocate([Line(bucket: Car)]) with { GroupId = Guid.Empty }).ShouldBe([("GroupId", "NotEmptyValidator")]);
    }

    [Fact]
    public void EveryIdOfAnAllocation_TheGroupTheLinesAndTheRaises_IsDifferent()
    {
        var line = Line(bucket: Car);
        var allocation = Allocate([line]);

        Failures(allocation with { GroupId = line.Id }).ShouldBe([("Lines", RaiseLimit.DistinctIds)]);
        Failures(Allocate([line, line with { BucketId = Guid.CreateVersion7() }])).ShouldBe([("Lines", RaiseLimit.DistinctIds)]);
        Failures(Allocate([line with { RaiseLimit = new RaiseLimit(line.Id, Pln(1m)) }])).ShouldBe([("Lines", RaiseLimit.DistinctIds)]);
    }

    [Fact]
    public void ARaise_IsOnlyOnAPlanOrBucketLine_WithAnIdAndALimit_AndOnePerBucket()
    {
        var raise = new RaiseLimit(Guid.CreateVersion7(), Pln(1m));

        Failures(Allocate([Line(plan: Car, raise: raise)])).ShouldBeEmpty();
        Failures(Allocate([Line(loan: Car, raise: raise)])).ShouldBe([("Lines[0].RaiseLimit", AllocatePaymentValidator.RaiseOnPlanOrBucket)]);
        Failures(Allocate([Line(unallocated: Currency.Pln, raise: raise)])).ShouldBe([("Lines[0].RaiseLimit", AllocatePaymentValidator.RaiseOnPlanOrBucket)]);
        Failures(Allocate([Line(bucket: Car, raise: raise with { Id = Guid.Empty })])).ShouldBe([("Lines[0].RaiseLimit.Id", "NotEmptyValidator")]);
        Failures(Allocate([Line(bucket: Car, raise: raise with { Limit = null! })])).ShouldBe([("Lines[0].RaiseLimit.Limit", "NotNullValidator")]);
        Failures(Allocate([Line(bucket: Car, raise: raise), Line(bucket: Car, raise: new RaiseLimit(Guid.CreateVersion7(), Pln(2m)))]))
            .ShouldBe([("Lines[1].RaiseLimit", AllocatePaymentValidator.OneRaisePerBucket)]);
        Failures(Allocate([Line(bucket: Car, raise: raise), Line(bucket: Car)])).ShouldBeEmpty();
    }

    [Fact]
    public void AnAllocation_HasTheLineSourceNoteAndTagRules()
    {
        Failures(Allocate([])).ShouldBe([("Lines", "NotEmptyValidator")]);
        Failures(Allocate([.. Enumerable.Range(0, 51).Select(_ => Line(bucket: Car))])).ShouldBe([("Lines", PreviewAllocationValidator.TooManyLines)]);
        Failures(Allocate([Line()])).ShouldBe([("Lines[0]", PreviewAllocationValidator.ExactlyOneTarget)]);
        Failures(Allocate([Line(bucket: Car) with { Id = Guid.Empty }])).ShouldContain(("Lines[0].Id", "NotEmptyValidator"));
        Failures(Allocate([Line(bucket: Car)]) with { FromBucketId = Car, FromUnallocated = Currency.Pln }).ShouldBe([("FromBucketId", EntryRules.AtMostOneTarget)]);
        Failures(Allocate([Line(bucket: Car)]) with { Note = " Salary" }).ShouldBe([("Note", "NoSurroundingWhiteSpace")]);
        Failures(Allocate([Line(bucket: Car)]) with { Tags = ["a", "A"] }).ShouldBe([("Tags", EntryRules.DistinctTags)]);
        Failures(Allocate([null!])).ShouldBe([("Lines[0]", "NotNullValidator")]);
    }

    [Fact]
    public void ASingleSource_BucketOrUnallocated_IsValid_ForAnAllocationAndAPreview()
    {
        Failures(Allocate([Line(bucket: Car)]) with { FromBucketId = Car }).ShouldBeEmpty();
        Failures(Allocate([Line(bucket: Car)]) with { FromUnallocated = Currency.Pln }).ShouldBeEmpty();
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(10m), BucketId: Car)], Car, null)).ShouldBeEmpty();
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(10m), BucketId: Car)], null, Currency.Pln)).ShouldBeEmpty();
    }

    [Fact]
    public void AnAllocation_MayHaveFiftyLines()
    {
        Failures(Allocate([.. Enumerable.Range(0, 50).Select(_ => Line(bucket: Car))])).ShouldBeEmpty();
    }

    [Fact]
    public void AMissingLine_AmongOthers_IsReportedAsMissing_NotAsACrash() =>
        Failures(Allocate([null!, Line(bucket: Car)])).ShouldBe([("Lines[0]", "NotNullValidator")]);

    [Fact]
    public void ALineWithoutAnAmount_OrWithAnEmptyTargetId_IsInvalid()
    {
        Failures(Allocate([Line(bucket: Car) with { Amount = null! }])).ShouldBe([("Lines[0].Amount", "NotNullValidator")]);
        Failures(Allocate([Line(plan: Guid.Empty)])).ShouldBe([("Lines[0].PlanId", "NotEqualValidator")]);
        Failures(Allocate([Line(loan: Guid.Empty)])).ShouldBe([("Lines[0].LoanId", "NotEqualValidator")]);
        Failures(Allocate([Line(bucket: Guid.Empty)])).ShouldBe([("Lines[0].BucketId", "NotEqualValidator")]);
    }

    [Fact]
    public void APreviewLine_WithAnEmptyPlanOrLoanId_IsInvalid()
    {
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), PlanId: Guid.Empty)])).ShouldBe([("Lines[0].PlanId", "NotEqualValidator")]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), LoanId: Guid.Empty)])).ShouldBe([("Lines[0].LoanId", "NotEqualValidator")]);
    }

    [Fact]
    public void ALoansOfBucketLine_IsAFifthTarget_AloneItIsValid_WithAnotherTargetOrAnEmptyIDItIsNot()
    {
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), LoansOfBucketId: Car)])).ShouldBeEmpty();
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), LoansOfBucketId: Car), new(Pln(5m), LoanId: Car)])).ShouldBeEmpty();
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), LoansOfBucketId: Car, BucketId: Car)])).ShouldBe([("Lines[0]", PreviewAllocationValidator.ExactlyOneTarget)]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), LoansOfBucketId: Car, Unallocated: Currency.Pln)])).ShouldBe([("Lines[0]", PreviewAllocationValidator.ExactlyOneTarget)]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), LoansOfBucketId: Guid.Empty)])).ShouldBe([("Lines[0].LoansOfBucketId", "NotEqualValidator")]);
    }

    [Fact]
    public void TwoRaises_ForDifferentBuckets_OrAfterALineWithoutARaise_AreValid()
    {
        var other = Guid.CreateVersion7();
        static RaiseLimit NewRaise() => new(Guid.CreateVersion7(), Pln(1m));

        Failures(Allocate([Line(bucket: Car, raise: NewRaise()), Line(bucket: other, raise: NewRaise())])).ShouldBeEmpty();
        Failures(Allocate([Line(bucket: Car), Line(bucket: Car, raise: NewRaise())])).ShouldBeEmpty();
    }

    [Fact]
    public void AnAutomaticPreview_MayHaveNoLines_ButTheOtherRulesHold_AndAManualOneNeedsALine()
    {
        PreviewFailures(new PreviewAllocation(Pln(10m), [], Mode: AllocationMode.Automatic)).ShouldBeEmpty();
        PreviewFailures(new PreviewAllocation(Pln(10m), [])).ShouldBe([("Lines", "NotEmptyValidator")]);
        PreviewFailures(new PreviewAllocation(Pln(10m), null!)).ShouldBe([("Lines", "NotEmptyValidator")]);
        PreviewFailures(new PreviewAllocation(Pln(10m), null!, Mode: AllocationMode.Automatic)).ShouldBe([("Lines", "NotNullValidator")]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m))], Mode: AllocationMode.Automatic)).ShouldBe([("Lines[0]", PreviewAllocationValidator.ExactlyOneTarget)]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [.. Enumerable.Range(0, 51).Select(_ => new PreviewAllocationLine(Pln(1m), BucketId: Car))], Mode: AllocationMode.Automatic))
            .ShouldBe([("Lines", PreviewAllocationValidator.TooManyLines)]);
        PreviewFailures(new PreviewAllocation(Pln(10m), [new(Pln(5m), BucketId: Car)], Mode: (AllocationMode)7)).ShouldBe([("Mode", "EnumValidator")]);
    }

    private static AllocatePayment Allocate(IReadOnlyList<AllocationLine> lines) =>
        new(Guid.CreateVersion7(), Pln(10m), Today, lines, null, null, null, []);

    private static AllocationLine Line(Guid? plan = null, Guid? loan = null, Guid? bucket = null, Currency? unallocated = null, RaiseLimit? raise = null) =>
        new(Guid.CreateVersion7(), Pln(1m), plan, loan, bucket, unallocated, raise);

    private static List<(string Field, string Rule)> Failures(AllocatePayment command) =>
        [.. new AllocatePaymentValidator().Validate(command).Errors.Select(error => (error.PropertyName, error.ErrorCode))];

    private static List<(string Field, string Rule)> PreviewFailures(PreviewAllocation query) =>
        [.. new PreviewAllocationValidator().Validate(query).Errors.Select(error => (error.PropertyName, error.ErrorCode))];

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
