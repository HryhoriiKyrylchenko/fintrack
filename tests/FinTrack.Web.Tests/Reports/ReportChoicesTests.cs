using FinTrack.Web.Reports;

namespace FinTrack.Web.Tests.Reports;

/// <summary>The tabs of the Reports screen keep their own choices (plan 2 step 24).</summary>
public class ReportChoicesTests
{
    private const string Id = "0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b";

    [Fact]
    public void EachTab_KeepsItsOwnChoice_WhileOthersAreShown()
    {
        var choices = new ReportChoices();
        choices.Take(ReportAddress.Read("net-worth", "5y"));
        choices.Take(ReportAddress.Read("bucket", "6m", Id));
        choices.Take(ReportAddress.Read(null, null));
        choices.Take(ReportAddress.Read("allocation", null));

        choices.AddressOf(ReportTab.NetWorth).ShouldBe("reports?tab=net-worth&period=5y");
        choices.AddressOf(ReportTab.Plans).ShouldBe("reports?tab=plans&period=1y");
        choices.AddressOf(ReportTab.Bucket).ShouldBe("reports?tab=bucket&period=6m&bucket=" + Id);
        choices.AddressOf(ReportTab.Allocation).ShouldBe("reports?tab=allocation");
        choices.AddressOf(ReportTab.Monthly).ShouldBe("reports");
    }

    [Theory]
    [InlineData("plans", "1y", null, false)]
    [InlineData("plans", null, null, true)]
    [InlineData("allocation", null, null, false)]
    [InlineData("allocation", "1y", null, true)]
    [InlineData("bucket", "1y", null, false)]
    [InlineData("bucket", "1y", Id, false)]
    [InlineData("bucket", "1y", "junk", true)]
    [InlineData("bucket", "1y", "0190A1B2-C3D4-7E5F-8A6B-7C8D9E0F1A2B", true)]
    [InlineData("net-worth", "1y", Id, true)]
    public void AnAddress_IsCorrected_WhenItDoesNotNameWhatIsShown(string tab, string? period, string? bucket, bool corrected) =>
        ReportAddress.Read(tab, period, bucket).NeedsCorrection(tab, period, bucket).ShouldBe(corrected);

    [Fact]
    public void AnUnreadableBucket_IsNoBucket() => ReportAddress.Read("bucket", "1y", "junk").Bucket.ShouldBeNull();
}
