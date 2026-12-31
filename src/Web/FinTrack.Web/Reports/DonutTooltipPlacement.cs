using System.Globalization;

namespace FinTrack.Web.Reports;

/// <summary>
/// Where the wrapping tooltip of a donut slice goes, on a screen narrower than 1280 px (plan 2 step 33). MudBlazor keeps a line or bar tooltip inside its chart, but
/// centres a donut's on its point, and it writes one line. So the wrapping tooltip is HTML in a box as wide as the chart, and the free space
/// beside the text is shared as the point sits in that width: the text wraps, stays inside the chart and stays over its point, with no
/// measuring.
/// </summary>
/// <param name="X">The box's left edge, from the point, as an SVG number.</param>
/// <param name="SpaceBefore">The share of the free space left of the text, as a CSS number.</param>
/// <param name="SpaceAfter">The share of the free space right of the text, as a CSS number.</param>
public sealed record DonutTooltipPlacement(string X, string SpaceBefore, string SpaceAfter)
{
    /// <summary>The width of MudBlazor's donut, in the chart's own units.</summary>
    private const double ChartWidth = 300;

    /// <summary>
    /// The placement for a point <paramref name="fromCentre"/> units right of the chart's centre (negative to its left), as MudBlazor gives
    /// a slice's point (<c>SvgPath.LabelX</c>).
    /// </summary>
    public static DonutTooltipPlacement At(double fromCentre)
    {
        var pointX = (ChartWidth / 2) + fromCentre;
        var share = Math.Round(Math.Clamp(pointX / ChartWidth, 0, 1), 3);
        return new(Number(-pointX), Number(share), Number(1 - share));
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
