using FinTrack.Web.Reports;

namespace FinTrack.Web.Tests.Reports;

/// <summary>Which load of a report may change the screen (plan 2 step 24).</summary>
public class LatestLoadTests
{
    [Fact]
    public void OnlyTheLastLoadStarted_IsTheLatest()
    {
        var loads = new LatestLoad();
        var first = loads.Begin();
        loads.IsLatest(first).ShouldBeTrue();

        var second = loads.Begin();

        loads.IsLatest(first).ShouldBeFalse();
        loads.IsLatest(second).ShouldBeTrue();
    }

    [Fact]
    public void AfterTheEnd_NoLoadIsTheLatest()
    {
        var loads = new LatestLoad();
        var load = loads.Begin();

        loads.End();

        loads.IsLatest(load).ShouldBeFalse();
        loads.IsLatest(loads.Begin()).ShouldBeFalse();
    }
}
