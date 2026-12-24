using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;

namespace FinTrack.Web.Reports;

/// <summary>The report endpoints of the Api (<c>GET /api/v1/reports/...</c>), through <see cref="ApiClient"/>.</summary>
public sealed class ReportsClient(ApiClient api)
{
    /// <summary>
    /// The monthly report of <paramref name="month"/>. The month is always sent, so what the page shows is the month in its address and
    /// never the server's idea of the current month.
    /// </summary>
    public Task<ApiResult<MonthlyReportDto>> GetMonthlyAsync(YearMonth month, CancellationToken cancellationToken) =>
        api.GetAsync<MonthlyReportDto>("v1/reports/monthly?month=" + month.ToString(), cancellationToken);

    /// <summary>Net worth at the end of every month from <paramref name="from"/> to <paramref name="to"/>, both sent, as for the monthly report.</summary>
    public Task<ApiResult<NetWorthHistoryDto>> GetNetWorthAsync(YearMonth from, YearMonth to, CancellationToken cancellationToken) =>
        api.GetAsync<NetWorthHistoryDto>($"v1/reports/net-worth?from={from}&to={to}", cancellationToken);

    /// <summary>What the plans accrued and what was contributed, every month from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public Task<ApiResult<PlanVersusActualDto>> GetPlanVersusActualAsync(YearMonth from, YearMonth to, CancellationToken cancellationToken) =>
        api.GetAsync<PlanVersusActualDto>($"v1/reports/plan-versus-actual?from={from}&to={to}", cancellationToken);

    /// <summary>How the money is spread over the buckets today.</summary>
    public Task<ApiResult<AllocationSharesDto>> GetAllocationAsync(CancellationToken cancellationToken) =>
        api.GetAsync<AllocationSharesDto>("v1/reports/allocation", cancellationToken);

    /// <summary>The bucket <paramref name="bucketId"/> at the end of every month from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public Task<ApiResult<BucketHistoryDto>> GetBucketHistoryAsync(Guid bucketId, YearMonth from, YearMonth to, CancellationToken cancellationToken) =>
        api.GetAsync<BucketHistoryDto>($"v1/reports/buckets/{bucketId:D}/history?from={from}&to={to}", cancellationToken);
}
