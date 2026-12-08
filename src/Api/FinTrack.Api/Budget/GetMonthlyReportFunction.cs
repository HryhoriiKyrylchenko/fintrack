using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Reports;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>GET /api/v1/reports/monthly[?month=yyyy-MM]</c>: 200 with the month's report (a section per currency, the plans, the net worth at the
/// start and the end, converted to the reporting currency with rate dates or the reason); 400 <c>validation.failed</c> for an unreadable
/// <c>month</c> (rule <c>QueryFormat</c>) or the month <c>0001-01</c> (rule <c>MonthRange</c>); 404 <c>settings.not_found</c> before the first
/// run; 422 <c>report.month_in_future</c> for a month after the current one.
/// </summary>
public sealed class GetMonthlyReportFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetMonthlyReport";

    /// <summary>Returns the monthly report.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/reports/monthly")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var month = RequestValues.QueryMonth(request, "month");
        if (month.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(month.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new GetMonthlyReport(month.Value), cancellationToken).ConfigureAwait(false));
    }
}
