using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Application.Allocations;

/// <summary>An allocation as the rules see it: the payment, its source and the lines (plan 1b B16), from the preview or the command.</summary>
/// <param name="Amount">The payment.</param>
/// <param name="FromBucketId">The source bucket, or <c>null</c>.</param>
/// <param name="FromUnallocated">The currency of the source <c>Unallocated</c> bucket, or <c>null</c>; with neither, new money from outside.</param>
/// <param name="Lines">The lines, in order.</param>
internal sealed record AllocationRequest(Money Amount, Guid? FromBucketId, Currency? FromUnallocated, IReadOnlyList<AllocationRequestLine> Lines)
{
    /// <summary>Whether the payment comes from a bucket (an <c>Unallocated</c> one included) rather than from outside.</summary>
    public bool FromABucket => FromBucketId is not null || FromUnallocated is not null;
}

/// <summary>
/// One line: exactly one target (the validators require it), the amount and, for the command, an optional raise. The fifth target,
/// <paramref name="LoansOfBucketId"/> (plan 2 C13: all open loans of one lender), is the preview's only; the command passes none.
/// </summary>
internal sealed record AllocationRequestLine(
    Guid? PlanId,
    Guid? LoanId,
    Guid? BucketId,
    Currency? Unallocated,
    Money Amount,
    RaiseLimit? Raise,
    Guid? LoansOfBucketId = null);

/// <summary>An allocation that passed the rules, with what each line names.</summary>
/// <param name="Source">The source bucket; <c>null</c> from outside, or for an <c>Unallocated</c> source not created yet (it holds nothing).</param>
/// <param name="Lines">One per line, in order.</param>
internal sealed record CheckedAllocation(Bucket? Source, IReadOnlyList<CheckedAllocationLine> Lines);

/// <summary>A line that passed the rules.</summary>
/// <param name="Request">The line as asked.</param>
/// <param name="Plan">The plan of a plan line.</param>
/// <param name="Loan">The loan of a loan line.</param>
/// <param name="Bucket">The bucket that receives the money: the plan's, the line's, or <c>Unallocated</c> (<c>null</c> when not created yet, and for a loan line or a line to all loans of a lender).</param>
/// <param name="LenderLoans">For a line to all loans of a lender: its open loans today, in the order of <see cref="BudgetState.Loans"/> (possibly none); otherwise <c>null</c>.</param>
internal sealed record CheckedAllocationLine(AllocationRequestLine Request, Plan? Plan, Loan? Loan, Bucket? Bucket, IReadOnlyList<Loan>? LenderLoans = null);

