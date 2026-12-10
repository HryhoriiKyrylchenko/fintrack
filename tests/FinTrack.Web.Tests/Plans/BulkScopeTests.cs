using FinTrack.Web.Plans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The scope of a bulk pause or resume in the address (plan 2 step 11).</summary>
public class BulkScopeTests
{
    private static IReadOnlyList<PlanGroup> Groups() => PlanRow.Group([Plan(Holiday), Plan(Car)], [Holiday, Car]);

    [Fact]
    public void ABucketWithPlans_IsTheScope()
    {
        BulkScope.Parse(Car.Id.ToString("D"), Groups()).ShouldBe(Car.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-id")]
    [InlineData("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b")]
    public void AnythingElse_IsEveryPlan(string? query) =>
        BulkScope.Parse(query, Groups()).ShouldBeNull();

    [Fact]
    public void TheAddress_CarriesTheBucket_OnlyForAScope()
    {
        BulkScope.Href(BulkScope.PausePage, null).ShouldBe("plans/pause");
        BulkScope.Href(BulkScope.ResumePage, Car.Id).ShouldBe("plans/resume?bucket=" + Car.Id.ToString("D"));
    }
}
