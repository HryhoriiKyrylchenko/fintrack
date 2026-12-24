using FinTrack.Api.Http;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Contracts.V1.Buckets;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary><c>POST /api/v1/buckets/{id}/goal</c> with a <see cref="SetBucketGoalRequest"/>: 204 when set or cleared (or already so).</summary>
public sealed class SetBucketGoalFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "SetBucketGoal";

    /// <summary>Sets or clears the bucket's goal.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/buckets/{id}/goal")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var bucketId = RequestValues.RouteGuid(id, "id");
        if (bucketId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(bucketId.ToResult());
        }

        var body = await RequestBody.ReadAsync<SetBucketGoalRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new SetBucketGoal(bucketId.Value, body.Value.TargetMonth), cancellationToken).ConfigureAwait(false));
    }
}