/// <summary>
/// The rules of an allocation (plan 1b B16) that the preview (<c>PreviewAllocation</c>) and the command (<c>AllocatePayment</c>) share,
/// so the two cannot drift. Existing codes only, apart from <see cref="BudgetErrorCodes.AllocationSumMismatch"/> and
/// <see cref="BudgetErrorCodes.AllocationDuplicateLine"/>, which come from the request alone. The first failure wins, in this order:
/// <list type="number">
/// <item>the payment and every line above zero (<see cref="ErrorCodes.MoneyAmountNotPositive"/>, 400);</item>
/// <item>every line in the payment's currency (<see cref="BudgetErrorCodes.BucketCurrencyMismatch"/>);</item>
/// <item>for the command, the lines summing exactly to the payment (<see cref="BudgetErrorCodes.AllocationSumMismatch"/>, 400);</item>
/// <item>no target named twice (<see cref="BudgetErrorCodes.AllocationDuplicateLine"/>, 400): the same plan, loan or bucket, or one
/// <c>Unallocated</c> bucket, whether named by its currency or by its ID (read from the state, which also tells the Unallocated bucket by ID
/// and the open loans of a lender); a preview line to all loans of a lender (<c>loansOfBucketId</c>) names the lender and each of its open
/// loans, so it collides with a loan line of one of them and with a second line to the same lender;</item>
/// <item>the source: a bucket of the owner (<see cref="BudgetErrorCodes.BucketNotFound"/>), active and in the payment's currency
/// (<see cref="JournalWriteContext.CheckBucket"/>); an <c>Unallocated</c> source in the payment's currency;</item>
/// <item>each line in order: its target (<see cref="BudgetErrorCodes.PlanNotFound"/>, <see cref="BudgetErrorCodes.LoanNotFound"/> and
/// <see cref="BudgetErrorCodes.LoanClosed"/>, <see cref="BudgetErrorCodes.BucketNotFound"/>), the receiving bucket active and in the
/// payment's currency (a loan in the payment's currency), not the source (<see cref="BudgetErrorCodes.TransferSameBucket"/>; a loan line
/// not from its lender, <see cref="BudgetErrorCodes.RepaymentFromLender"/>; a preview line to all loans of a lender: the lender is a bucket
/// of the owner, <see cref="BudgetErrorCodes.BucketNotFound"/>, active and in the payment's currency, <see cref="JournalWriteContext.CheckBucket"/>,
/// and not the source, <see cref="BudgetErrorCodes.RepaymentFromLender"/>; a lender with no open loan is not refused), then its raise (<see cref="LimitRules.CheckTarget"/>, and one
/// raise per receiving bucket: <c>validation.failed</c>, rule <see cref="AllocatePaymentValidator.OneRaisePerBucket"/>).</item>
/// </list>
/// Everything that needs the replay with the new entries (invariants 1 and 4, the limit, invariant 6) is the writer's.
/// </summary>
internal static class AllocationRules
{
    /// <summary>Checks <paramref name="request"/> against the state as of today.</summary>
    /// <param name="request">The allocation.</param>
    /// <param name="snapshot">The loaded journal and buckets.</param>
    /// <param name="state">The state as of today.</param>
    /// <param name="requireExactSum">Whether the lines must sum exactly to the payment (the command; a preview's lines may ask more or less).</param>
    public static Result<CheckedAllocation> Check(AllocationRequest request, BudgetSnapshot snapshot, BudgetState state, bool requireExactSum)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(state);

        var payment = request.Amount;
        if (payment.Amount <= 0m || request.Lines.Any(line => line.Amount.Amount <= 0m))
        {
            return Fail(AppError.Validation(ErrorCodes.MoneyAmountNotPositive));
        }

        if (request.Lines.Any(line => line.Amount.Currency != payment.Currency))
        {
            return Fail(AppError.BusinessRule(BudgetErrorCodes.BucketCurrencyMismatch));
        }

        if (requireExactSum && request.Lines.Aggregate(Money.Zero(payment.Currency), (sum, line) => sum + line.Amount) != payment)
        {
            return Fail(AppError.Validation(BudgetErrorCodes.AllocationSumMismatch));
        }

        var named = new HashSet<string>();
        if (request.Lines.SelectMany(line => TargetKeys(line, snapshot, state)).Any(key => !named.Add(key)))
        {
            return Fail(AppError.Validation(BudgetErrorCodes.AllocationDuplicateLine));
        }

        var source = CheckSource(request, snapshot);
        if (source.IsFailed)
        {
            return source.ToResult<CheckedAllocation>();
        }

        var lines = new List<CheckedAllocationLine>(request.Lines.Count);
        var raised = new HashSet<BucketId>();
        for (var index = 0; index < request.Lines.Count; index++)
        {
            var line = CheckLine(request, request.Lines[index], snapshot, state);
            if (line.IsFailed)
            {
                return line.ToResult<CheckedAllocation>();
            }

            var raise = CheckRaise(line.Value, index, raised);
            if (raise.IsFailed)
            {
                return raise.ToResult<CheckedAllocation>();
            }

            lines.Add(line.Value);
        }

