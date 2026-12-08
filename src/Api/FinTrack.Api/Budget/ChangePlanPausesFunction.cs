using FinTrack.Api.Http;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Contracts.V1.Plans;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>POST /api/v1/plans/pauses/changes</c> with a <see cref="ChangePlanPausesRequest"/>: 204 when the changes of the listed pauses are
/// recorded in one commit (or were already recorded with this content).
/// </summary>
public sealed class ChangePlanPausesFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "ChangePlanPauses";

    /// <summary>Records the pauses' new values.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/plans/pauses/changes")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var body = await RequestBody.ReadAsync<ChangePlanPausesRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        var changes = body.Value;

        // A line sent as null reaches the validator as null (its rule NotNullValidator at lines[i]).
        var lines = changes.Lines.Select(line => line is null
            ? null!
            : new ChangePlanPausesLine(line.Id, line.PlanId, line.PauseId, line.From, line.Mode, line.To)).ToList();
        var command = new ChangePlanPauses(changes.GroupId, changes.OccurredOn, lines, changes.Note, changes.Tags ?? []);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(command, cancellationToken).ConfigureAwait(false));
    }
}
