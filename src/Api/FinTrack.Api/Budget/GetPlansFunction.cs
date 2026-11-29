using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Plans;
using FluentResults;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>GET /api/v1/plans[?bucketId=&amp;includeEnded=true]</c>: 200 with the owner's plans in the order they were created
/// (<see cref="GetPlans"/>); a value that cannot be read is 400 <c>validation.failed</c> (rule <c>QueryFormat</c>).
/// </summary>
public sealed class GetPlansFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetPlans";

    /// <summary>Lists the plans.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/plans")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var bucketId = RequestValues.QueryGuid(request, "bucketId");
        var includeEnded = RequestValues.QueryFlag(request, "includeEnded");

        var read = Result.Merge(bucketId.ToResult(), includeEnded.ToResult());
        if (read.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(read);
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new GetPlans(bucketId.Value, includeEnded.Value), cancellationToken).ConfigureAwait(false));
    }
}