        return Result.Ok(new CheckedAllocation(source.Value, lines));
    }

    // A line's target: a plan, a loan, a bucket, or the Unallocated bucket of a currency, also when a bucket line names it by its ID
    // (an unknown bucket ID stays a bucket of its own; its line fails later with bucket.not_found).
    // A line to all loans of a lender names the lender and each of its open loans, so it collides with a loan line of one of them and
    // with a second line to the same lender.
    private static IEnumerable<string> TargetKeys(AllocationRequestLine line, BudgetSnapshot snapshot, BudgetState state) =>
        line.LoansOfBucketId is { } lender
            ? [$"lender:{lender}", .. OpenLoansOf(state, lender).Select(loan => $"loan:{loan.LoanId}")]
            : [TargetKey(line, snapshot)];

    // The lender's loans open today, in the replay order of their borrows.
    private static List<Loan> OpenLoansOf(BudgetState state, Guid lender) =>
        [.. state.Loans.Where(loan => loan.LenderBucketId.Value == lender && loan.Status == LoanStatus.Open)];

    private static string TargetKey(AllocationRequestLine line, BudgetSnapshot snapshot) =>
        line.PlanId is { } plan ? $"plan:{plan}"
        : line.LoanId is { } loan ? $"loan:{loan}"
        : line.BucketId is { } bucket ? snapshot.FindBucket(bucket) is { SystemRole: BucketSystemRole.Unallocated } named ? $"unallocated:{named.Currency.Code}" : $"bucket:{bucket}"
        : $"unallocated:{line.Unallocated?.Code ?? throw new InvalidOperationException("A line names exactly one target; the validators require it.")}";

    // The source: none (from outside), a bucket of the owner, active and in the payment's currency, or the Unallocated bucket of the
    // payment's currency (null while it does not exist).
    private static Result<Bucket?> CheckSource(AllocationRequest request, BudgetSnapshot snapshot)
    {
        if (request.FromBucketId is { } id)
        {
            if (snapshot.FindBucket(id) is not { } bucket)
            {
                return Result.Fail<Bucket?>(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
            }

            var rules = JournalWriteContext.CheckBucket(bucket, request.Amount);
            return rules.IsFailed ? rules.ToResult<Bucket?>() : Result.Ok<Bucket?>(bucket);
        }

        if (request.FromUnallocated is { } currency)
        {
            return currency != request.Amount.Currency
                ? Result.Fail<Bucket?>(AppError.BusinessRule(BudgetErrorCodes.BucketCurrencyMismatch))
                : Result.Ok(snapshot.FindUnallocated(currency));
        }

        return Result.Ok<Bucket?>(null);
    }

    private static Result<CheckedAllocationLine> CheckLine(AllocationRequest request, AllocationRequestLine line, BudgetSnapshot snapshot, BudgetState state)
    {
        if (line.PlanId is { } planId)
        {
            if (state.FindPlan(PlanId.From(planId)) is not { } plan)
            {
                return Result.Fail<CheckedAllocationLine>(AppError.NotFound(BudgetErrorCodes.PlanNotFound));
            }

            var bucket = snapshot.FindBucket(plan.BucketId.Value)
                ?? throw new InvalidOperationException($"Plan {planId} saves into bucket {plan.BucketId}, which the owner does not have.");
            return Receiving(CheckReceiving(request, bucket, line.Amount), new CheckedAllocationLine(line, plan, null, bucket));
        }

        if (line.LoanId is { } loanId)
        {
            return CheckLoan(request, state.FindLoan(LoanId.From(loanId)), line.Amount).Map(loan => new CheckedAllocationLine(line, null, loan, null));
        }

        if (line.LoansOfBucketId is { } lenderId)
        {
            return CheckLender(request, snapshot.FindBucket(lenderId), line.Amount)
                .Map(lender => new CheckedAllocationLine(line, null, null, null, OpenLoansOf(state, lenderId)));
        }

        if (line.BucketId is { } bucketId)
        {
            return snapshot.FindBucket(bucketId) is { } bucket
                ? Receiving(CheckReceiving(request, bucket, line.Amount), new CheckedAllocationLine(line, null, null, bucket))
                : Result.Fail<CheckedAllocationLine>(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        var currency = line.Unallocated ?? throw new InvalidOperationException("A line names exactly one target; the validators require it.");
        if (currency != request.Amount.Currency)
        {
            return Result.Fail<CheckedAllocationLine>(AppError.BusinessRule(BudgetErrorCodes.BucketCurrencyMismatch));
        }

        var unallocated = snapshot.FindUnallocated(currency);
        return request.FromUnallocated == currency || (unallocated is not null && request.FromBucketId == unallocated.Id)
            ? Result.Fail<CheckedAllocationLine>(AppError.BusinessRule(BudgetErrorCodes.TransferSameBucket))
            : Result.Ok(new CheckedAllocationLine(line, null, null, unallocated));
    }

    private static Result<CheckedAllocationLine> Receiving(Result rules, CheckedAllocationLine line) =>
        rules.IsFailed ? rules.ToResult<CheckedAllocationLine>() : Result.Ok(line);

    // A bucket that receives money: active, in the payment's currency, and not the source.
    private static Result CheckReceiving(AllocationRequest request, Bucket bucket, Money amount)
    {
        var rules = JournalWriteContext.CheckBucket(bucket, amount);
        if (rules.IsFailed)
        {
            return rules;
        }

        var isSource = request.FromBucketId == bucket.Id
            || (bucket.SystemRole == BucketSystemRole.Unallocated && request.FromUnallocated == bucket.Currency);
        return isSource ? Result.Fail(AppError.BusinessRule(BudgetErrorCodes.TransferSameBucket)) : Result.Ok();
    }

    // A loan open today, in the payment's currency, not repaid from its own lender (as AddRepayment's rules).
    private static Result<Loan> CheckLoan(AllocationRequest request, Loan? loan, Money amount)
    {
        if (loan is null)
        {
            return Result.Fail<Loan>(AppError.NotFound(BudgetErrorCodes.LoanNotFound));
        }

        if (loan.Status == LoanStatus.Closed)
        {
            return Result.Fail<Loan>(AppError.BusinessRule(BudgetErrorCodes.LoanClosed));
        }

        if (amount.Currency != loan.Principal.Currency)
        {
            return Result.Fail<Loan>(AppError.BusinessRule(BudgetErrorCodes.BucketCurrencyMismatch));
        }

        return request.FromBucketId == loan.LenderBucketId.Value
            ? Result.Fail<Loan>(AppError.BusinessRule(BudgetErrorCodes.RepaymentFromLender))
            : Result.Ok(loan);
    }

    // The lender of a line to all its loans: a bucket of the owner, active and in the payment's currency, not the source. One with no
    // open loan (an investment or Unallocated bucket never lends) is not refused: the line is then capped to zero.
    private static Result<Bucket> CheckLender(AllocationRequest request, Bucket? lender, Money amount)
    {
        if (lender is null)
        {
            return Result.Fail<Bucket>(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        var rules = JournalWriteContext.CheckBucket(lender, amount);
        if (rules.IsFailed)
        {
            return rules.ToResult<Bucket>();
        }

        return request.FromBucketId == lender.Id
            ? Result.Fail<Bucket>(AppError.BusinessRule(BudgetErrorCodes.RepaymentFromLender))
            : Result.Ok(lender);
    }

    // A raise (the command only): on a plan or bucket line (the validator keeps it there), the raise's own rules (as RaiseLimit's), and
    // at most one per receiving bucket, also when a plan line and a bucket line name it in different ways.
    private static Result CheckRaise(CheckedAllocationLine line, int index, HashSet<BucketId> raised)
    {
        if (line.Request.Raise is not { } raise)
        {
            return Result.Ok();
        }

        if (line.Request.Unallocated is not null || line.Bucket is not { } bucket)
        {
            throw new InvalidOperationException("A raise is only on a plan or bucket line; the validator requires it.");
        }

        var rules = LimitRules.CheckTarget(bucket, raise.Limit);
        if (rules.IsFailed)
        {
            return rules;
        }

        return raised.Add(bucket.BucketId)
            ? Result.Ok()
            : Result.Fail(AppError.Validation(ErrorCodes.ValidationFailed, ("field", $"lines[{index}].raiseLimit"), ("rule", AllocatePaymentValidator.OneRaisePerBucket)));
    }

    private static Result<CheckedAllocation> Fail(AppError error) => Result.Fail<CheckedAllocation>(error);
}
