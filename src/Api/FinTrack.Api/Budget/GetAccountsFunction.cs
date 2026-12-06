using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Accounts;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary><c>GET /api/v1/accounts[?includeArchived=true]</c>: 200 with the owner's accounts as created, each with its latest recorded balance.</summary>
public sealed class GetAccountsFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetAccounts";

    /// <summary>Lists the accounts.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/accounts")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var includeArchived = RequestValues.QueryFlag(request, "includeArchived");
        if (includeArchived.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(includeArchived.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new GetAccounts(includeArchived.Value), cancellationToken).ConfigureAwait(false));
    }
}
