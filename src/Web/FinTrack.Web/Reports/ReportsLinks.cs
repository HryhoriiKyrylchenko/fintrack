using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Web.Reports;

/// <summary>The addresses of the Reports screen, in one place so every screen builds them alike.</summary>
public static class ReportsLinks
{
    /// <summary>The Reports screen without a month (it starts on the current month and puts it in its address).</summary>
    public const string Reports = "reports";

    /// <summary>The monthly report of <paramref name="month"/>.</summary>
    public static string Monthly(YearMonth month) => "reports?month=" + month.ToString();

    /// <summary>The net worth tab over <paramref name="period"/>.</summary>
    public static string NetWorth(ReportPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        return $"reports?tab={ReportAddress.TabValue(ReportTab.NetWorth)}&period={period.AddressValue}";
    }

    /// <summary>The plan versus actual tab over <paramref name="period"/>.</summary>
    public static string Plans(ReportPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        return $"reports?tab={ReportAddress.TabValue(ReportTab.Plans)}&period={period.AddressValue}";
    }

    /// <summary>The allocation tab.</summary>
    public const string Allocation = "reports?tab=allocation";

    /// <summary>The history of <paramref name="bucketId"/> over <paramref name="period"/>; without a bucket, of the first one.</summary>
    public static string BucketHistory(Guid? bucketId, ReportPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        var address = $"reports?tab={ReportAddress.TabValue(ReportTab.Bucket)}&period={period.AddressValue}";
        return bucketId is { } id ? $"{address}&bucket={id:D}" : address;
    }

    /// <summary>The detail page of a plan.</summary>
    public static string Plan(Guid planId) => $"plans/{planId:D}";
}
