using System.Globalization;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Allocations;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using FluentValidation;
using Mediator;
using ContractCap = FinTrack.Budget.Contracts.V1.Allocations.AllocationCap;

namespace FinTrack.Budget.Application.Allocations;

/// <summary>Shape checks of <see cref="PreviewAllocation"/>: the amount, at most one source, 1 to 50 lines, each with one of five targets and an amount.</summary>
public sealed class PreviewAllocationValidator : AbstractValidator<PreviewAllocation>
{
    /// <summary>The <c>rule</c> of more than <see cref="PreviewAllocation.MaxLines"/> lines.</summary>
    public const string TooManyLines = "TooManyLines";

    /// <summary>The <c>rule</c> of a line that names no target or more than one.</summary>
    public const string ExactlyOneTarget = BucketEntryValidator<AddDeposit>.ExactlyOneTarget;

    /// <summary>Creates the rules.</summary>
    public PreviewAllocationValidator()
    {
        RuleFor(query => query.Amount).NotNull();
        RuleFor(query => query.FromBucketId)
            .Must((query, bucketId) => bucketId is null || query.FromUnallocated is null)
            .WithErrorCode(EntryRules.AtMostOneTarget)
            .NotEqual(Guid.Empty);
        RuleFor(query => query.Lines).NotEmpty()
            .Must(lines => lines is null || lines.Count <= PreviewAllocation.MaxLines).WithErrorCode(TooManyLines);
        RuleForEach(query => query.Lines).NotNull()
            .Must(line => line is null || Targets(line.PlanId, line.LoanId, line.BucketId, line.Unallocated, line.LoansOfBucketId) == 1).WithErrorCode(ExactlyOneTarget)
            .ChildRules(line =>
            {
                line.RuleFor(value => value.Amount).NotNull();
                line.RuleFor(value => value.PlanId).NotEqual(Guid.Empty);
                line.RuleFor(value => value.LoanId).NotEqual(Guid.Empty);
                line.RuleFor(value => value.BucketId).NotEqual(Guid.Empty);
                line.RuleFor(value => value.LoansOfBucketId).NotEqual(Guid.Empty);
            });
    }

    /// <summary>How many of a line's five targets are set (the command's lines have no fifth).</summary>
    internal static int Targets(Guid? planId, Guid? loanId, Guid? bucketId, Currency? unallocated, Guid? loansOfBucketId = null) =>
        (planId is null ? 0 : 1) + (loanId is null ? 0 : 1) + (bucketId is null ? 0 : 1) + (unallocated is null ? 0 : 1) + (loansOfBucketId is null ? 0 : 1);
}

/// <summary>
/// Answers <see cref="PreviewAllocation"/> (plan 1b B16) from the replayed state for today: the shared rules
/// (<see cref="AllocationRules"/>, without the sum), a savings source that holds the payment today
/// (<see cref="BudgetErrorCodes.BucketInsufficientFunds"/>, so the owner learns it before confirming), then
/// <see cref="AllocationEngine"/> with each line's cap from the state: a plan's <c>DueNow</c>, a loan's outstanding principal, and each
/// limited bucket's room today (the limit in force today minus <c>NetContributed</c> today, at least zero). Writes nothing.
/// </summary>
public sealed class PreviewAllocationHandler(BudgetStateLoader loader, IClock clock) : IQueryHandler<PreviewAllocation, Result<AllocationPreviewDto>>
{
    /// <inheritdoc />
    public async ValueTask<Result<AllocationPreviewDto>> Handle(PreviewAllocation query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<AllocationPreviewDto>();
        }

