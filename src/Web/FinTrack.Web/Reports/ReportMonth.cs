using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Web.Reports;

/// <summary>
/// The month the monthly report shows, read from the page's address (<c>?month=yyyy-MM</c>), with the months around it. The month is never
/// after the current one: the Api refuses a future month (<c>report.month_in_future</c>), and an unreadable or future month in the
/// address becomes the current month.
/// </summary>
/// <param name="Month">The month shown.</param>
/// <param name="Current">The current month in the owner's time zone.</param>
public sealed record ReportMonth(YearMonth Month, YearMonth Current)
{
    // 0001-01 has no previous month end to start from; the Api refuses it (validation.failed, rule MonthRange).
    private static readonly YearMonth Earliest = YearMonth.MinValue.Next();

    /// <summary>
    /// The month of <paramref name="text"/> (<c>yyyy-MM</c>) when it is readable, not after the month of <paramref name="today"/> and
    /// not the first month of the calendar; otherwise the current month.
    /// </summary>
    public static ReportMonth FromAddress(string? text, DateOnly today)
    {
        var current = YearMonth.FromDate(today);
        var month = YearMonth.TryParse(text, out var parsed) && parsed <= current && parsed >= Earliest ? parsed : current;
        return new ReportMonth(month, current);
    }

    /// <summary>Whether the month shown is the current month (the report then runs from its first day through today).</summary>
    public bool IsCurrent => Month == Current;

    /// <summary>Whether there is an earlier month to show.</summary>
    public bool HasPrevious => Month > Earliest;

    /// <summary>Whether there is a later month to show: never after the current month.</summary>
    public bool HasNext => Month < Current;

    /// <summary>The address of the month before.</summary>
    /// <exception cref="InvalidOperationException">There is none (<see cref="HasPrevious"/> is false).</exception>
    public string PreviousAddress => HasPrevious ? ReportsLinks.Monthly(Month.Previous()) : throw new InvalidOperationException("There is no earlier month to report.");

    /// <summary>The address of the month after.</summary>
    /// <exception cref="InvalidOperationException">There is none (<see cref="HasNext"/> is false).</exception>
    public string NextAddress => HasNext ? ReportsLinks.Monthly(Month.Next()) : throw new InvalidOperationException("The current month is the latest that can be reported.");

    /// <summary>Whether the address must be replaced so it names the month shown (absent, unreadable, a future or another form of the month).</summary>
    public bool AddressNeedsCorrection(string? text) => !string.Equals(text, Month.ToString(), StringComparison.Ordinal);

    /// <summary>The month a picked month becomes: the picked one when it is not after the current month, otherwise the current month.</summary>
    public YearMonth Pick(YearMonth picked) => picked > Current ? Current : picked < Earliest ? Earliest : picked;
}
