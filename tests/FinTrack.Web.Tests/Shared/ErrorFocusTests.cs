using FinTrack.Web.Shared;

namespace FinTrack.Web.Tests.Shared;

/// <summary>The one request for the focus that a refused save leaves for its error (plan 2c E27).</summary>
public class ErrorFocusTests
{
    [Fact]
    public void WithoutARefusal_NothingTakesTheFocus() => new ErrorFocus().Take().ShouldBeFalse();

    [Fact]
    public void ARefusal_IsTakenOnce_SoALaterRenderLeavesTheFocusAlone()
    {
        var focus = new ErrorFocus();

        focus.Ask();

        focus.Take().ShouldBeTrue();
        focus.Take().ShouldBeFalse();
    }

    [Fact]
    public void ASecondRefusal_TakesTheFocusAgain()
    {
        var focus = new ErrorFocus();
        focus.Ask();
        focus.Take().ShouldBeTrue();

        focus.Ask();

        focus.Take().ShouldBeTrue();
    }
}
