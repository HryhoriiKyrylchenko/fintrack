using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Reports;
using FluentResults;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>GET /api/v1/reports/plan-versus-actual[?from=yyyy-MM&amp;to=yyyy-MM&amp;bucketId=...]</c>: 200 with what the plans accrued and what was
/// contributed to them per month (<see cref="GetPlanVersusActual"/>); an unreadable <c>bucketId</c> is 400 <c>validation.failed</c> (rule
/// <c>QueryFormat</c>); the range is read and refused as on <c>GET /api/v1/reports/net-worth</c>; 404 <c>settings.not_found</c> before
/// the first run and <c>bucket.not_found</c> for a <c>bucketId</c> that is not the owner's bucket.
/// </summary>
public sealed class GetPlanVersusActualFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetPlanVersusActual";

    /// <summary>Returns plan versus actual.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/reports/plan-versus-actual")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var from = RequestValues.QueryMonth(request, "from");
        var to = RequestValues.QueryMonth(request, "to");
        var bucketId = RequestValues.QueryGuid(request, "bucketId");

        var read = Result.Merge(from.ToResult(), to.ToResult(), bucketId.ToResult());
        if (read.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(read);
        }

        var query = new GetPlanVersusActual(from.Value, to.Value, bucketId.Value);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(query, cancellationToken).ConfigureAwait(false));
    }
}
