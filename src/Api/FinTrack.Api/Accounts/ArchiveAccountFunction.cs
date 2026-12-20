using FinTrack.Accounts.Application.Accounts;
using FinTrack.Api.Http;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Accounts;

/// <summary><c>POST /api/v1/accounts/{id}/archive</c> (no body): 204 when archived (or archived already).</summary>
public sealed class ArchiveAccountFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "ArchiveAccount";

    /// <summary>Archives the account.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/accounts/{id}/archive")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var accountId = RequestValues.RouteGuid(id, "id");
        if (accountId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(accountId.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new ArchiveAccount(accountId.Value), cancellationToken).ConfigureAwait(false));
    }
}
