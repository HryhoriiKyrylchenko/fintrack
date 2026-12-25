using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Allocations;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;

namespace FinTrack.Web.Tests.Allocations;

/// <summary>Invented answers of the Api to a proposal by priority (plan 2 step 29).</summary>
internal static class AutomaticTestSupport
{
    /// <summary>A form for new money from outside in PLN with the lines given, possibly only the empty first one.</summary>
    public static AllocationFormModel Proposal(string amount, params (string Key, string Amount)[] lines) => Outside(amount, lines);

    public static AllocationDraft Automatic(this AllocationFormModel model) => model.ToDraft(AllocationMode.Automatic)!;

    public static AllocationPreviewLineDto PlannedPlan(PlanDto plan, decimal amount) =>
        new(plan.Id, null, null, null, Pln(amount), Pln(amount), null);

    public static AllocationPreviewLineDto PlannedLoan(Guid loanId, decimal amount) =>
        new(null, loanId, null, null, Pln(amount), Pln(amount), null);

    public static AllocationAskTargetDto Wants(PlanDto plan, decimal amount) => new(plan.Id, null, plan.BucketId, Pln(amount));

    public static AllocationPreview Read(AllocationDraft draft, AllocationPreviewDto dto)
    {
        AllocationPreview.Read(draft, dto, out var preview).ShouldBe(PreviewReadOutcome.Read);
        return preview!;
    }

    public static AllocationPreviewDto Dto(AllocationDraft draft, decimal remainder, params AllocationPreviewLineDto[] lines) =>
        new(draft.Amount, lines, Money.From(remainder, draft.Amount.Currency));
}
