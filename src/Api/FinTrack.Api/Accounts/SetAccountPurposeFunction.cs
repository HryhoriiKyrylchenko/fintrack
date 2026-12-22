using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Api.Http;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Accounts;

/// <summary><c>POST /api/v1/accounts/{id}/purpose</c> with a <see cref="SetAccountPurposeRequest"/>: 204 when set (or already the purpose).</summary>
public sealed class SetAccountPurposeFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "SetAccountPurpose";

    /// <summary>Sets the account's purpose.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/accounts/{id}/purpose")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var accountId = RequestValues.RouteGuid(id, "id");
        if (accountId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(accountId.ToResult());
        }

        var body = await RequestBody.ReadAsync<SetAccountPurposeRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        return ProblemDetailsMapper.ToActionResult(await sender.Send(new SetAccountPurpose(accountId.Value, body.Value.Purpose), cancellationToken).ConfigureAwait(false));
    }
}
