using FinTrack.Api.Http;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Contracts.V1.Buckets;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary><c>POST /api/v1/buckets/{id}/limit</c> with a <see cref="SetBucketLimitRequest"/>: 204 when recorded (or already recorded with this content).</summary>
public sealed class SetBucketLimitFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "SetBucketLimit";

    /// <summary>Records the bucket's limit, or its removal.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/buckets/{id}/limit")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var bucketId = RequestValues.RouteGuid(id, "id");
        if (bucketId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(bucketId.ToResult());
        }

        var body = await RequestBody.ReadAsync<SetBucketLimitRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        var limit = body.Value;
        var command = new SetBucketLimit(limit.Id, bucketId.Value, limit.Limit, limit.OccurredOn, limit.Note, limit.Tags ?? []);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(command, cancellationToken).ConfigureAwait(false));
    }
}
