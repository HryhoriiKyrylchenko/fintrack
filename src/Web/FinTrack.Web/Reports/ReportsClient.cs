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
}
