namespace FinTrack.Web.Reports;

/// <summary>
/// Tells a component's latest load from the earlier ones, whose answers must change nothing: not even when the same choice was made
/// again since, and not after the component is gone (plan 2 step 24).
/// </summary>
public sealed class LatestLoad
{
    private int current;
    private bool ended;

    /// <summary>Starts a load, which makes every earlier one stale, and returns its number.</summary>
    public int Begin() => ++current;

    /// <summary>Whether <paramref name="load"/> is still the latest one.</summary>
    public bool IsLatest(int load) => !ended && load == current;

    /// <summary>Makes every load stale, also one started later: the component is disposed.</summary>
    public void End() => ended = true;
}
