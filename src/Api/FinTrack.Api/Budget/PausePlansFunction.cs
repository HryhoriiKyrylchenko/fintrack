using FinTrack.Api.Http;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Contracts.V1.Plans;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>POST /api/v1/plans/pauses</c> with a <see cref="PausePlansRequest"/>: 204 when the pauses of the listed plans are recorded in one
/// commit (or were already recorded with this content).
/// </summary>
public sealed class PausePlansFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "PausePlans";

    /// <summary>Records the pauses.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/plans/pauses")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var body = await RequestBody.ReadAsync<PausePlansRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        var pauses = body.Value;

        // A line sent as null reaches the validator as null (its rule NotNullValidator at lines[i]).
        var lines = pauses.Lines.Select(line => line is null ? null! : new PausePlansLine(line.PlanId, line.PauseId)).ToList();
        var command = new PausePlans(pauses.GroupId, pauses.From, pauses.To, pauses.Mode, pauses.OccurredOn, lines, pauses.Note, pauses.Tags ?? []);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(command, cancellationToken).ConfigureAwait(false));
    }
}
