using FinTrack.Api.Http;
using FinTrack.Budget.Application.Accounts;
using FinTrack.Budget.Contracts.V1.Accounts;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary><c>POST /api/v1/accounts/{id}/rename</c> with a <see cref="RenameAccountRequest"/>: 204 when renamed.</summary>
public sealed class RenameAccountFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "RenameAccount";

    /// <summary>Renames the account.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/accounts/{id}/rename")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var accountId = RequestValues.RouteGuid(id, "id");
        if (accountId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(accountId.ToResult());
        }

        var body = await RequestBody.ReadAsync<RenameAccountRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new RenameAccount(accountId.Value, body.Value.Name), cancellationToken).ConfigureAwait(false));
    }
}
