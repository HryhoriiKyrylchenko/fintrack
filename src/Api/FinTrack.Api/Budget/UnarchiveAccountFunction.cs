using FinTrack.Api.Http;
using FinTrack.Budget.Application.Accounts;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary><c>POST /api/v1/accounts/{id}/unarchive</c> (no body): 204 when active again (or active already).</summary>
public sealed class UnarchiveAccountFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "UnarchiveAccount";

    /// <summary>Unarchives the account.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/accounts/{id}/unarchive")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var accountId = RequestValues.RouteGuid(id, "id");
        if (accountId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(accountId.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new UnarchiveAccount(accountId.Value), cancellationToken).ConfigureAwait(false));
    }
}
