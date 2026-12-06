using FinTrack.Api.Http;
using FinTrack.Budget.Application.Accounts;
using FinTrack.Budget.Contracts.V1.Accounts;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary><c>POST /api/v1/accounts/balances</c> with a <see cref="RecordAccountBalancesRequest"/>: 204 when recorded (or recorded already).</summary>
public sealed class RecordAccountBalancesFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "RecordAccountBalances";

    /// <summary>Records the balances.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/accounts/balances")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var body = await RequestBody.ReadAsync<RecordAccountBalancesRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        var balances = body.Value;

        // A line sent as null reaches the validator as null (its rule NotNullValidator at lines[i]).
        var lines = balances.Lines.Select(line => line is null ? null! : new AccountBalanceLine(line.Id, line.AccountId, line.Balance)).ToList();
        var command = new RecordAccountBalances(balances.GroupId, balances.OccurredOn, balances.Note, balances.Tags ?? [], lines);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(command, cancellationToken).ConfigureAwait(false));
    }
}
