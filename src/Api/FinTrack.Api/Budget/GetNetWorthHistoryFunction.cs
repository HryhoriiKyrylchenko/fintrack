using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Reports;
using FluentResults;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>GET /api/v1/reports/net-worth[?from=yyyy-MM&amp;to=yyyy-MM]</c>: 200 with the net worth at the end of every month of the range, per
/// currency and converted to the reporting currency (<see cref="GetNetWorthHistory"/>); 400 <c>validation.failed</c> for an unreadable
/// <c>from</c> or <c>to</c> (rule <c>QueryFormat</c>), <c>from</c> after <c>to</c> (rule <c>MonthOrder</c>) or more than 120 months (rule
/// <c>RangeTooLong</c>); 404 <c>settings.not_found</c> before the first run; 422 <c>report.month_in_future</c> for a month after the
/// current one.
/// </summary>
public sealed class GetNetWorthHistoryFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetNetWorthHistory";

    /// <summary>Returns the net worth history.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/reports/net-worth")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var from = RequestValues.QueryMonth(request, "from");
        var to = RequestValues.QueryMonth(request, "to");

        var read = Result.Merge(from.ToResult(), to.ToResult());
        if (read.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(read);
        }

        var query = new GetNetWorthHistory(from.Value, to.Value);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(query, cancellationToken).ConfigureAwait(false));
    }
}
