using System.Globalization;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Allocations;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using FluentValidation;
using Mediator;
using ContractCap = FinTrack.Budget.Contracts.V1.Allocations.AllocationCap;

namespace FinTrack.Budget.Application.Allocations;

/// <summary>Shape checks of <see cref="PreviewAllocation"/>: the amount, a known mode, at most one source, 1 to 50 lines (none is allowed in <see cref="AllocationMode.Automatic"/>), each with one of five targets and an amount.</summary>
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
        RuleFor(query => query.Mode).IsInEnum();
        RuleFor(query => query.Lines).NotEmpty().When(query => query.Mode != AllocationMode.Automatic);
        RuleFor(query => query.Lines).NotNull().When(query => query.Mode == AllocationMode.Automatic);
        RuleFor(query => query.Lines)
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
/// <remarks>
/// In <see cref="AllocationMode.Automatic"/> (plan 2 C15) the engine first fills the owner's lines alone; <see cref="AllocationPlanner"/>
/// splits what they leave of the payment and of the rooms over the plans and loans the owner did not fix; and the engine then runs over the
/// owner's and the planned lines together, which gives the answer. In both modes <see cref="RemainderPreselection"/> says where the owner's
/// policy would put the remainder, unless the planner asks. Money may go to every active bucket in the payment's currency except the source;
/// a priority is compared by value only, and a bucket's kind or role plays no part.
/// </remarks>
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

        var receivers = Receivers(snapshot, allocation.Source, query.Amount.Currency);
        var rooms = Rooms(receivers, state);
        List<AllocationLineInput> inputs = [.. allocation.Lines.Select(line => Input(line, state, query.Amount.Currency))];
        var planned = query.Mode == AllocationMode.Automatic
            ? Plan(allocation, inputs, receivers, rooms, state, query.Amount)
            : new PlannedAllocation([], Ask: null);
        inputs.AddRange(planned.Lines.Select(line => Input(line, state)));

        var proposal = AllocationEngine.Propose(query.Amount, inputs, rooms);
        List<AllocationPreviewLineDto> lines =
        [
            .. query.Lines.Select((line, index) => new AllocationPreviewLineDto(
                line.PlanId, line.LoanId, line.BucketId, line.Unallocated, proposal.Lines[index].Requested, proposal.Lines[index].Proposed,
                Cap(proposal.Lines[index]),
                line.LoansOfBucketId,
                Shares(allocation.Lines[index], proposal.Lines[index].Proposed))),
            .. planned.Lines.Zip(proposal.Lines.Skip(query.Lines.Count), (line, filled) => new AllocationPreviewLineDto(
                line.PlanId?.Value, line.LoanId?.Value, BucketId: null, Unallocated: null, filled.Requested, filled.Proposed, Cap(filled))),
        ];

        var preselected = planned.Ask is null
            ? RemainderPreselection.Choose(
                settings.RemainderPolicy, proposal.Remainder, RemainderBuckets(receivers, RoomsAfter(rooms, inputs, proposal), lines, state, settings.RemainderPolicy == RemainderPolicy.Prepay), LoansAfter(lines, receivers, state))
            : null;
        return Result.Ok(new AllocationPreviewDto(
            query.Amount,
            lines,
            proposal.Remainder,
            planned.Ask is { } ask ? AllocationContractMapping.ToContract(ask) : null,
            preselected is null ? null : AllocationContractMapping.ToContract(preselected)));
    }

    // The buckets that may receive money without a line of the owner's: active, in the payment's currency, not the source.
    private static List<Bucket> Receivers(BudgetSnapshot snapshot, Bucket? source, Currency currency) =>
        [.. snapshot.Buckets.Where(bucket => bucket.Status == BucketStatus.Active && bucket.Currency == currency && bucket.Id != source?.Id)];

    // The planner's lines for what the owner's lines leave. A plan or loan that one of them names is the owner's: no demand.
    private static PlannedAllocation Plan(
        CheckedAllocation allocation, List<AllocationLineInput> inputs, List<Bucket> receivers, Dictionary<BucketId, Money> rooms, BudgetState state, Money payment)
    {
        var filled = AllocationEngine.Propose(payment, inputs, rooms);
        var priorities = receivers.Where(bucket => bucket.Priority is not null).ToDictionary(bucket => bucket.BucketId, bucket => bucket.Priority!.Value);
        var fixedPlans = allocation.Lines.Select(line => line.Plan).OfType<Plan>().Select(plan => plan.PlanId).ToHashSet();
        var fixedLoans = allocation.Lines.SelectMany(line => line.LenderLoans ?? (line.Loan is { } loan ? [loan] : [])).Select(loan => loan.LoanId).ToHashSet();

        return AllocationPlanner.Plan(
            filled.Remainder,
            [.. state.Plans
                .Where(plan => priorities.ContainsKey(plan.BucketId) && !fixedPlans.Contains(plan.PlanId))
                .Select(plan => Demand(plan, priorities[plan.BucketId], state.StandingOf(plan)))],
            [.. state.Loans
                .Where(loan => loan.Status == LoanStatus.Open && priorities.ContainsKey(loan.LenderBucketId) && !fixedLoans.Contains(loan.LoanId))
                .Select(loan => new LoanDemand(loan.LoanId, loan.LenderBucketId, priorities[loan.LenderBucketId], loan.Outstanding))],
            RoomsAfter(rooms, inputs, filled),
            PreviewAllocation.MaxLines - allocation.Lines.Count);
    }

    private static PlanDemand Demand(Plan plan, int priority, PlanStanding standing) =>
        new(plan.PlanId, plan.BucketId, priority, standing.DueNow, standing.Shortfall, standing.ShortfallSince);

    // What the lines leave of each room.
    private static Dictionary<BucketId, Money> RoomsAfter(Dictionary<BucketId, Money> rooms, List<AllocationLineInput> inputs, AllocationProposal proposal)
    {
        var left = new Dictionary<BucketId, Money>(rooms);
        foreach (var (input, line) in inputs.Zip(proposal.Lines))
        {
            if (input.Bucket is { } bucket && left.TryGetValue(bucket, out var room))
            {
                left[bucket] = room - line.Proposed;
            }
        }

        return left;
    }

    // The buckets with a priority, each with the room the lines leave and, only when asked for, its oldest plan that can still be prepaid.
    private static List<RemainderBucket> RemainderBuckets(
        List<Bucket> receivers, Dictionary<BucketId, Money> roomsLeft, List<AllocationPreviewLineDto> lines, BudgetState state, bool withPlans) =>
    [
        .. receivers.Where(bucket => bucket.Priority is not null).Select(bucket => new RemainderBucket(
            bucket.BucketId,
            bucket.Priority!.Value,
            roomsLeft.GetValueOrDefault(bucket.BucketId),
            !withPlans ? null : state.Plans.Where(plan => plan.BucketId == bucket.BucketId).Select(plan => Prepayable(plan, lines, state)).FirstOrDefault(plan => plan is not null))),
    ];

    // The plan with what the lines leave to settle through its end, or null when it accrues nothing later or is paid through its end.
    private static PrepayablePlan? Prepayable(Plan plan, List<AllocationPreviewLineDto> lines, BudgetState state)
    {
        if (!PlanSchedule.AccruesAfter(plan, state.CurrentMonth))
        {
            return null;
        }

        var left = PlanSchedule.LeftToSettle(plan, state.CurrentMonth);
        if (left is not null && lines.Find(line => line.PlanId == plan.PlanId.Value) is { } line)
        {
            left -= line.Proposed;
        }

        return left is { Amount: <= 0m } ? null : new PrepayablePlan(plan.PlanId, left);
    }

    // The loans lent by a receiving bucket, with or without a priority, oldest first, each with what the lines leave of it.
    private static List<LoanBalance> LoansAfter(List<AllocationPreviewLineDto> lines, List<Bucket> receivers, BudgetState state)
    {
        var lenders = receivers.Select(bucket => bucket.BucketId).ToHashSet();
        var repaid = lines.Where(line => line.LoanId is not null).Select(line => (Loan: line.LoanId!.Value, line.Proposed))
            .Concat(lines.SelectMany(line => line.Loans ?? []).Select(share => (Loan: share.LoanId, share.Proposed)))
            .ToDictionary(line => line.Loan, line => line.Proposed);
        return
        [
            .. state.Loans.Where(loan => lenders.Contains(loan.LenderBucketId))
                .Select(loan => new LoanBalance(loan.LoanId, repaid.TryGetValue(loan.LoanId.Value, out var amount) ? loan.Outstanding - amount : loan.Outstanding)),
        ];
    }

    private static ContractCap? Cap(ProposedAllocationLine line) =>
        line.CappedBy is { } cap ? AllocationContractMapping.ToContract(cap) : null;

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

    // A planned line has the caps of the owner's own line to the same target.
    private static AllocationLineInput Input(PlannedLine line, BudgetState state) =>
        line.PlanId is { } planId
            ? AllocationLineInput.ForPlan(line.Amount, state.StandingOf(state.FindPlan(planId)!).DueNow, line.BucketId)
            : AllocationLineInput.ForLoan(line.Amount, state.FindLoan(line.LoanId!.Value)!.Outstanding);

    // The share of each open loan of a lender line (largest outstanding first), or null for any other line.
    private static IReadOnlyList<AllocationPreviewLoanDto>? Shares(CheckedAllocationLine line, Money proposed) =>
        line.LenderLoans is not { } open
            ? null
            : open.Count == 0
                ? []
                : [.. ProportionalRepayment.Distribute(proposed, [.. open.Select(loan => new LoanBalance(loan.LoanId, loan.Outstanding))])
                    .Select(share => new AllocationPreviewLoanDto(share.LoanId.Value, share.Amount))];

    // The room today of each limited bucket that may receive money (every bucket a plan or bucket line names is one): the limit in force
    // today minus NetContributed today, at least zero.
    private static Dictionary<BucketId, Money> Rooms(List<Bucket> receivers, BudgetState state)
    {
        var rooms = new Dictionary<BucketId, Money>();
        foreach (var bucket in receivers)
        {
            if (state.LimitOn(bucket.BucketId, state.Today) is { } limit)
            {
                var room = limit - state.BalanceOf(bucket.BucketId).NetContributed;
                rooms[bucket.BucketId] = room.Amount > 0m ? room : Money.Zero(limit.Currency);
            }
        }

        return rooms;
    }
}
