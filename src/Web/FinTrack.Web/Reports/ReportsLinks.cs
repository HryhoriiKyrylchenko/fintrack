using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Web.Reports;

/// <summary>The addresses of the Reports screen, in one place so every screen builds them alike.</summary>
public static class ReportsLinks
{
    /// <summary>The Reports screen without a month (it starts on the current month and puts it in its address).</summary>
    public const string Reports = "reports";

    /// <summary>The monthly report of <paramref name="month"/>.</summary>
    public static string Monthly(YearMonth month) => "reports?month=" + month.ToString();

    /// <summary>The detail page of a plan.</summary>
    public static string Plan(Guid planId) => $"plans/{planId:D}";
}
