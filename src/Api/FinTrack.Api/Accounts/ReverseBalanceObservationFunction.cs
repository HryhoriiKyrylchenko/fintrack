using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Api.Http;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Accounts;

/// <summary><c>POST /api/v1/accounts/balances/reversals</c> with a <see cref="ReverseBalanceObservationRequest"/>: 204 when recorded (or already recorded with this content).</summary>
public sealed class ReverseBalanceObservationFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "ReverseBalanceObservation";

    /// <summary>Records the reversal of a recorded balance.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/accounts/balances/reversals")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var body = await RequestBody.ReadAsync<ReverseBalanceObservationRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        var reversal = body.Value;
        var command = new ReverseBalanceObservation(reversal.Id, reversal.ReversedEntryId, reversal.OccurredOn, reversal.Note, reversal.Tags ?? []);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(command, cancellationToken).ConfigureAwait(false));
    }
}
