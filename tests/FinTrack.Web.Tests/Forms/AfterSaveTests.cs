using FinTrack.Web.Forms;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;

namespace FinTrack.Web.Tests.Forms;

/// <summary>Where a form goes after saving and what its message offers (plan 2c E20).</summary>
public class AfterSaveTests
{
    private static readonly DateOnly Day = new(2027, 1, 2);

    [Fact]
    public void AfterConfirm_TheFormGivesWayToWhereItWasOpened_WithoutAButton()
    {
        AfterSave.Of("loans", addAnother: false, L).ShouldBe(new AfterSave("loans", null));
        AfterSave.Of(null, addAnother: false, L).ShouldBe(new AfterSave(ReturnAddress.Overview, null));
        AfterSave.Of("https://example.org", addAnother: false, L).ShouldBe(new AfterSave(ReturnAddress.Overview, null));
    }

    [Fact]
    public void AfterConfirmAndAddAnother_TheFormStays_AndTheMessageOffersTheOverview() =>
        AfterSave.Of("plans", addAnother: true, L).ShouldBe(new AfterSave(null, new SavedButton("Overview", string.Empty)));

    [Fact]
    public void Balances_GoToAccounts_AndOfferTheReconciliationOfTheirDay() =>
        AfterSave.OfBalances(null, Day, L).ShouldBe(new AfterSave("buckets?tab=accounts", new SavedButton("Reconcile", "reconcile?asOf=2027-01-02")));

    [Fact]
    public void Balances_OpenedFromReconcile_GoBackThere_WithoutAButton() =>
        AfterSave.OfBalances("reconcile?asOf=2026-12-31", Day, L).ShouldBe(new AfterSave("reconcile?asOf=2026-12-31", null));
}
