using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Allocations;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;
using PlanSupport = FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>Reading everything again after an answer named something that was not loaded (plan 2 step 29).</summary>
public sealed class AllocationReplaceAllTests
{
    [Fact]
    public void ABucketCreatedElsewhere_AndItsPlan_AreOffered_AndWhatWasTypedStays()
    {
        var model = Outside("250", (AllocationTarget.KeyOf(CarPlan.Id, null, null, null), "100"));
        model.Note = "Invented";
        var holiday = PlanSupport.Bucket("Holiday", Currency.Pln);
        var holidayPlan = PlanSupport.Plan(holiday, amount: 80m, dueNow: 80m);

        model.ReplaceAll([.. AllBuckets, holiday], OverviewBuckets(), [.. AllPlans, holidayPlan], AllLoans);

        model.AllTargets.Select(target => target.Key).ShouldContain(AllocationTarget.KeyOf(holidayPlan.Id, null, null, null));
        model.AllTargets.Select(target => target.Key).ShouldContain(AllocationTarget.KeyOf(null, null, holiday.Id, null));
        model.AmountText.ShouldBe("250");
        model.Note.ShouldBe("Invented");
        model.Lines[0].TargetKey.ShouldBe(AllocationTarget.KeyOf(CarPlan.Id, null, null, null));
        model.Lines[0].AmountText.ShouldBe("100");
    }

    [Fact]
    public void ALineAndASourceOfABucketArchivedSince_AreCleared()
    {
        var model = Outside("250", (AllocationTarget.KeyOf(null, null, Car.Id, null), "100"));
        var source = model.Sources.Single(target => target.BucketId == Cushion.Id);
        model.SourceKey = source.Key;
        model.Lines[0].TargetKey = AllocationTarget.KeyOf(null, null, Car.Id, null);
        IReadOnlyList<BucketDto> buckets =
            [.. AllBuckets.Select(bucket => bucket.Id == Car.Id || bucket.Id == Cushion.Id ? bucket with { Status = BucketStatus.Archived } : bucket)];

        model.ReplaceAll(buckets, [Summary(UnallocatedPln, 300m, 300m)], AllPlans, AllLoans);

        model.SourceKey.ShouldBeNull();
        model.Lines[0].TargetKey.ShouldBeNull();
        model.Sources.Select(target => target.BucketId).ShouldNotContain(Cushion.Id);
    }
}
