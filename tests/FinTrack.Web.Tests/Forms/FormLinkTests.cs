using FinTrack.Web.Forms;

namespace FinTrack.Web.Tests.Forms;

/// <summary>The one way a link to a form is built: with where it was followed from (plan 2c E20).</summary>
public class FormLinkTests
{
    [Fact]
    public void TheStartIsAQueryValue_EscapedOnce_AndReadBackAsItWas()
    {
        var start = "reports?tab=bucket&period=1y";

        var href = new FormLink("entries/new?kind=deposit").From(start);

        href.ShouldBe("entries/new?kind=deposit&from=reports%3Ftab%3Dbucket%26period%3D1y");
        Uri.UnescapeDataString(href.Split("from=")[1]).ShouldBe(start);
    }

    [Fact]
    public void AnAddressWithoutAQuery_GetsOne() => new FormLink("allocate").From("plans").ShouldBe("allocate?from=plans");

    [Fact]
    public void FromTheOverview_TheValueIsEmpty_WhichMeansTheOverview()
    {
        new FormLink("allocate").From(ReturnAddress.Overview).ShouldBe("allocate?from=");
        ReturnAddress.Of(string.Empty).ShouldBe(ReturnAddress.Overview);
    }
}