        var snapshot = loaded.Value;
        if (snapshot.Settings is not { } settings)
        {
            return Result.Fail<AllocationPreviewDto>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        var state = snapshot.StateAsOf(settings.Today(clock.UtcNow));
        var request = new AllocationRequest(
            query.Amount,
            query.FromBucketId,
            query.FromUnallocated,
            [.. query.Lines.Select(line => new AllocationRequestLine(line.PlanId, line.LoanId, line.BucketId, line.Unallocated, line.Amount, Raise: null, line.LoansOfBucketId))]);
        var checkedAllocation = AllocationRules.Check(request, snapshot, state, requireExactSum: false);
        if (checkedAllocation.IsFailed)
        {
            return checkedAllocation.ToResult<AllocationPreviewDto>();
        }

        var allocation = checkedAllocation.Value;
        if (request.FromABucket && Lacks(allocation.Source, query.Amount, state))
        {
            return Result.Fail<AllocationPreviewDto>(AppError.BusinessRule(
                BudgetErrorCodes.BucketInsufficientFunds, ("date", state.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }

        var proposal = AllocationEngine.Propose(query.Amount, [.. allocation.Lines.Select(line => Input(line, state, query.Amount.Currency))], Rooms(allocation, state));
        return Result.Ok(new AllocationPreviewDto(
            query.Amount,
            [.. query.Lines.Select((line, index) => new AllocationPreviewLineDto(
                line.PlanId, line.LoanId, line.BucketId, line.Unallocated, proposal.Lines[index].Requested, proposal.Lines[index].Proposed,
                proposal.Lines[index].CappedBy is { } cap ? AllocationContractMapping.ToContract(cap) : (ContractCap?)null,
                line.LoansOfBucketId,
                Shares(allocation.Lines[index], proposal.Lines[index].Proposed)))],
            proposal.Remainder));
    }

    // A savings source (Unallocated included, also one not created yet, which holds nothing) without the payment available today; an
    // investment source may go below zero (4.9), so it never lacks.
    private static bool Lacks(Bucket? source, Money payment, BudgetState state) =>
        source is null || (source.Kind == BucketKind.Savings && state.BalanceOf(source.BucketId).Available < payment);

    // What the engine needs of a line: its own cap from the state and the bucket whose room it uses (none for a loan line). A line to
    // all loans of a lender is one loan line capped at their total outstanding (zero when it has none); its proposal is shared out
    // afterwards (Shares), so the split stays proportional whatever binds.
    private static AllocationLineInput Input(CheckedAllocationLine line, BudgetState state, Currency currency) =>
        line.Plan is { } plan ? AllocationLineInput.ForPlan(line.Request.Amount, state.StandingOf(plan).DueNow, plan.BucketId)
        : line.Loan is { } loan ? AllocationLineInput.ForLoan(line.Request.Amount, loan.Outstanding)
        : line.LenderLoans is { } lenderLoans ? AllocationLineInput.ForLoan(line.Request.Amount, lenderLoans.Aggregate(Money.Zero(currency), (total, open) => total + open.Outstanding))
        : AllocationLineInput.ForBucket(line.Request.Amount, line.Bucket?.BucketId);

    // The share of each open loan of a lender line (largest outstanding first), or null for any other line.
    private static IReadOnlyList<AllocationPreviewLoanDto>? Shares(CheckedAllocationLine line, Money proposed) =>
        line.LenderLoans is not { } open
            ? null
            : open.Count == 0
                ? []
                : [.. ProportionalRepayment.Distribute(proposed, [.. open.Select(loan => new LoanBalance(loan.LoanId, loan.Outstanding))])
                    .Select(share => new AllocationPreviewLoanDto(share.LoanId.Value, share.Amount))];

    // The room today of each limited bucket a plan or bucket line names: the limit in force today minus NetContributed today, at least zero.
    private static Dictionary<BucketId, Money> Rooms(CheckedAllocation allocation, BudgetState state)
    {
        var rooms = new Dictionary<BucketId, Money>();
        foreach (var bucket in allocation.Lines.Where(line => line.Loan is null).Select(line => line.Bucket).OfType<Bucket>())
        {
            if (!rooms.ContainsKey(bucket.BucketId) && state.LimitOn(bucket.BucketId, state.Today) is { } limit)
            {
                var room = limit - state.BalanceOf(bucket.BucketId).NetContributed;
                rooms[bucket.BucketId] = room.Amount > 0m ? room : Money.Zero(limit.Currency);
            }
        }

        return rooms;
    }
}
