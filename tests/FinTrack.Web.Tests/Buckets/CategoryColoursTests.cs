using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Buckets;
using FinTrack.Web.Theme;

namespace FinTrack.Web.Tests.Buckets;

/// <summary>Bucket colours follow the creation order of the active user buckets (DESIGN 4, plan 2 C11).</summary>
public class CategoryColoursTests
{
    private static BucketDto Bucket(
        BucketStatus status = BucketStatus.Active,
        BucketSystemRole role = BucketSystemRole.None,
        BucketKind kind = BucketKind.Savings) =>
        new(Guid.CreateVersion7(), "Invented", Currency.Pln, kind, null, status, role);

    [Fact]
    public void TheDesignColours_AreSevenInTheirOrder_AndGreyIsApart()
    {
        FinTrackTheme.CategoryPalette.ShouldBe(["#0072B2", "#E69F00", "#009E73", "#CC79A7", "#56B4E9", "#D55E00", "#F0E442"]);
        FinTrackTheme.CategoryGrey.ShouldBe("#999999");
    }

    [Fact]
    public void TheFirstSevenBuckets_TakeTheColoursInOrder_AndTheEighthOnIsGrey()
    {
        var buckets = Enumerable.Range(0, 9).Select(_ => Bucket()).ToList();

        var colours = new CategoryColours(buckets);

        buckets.Select(bucket => colours.Of(bucket.Id)).ShouldBe([.. FinTrackTheme.CategoryPalette, "#999999", "#999999"]);
    }

    [Fact]
    public void ArchivedAndSystemBuckets_TakeNoColour_AndUseNoPlace()
    {
        var first = Bucket();
        var unallocated = Bucket(role: BucketSystemRole.Unallocated);
        var archived = Bucket(status: BucketStatus.Archived);
        var investment = Bucket(kind: BucketKind.Investment);

        var colours = new CategoryColours([unallocated, first, archived, investment]);

        colours.Of(first.Id).ShouldBe("#0072B2");
        colours.Of(investment.Id).ShouldBe("#E69F00");
        colours.Of(unallocated.Id).ShouldBe("#999999");
        colours.Of(archived.Id).ShouldBe("#999999");
    }

    [Fact]
    public void AnUnknownBucket_IsGrey() => new CategoryColours([]).Of(Guid.CreateVersion7()).ShouldBe("#999999");
}
