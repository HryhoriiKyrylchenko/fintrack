using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Api.Http;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Accounts;

/// <summary><c>POST /api/v1/accounts</c> with a <see cref="CreateAccountRequest"/>: 204 when created (or already created with these values).</summary>
public sealed class CreateAccountFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "CreateAccount";

    /// <summary>Creates the account.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/accounts")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var body = await RequestBody.ReadAsync<CreateAccountRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        var command = new CreateAccount(body.Value.Id, body.Value.Name, body.Value.Currency, body.Value.Kind, body.Value.Purpose);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(command, cancellationToken).ConfigureAwait(false));
    }
}
