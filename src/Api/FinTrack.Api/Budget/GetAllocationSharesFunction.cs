using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Reports;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>GET /api/v1/reports/allocation</c>: 200 with each bucket's amount today, converted to the reporting currency, and its share
/// (<see cref="GetAllocationShares"/>); 404 <c>settings.not_found</c> before the first run.
/// </summary>
public sealed class GetAllocationSharesFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetAllocationShares";

    /// <summary>Returns the allocation shares.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/reports/allocation")] HttpRequest request,
        CancellationToken cancellationToken) =>
        ProblemDetailsMapper.ToActionResult(await sender.Send(new GetAllocationShares(), cancellationToken).ConfigureAwait(false));
}
