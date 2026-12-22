using FinTrack.Api.Http;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Contracts.V1.Buckets;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary><c>POST /api/v1/buckets/{id}/home-accounts</c> with a <see cref="SetBucketHomeAccountsRequest"/>: 204 when set (or already the same set).</summary>
public sealed class SetBucketHomeAccountsFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "SetBucketHomeAccounts";

    /// <summary>Sets the bucket's home accounts.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/buckets/{id}/home-accounts")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var bucketId = RequestValues.RouteGuid(id, "id");
        if (bucketId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(bucketId.ToResult());
        }

        var body = await RequestBody.ReadAsync<SetBucketHomeAccountsRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new SetBucketHomeAccounts(bucketId.Value, body.Value.AccountIds), cancellationToken).ConfigureAwait(false));
    }
}
