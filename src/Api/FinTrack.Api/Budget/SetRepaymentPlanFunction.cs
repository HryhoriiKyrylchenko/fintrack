using FinTrack.Api.Http;
using FinTrack.Budget.Application.Loans;
using FinTrack.Budget.Contracts.V1.Loans;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary><c>POST /api/v1/loans/{id}/repayment-plan</c> with a <see cref="SetRepaymentPlanRequest"/>: 204 when recorded (or already recorded with this content).</summary>
public sealed class SetRepaymentPlanFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "SetRepaymentPlan";

    /// <summary>Records the loan's new monthly repayment amount.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/loans/{id}/repayment-plan")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        var loanId = RequestValues.RouteGuid(id, "id");
        if (loanId.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(loanId.ToResult());
        }

        var body = await RequestBody.ReadAsync<SetRepaymentPlanRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        var plan = body.Value;
        var command = new SetRepaymentPlan(plan.Id, loanId.Value, plan.Amount, plan.From, plan.OccurredOn, plan.Note, plan.Tags ?? []);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(command, cancellationToken).ConfigureAwait(false));
    }
}
