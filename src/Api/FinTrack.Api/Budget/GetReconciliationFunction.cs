using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>GET /api/v1/reconciliation[?asOf=yyyy-MM-dd]</c>: 200 with one row per currency (buckets against accounts, the difference or why it
/// is missing, the unbudgeted money, the groups of linked accounts, the proposed adjustments); 404 <c>settings.not_found</c> before the
/// first run; 422 <c>entry.date_in_future</c> for a day
/// after today; 400 <c>validation.failed</c> for an unreadable <c>asOf</c>.
/// </summary>
public sealed class GetReconciliationFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetReconciliation";

    /// <summary>Returns the reconciliation.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/reconciliation")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var asOf = RequestValues.QueryDate(request, "asOf");
        if (asOf.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(asOf.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new GetReconciliation(asOf.Value), cancellationToken).ConfigureAwait(false));
    }
}
