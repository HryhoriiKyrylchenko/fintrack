using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Plans;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>GET /api/v1/plans/{id}</c>: 200 with the plan, its versions, pauses and period table (<see cref="GetPlan"/>); an <c>id</c> that is
/// no GUID is 400 <c>validation.failed</c> (rule <c>RouteFormat</c>).
/// </summary>
public sealed class GetPlanFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetPlan";

    /// <summary>Returns the plan.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/plans/{id}")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var planId = RequestValues.RouteGuid(id, "id");
        if (planId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(planId.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new GetPlan(planId.Value), cancellationToken).ConfigureAwait(false));
    }
}
