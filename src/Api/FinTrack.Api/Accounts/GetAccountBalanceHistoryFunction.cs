using FinTrack.Accounts.Contracts.V1;
using FinTrack.Api.Http;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Accounts;

/// <summary>
/// <c>GET /api/v1/accounts/{id}/balances</c>: 200 with the account's recorded balances, newest first, each with its reversal
/// (<see cref="GetAccountBalanceHistory"/>); an <c>id</c> that is no GUID is 400 <c>validation.failed</c> (rule <c>RouteFormat</c>).
/// </summary>
public sealed class GetAccountBalanceHistoryFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "GetAccountBalanceHistory";

    /// <summary>Returns the account's recorded balances.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/accounts/{id}/balances")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var accountId = RequestValues.RouteGuid(id, "id");
        if (accountId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(accountId.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new GetAccountBalanceHistory(accountId.Value), cancellationToken).ConfigureAwait(false));
    }
}
