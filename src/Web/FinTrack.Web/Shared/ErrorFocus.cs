namespace FinTrack.Web.Shared;

/// <summary>
/// The focus that a refused save leaves for its explanation (plan 2c E27): the pressed button was disabled while the write ran, or is
/// gone, so without it the focus is on the body. A page keeps one, calls <see cref="Ask"/> when the Api refuses, and gives it to the
/// alerts that can explain the refusal (<c>ErrorFocusTarget</c>); the one that is drawn takes it. A failed load asks for nothing.
/// </summary>
public sealed class ErrorFocus
{
    private bool asked;

    /// <summary>A save was refused: the next explanation that is drawn takes the focus.</summary>
    public void Ask() => asked = true;

    /// <summary>Whether the focus was asked for; <c>true</c> once for each <see cref="Ask"/>, so a later render leaves it alone.</summary>
    public bool Take()
    {
        var take = asked;
        asked = false;
        return take;
    }
}
