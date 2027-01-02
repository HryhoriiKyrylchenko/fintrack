using FinTrack.Web.Forms;
using FinTrack.Budget.Contracts.V1.Plans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>"Contribute" on the Plans screens (plan 1b step 15): the link opens a deposit into the plan's bucket that pays the plan.</summary>
public class PlanContributeTests
{
    [Fact]
    public void TheLink_OpensADepositIntoThePlansBucket_WithThePlanChosen()
    {
        var plan = Plan(Holiday);

        Row(plan).ContributeHref.ShouldBe(new FormLink($"entries/new?kind=deposit&bucket={Holiday.Id:D}&plan={plan.Id:D}"));
    }

    [Theory]
    [InlineData(PlanStatus.Active, 0, true)]
    [InlineData(PlanStatus.Paused, 0, true)]
    [InlineData(PlanStatus.LimitReached, 0, true)]
    [InlineData(PlanStatus.Ended, 0, false)]
    [InlineData(PlanStatus.Ended, 120, true)]
    public void Contribute_IsOffered_ForEveryPlanThatIsNotEnded_AndForAnEndedOneWithAShortfall(PlanStatus status, int shortfall, bool offered) =>
        Row(Plan(Holiday, status: status, shortfall: shortfall)).CanContribute.ShouldBe(offered);
}
