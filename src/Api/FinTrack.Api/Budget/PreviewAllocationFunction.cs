using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Allocations;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>POST /api/v1/allocations/preview</c> with a <see cref="PreviewAllocation"/> as the body: 200 with the proposed split
/// (<see cref="AllocationPreviewDto"/>). A read: nothing is written.
/// </summary>
public sealed class PreviewAllocationFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "PreviewAllocation";

    /// <summary>Returns the proposed split.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/allocations/preview")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var body = await RequestBody.ReadAsync<PreviewAllocation>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(body.Value, cancellationToken).ConfigureAwait(false));
    }
}
