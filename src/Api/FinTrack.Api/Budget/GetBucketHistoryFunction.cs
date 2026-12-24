using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Reports;
using FluentResults;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>GET /api/v1/reports/buckets/{id}/history[?from=yyyy-MM&amp;to=yyyy-MM]</c>: 200 with the bucket's balances and movements per month
/// (<see cref="GetBucketHistory"/>); an <c>id</c> that is no GUID is 400 <c>validation.failed</c> (rule <c>RouteFormat</c>); the range is
/// read and refused as on <c>GET /api/v1/reports/net-worth</c>; 404 <c>settings.not_found</c> before the first run and
/// <c>bucket.not_found</c> for a bucket that is not the owner's.
/// </summary>
public sealed class GetBucketHistoryFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetBucketHistory";

    /// <summary>Returns the bucket's history.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/reports/buckets/{id}/history")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var bucketId = RequestValues.RouteGuid(id, "id");
        var from = RequestValues.QueryMonth(request, "from");
        var to = RequestValues.QueryMonth(request, "to");

        var read = Result.Merge(bucketId.ToResult(), from.ToResult(), to.ToResult());
        if (read.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(read);
        }

        var query = new GetBucketHistory(bucketId.Value, from.Value, to.Value);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(query, cancellationToken).ConfigureAwait(false));
    }
}
