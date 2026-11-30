using FinTrack.Api.Http;
using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Contracts.V1.Allocations;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FinTrack.Api.Budget;

/// <summary>
/// <c>POST /api/v1/allocations</c> with an <see cref="AllocatePaymentRequest"/>: 204 when the confirmed lines are recorded in one commit
/// (or were already recorded with this content).
/// </summary>
public sealed class AllocatePaymentFunction(ISender sender)
{
    /// <summary>The function name.</summary>
    public const string Name = "AllocatePayment";

    /// <summary>Records the allocation.</summary>
    [Function(Name)]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/allocations")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var body = await RequestBody.ReadAsync<AllocatePaymentRequest>(request, cancellationToken).ConfigureAwait(false);
        if (body.IsFailed)
        {
            return ProblemDetailsMapper.ToActionResult(body.ToResult());
        }

        var allocation = body.Value;

        // A line sent as null reaches the validator as null (its rule NotNullValidator at lines[i]).
        var lines = allocation.Lines.Select(line => line is null
            ? null!
            : new AllocationLine(
                line.Id, line.Amount, line.PlanId, line.LoanId, line.BucketId, line.Unallocated,
                line.RaiseLimit is { } raise ? new RaiseLimit(raise.Id, raise.Limit!) : null)).ToList();
        var command = new AllocatePayment(
            allocation.GroupId, allocation.Amount, allocation.OccurredOn, lines, allocation.FromBucketId, allocation.FromUnallocated,
            allocation.Note, allocation.Tags ?? []);
        return ProblemDetailsMapper.ToActionResult(await sender.Send(command, cancellationToken).ConfigureAwait(false));
    }
}
