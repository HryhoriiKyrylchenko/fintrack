using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FluentResults;
using FluentValidation;
using FluentValidation.Results;
using Mediator;

namespace FinTrack.Budget.Application.Allocations;

/// <summary>
/// One payment split across plans, loans and buckets as the owner confirmed it (<c>POST /api/v1/allocations</c>, ARCHITECTURE 4.7,
/// plan 1b B15, B16). No entry type of its own: from outside, a plan line is a <see cref="Deposit"/> to the plan's bucket linked to the
/// plan, a bucket or <c>Unallocated</c> line a <see cref="Deposit"/>, a loan line a <see cref="Repayment"/> without a source; from a
/// bucket, <see cref="Transfer"/>s of the same amount on both sides without a fee (plan lines linked to the plan) and
/// <see cref="Repayment"/>s from it. The entries are in the order of the lines, each line's raise (a <see cref="LimitChanged"/> dated
/// like the payment) right after it, all under <paramref name="GroupId"/> in one commit through <see cref="JournalWriter"/>: a repeat
/// of the whole group first, then the rules shared with the preview (<see cref="AllocationRules"/>, with the exact sum), the entries'
/// own rules, and invariants 4 and 1, the limit and invariant 6 on the replay with every new entry. Nothing is capped here: a plan line
/// above the due is a prepayment, and a journal that changed since the preview is refused, never written differently.
/// </summary>
/// <param name="GroupId">The group of every entry, a version 7 UUID from the client; required, also for one line.</param>
/// <param name="Amount">The payment; the lines sum exactly to it.</param>
/// <param name="OccurredOn">The business date of every entry.</param>
/// <param name="Lines">The confirmed lines, in order.</param>
/// <param name="FromBucketId">The source bucket, or <c>null</c>.</param>
/// <param name="FromUnallocated">The currency of the source <c>Unallocated</c> bucket, or <c>null</c>; with neither, new money from outside.</param>
/// <param name="Note">An optional note, copied to every money entry.</param>
/// <param name="Tags">Tags, possibly none, copied to every money entry.</param>
public sealed record AllocatePayment(
    Guid GroupId,
    Money Amount,
    DateOnly OccurredOn,
    IReadOnlyList<AllocationLine> Lines,
    Guid? FromBucketId,
    Currency? FromUnallocated,
    string? Note,
    IReadOnlyList<string> Tags) : ICommand<Result>, ILedgerCommand
{
    /// <summary>The entries' IDs in the order they are written: each line's, then its raise's.</summary>
    public IReadOnlyList<Guid> EntryIds() =>
        [.. Lines.SelectMany(line => line.RaiseLimit is { } raise ? new[] { line.Id, raise.Id } : [line.Id])];
}

/// <summary>One confirmed line of <see cref="AllocatePayment"/>: exactly one target.</summary>
/// <param name="Id">The line's entry ID, a version 7 UUID from the client.</param>
/// <param name="Amount">Above zero, in the payment's currency.</param>
/// <param name="PlanId">A plan, or <c>null</c>.</param>
/// <param name="LoanId">A loan, or <c>null</c>.</param>
/// <param name="BucketId">A bucket, or <c>null</c>.</param>
/// <param name="Unallocated">The currency of the receiving <c>Unallocated</c> bucket, or <c>null</c>.</param>
/// <param name="RaiseLimit">The confirmed raise of the receiving bucket's limit (a plan or bucket line only), or <c>null</c>.</param>
public sealed record AllocationLine(Guid Id, Money Amount, Guid? PlanId, Guid? LoanId, Guid? BucketId, Currency? Unallocated, RaiseLimit? RaiseLimit = null);

/// <summary>
/// Shape checks: a group ID; the amount; at most one source; 1 to 50 lines, each with an ID, an amount and exactly one target; a raise
/// only on a plan or bucket line, with an ID and a limit, at most one per bucket line's bucket; every ID of the command different; note and
/// tags. Everything that needs the state, and the sum and duplicates (from the request, but among the rules, plan 1b B16), is the
/// handler's.
/// </summary>
public sealed class AllocatePaymentValidator : AbstractValidator<AllocatePayment>
{
    /// <summary>The <c>rule</c> of a raise on a loan or <c>Unallocated</c> line.</summary>
    public const string RaiseOnPlanOrBucket = "RaiseOnPlanOrBucket";

    /// <summary>The <c>rule</c> of a second raise for one bucket, at <c>lines[i].raiseLimit</c> (here for bucket lines; the rules also see a plan line's bucket).</summary>
    public const string OneRaisePerBucket = "OneRaisePerBucket";

    /// <summary>Creates the rules.</summary>
    public AllocatePaymentValidator()
    {
        RuleFor(command => command.GroupId).NotEmpty();
        RuleFor(command => command.Amount).NotNull();
        RuleFor(command => command.FromBucketId)
            .Must((command, bucketId) => bucketId is null || command.FromUnallocated is null)
            .WithErrorCode(EntryRules.AtMostOneTarget)
            .NotEqual(Guid.Empty);
        RuleFor(command => command.Lines).NotEmpty()
            .Must(lines => lines is null || lines.Count <= Contracts.V1.Allocations.PreviewAllocation.MaxLines).WithErrorCode(PreviewAllocationValidator.TooManyLines)
            .Must((command, lines) => lines is null || lines.Any(line => line is null) || DistinctIds(command)).WithErrorCode(RaiseLimit.DistinctIds);
        RuleForEach(command => command.Lines).NotNull()
            .Must(line => line is null || PreviewAllocationValidator.Targets(line.PlanId, line.LoanId, line.BucketId, line.Unallocated) == 1)
            .WithErrorCode(PreviewAllocationValidator.ExactlyOneTarget)
            .ChildRules(line =>
            {
                line.RuleFor(value => value.Id).NotEmpty();
                line.RuleFor(value => value.Amount).NotNull();
                line.RuleFor(value => value.PlanId).NotEqual(Guid.Empty);
                line.RuleFor(value => value.LoanId).NotEqual(Guid.Empty);
                line.RuleFor(value => value.BucketId).NotEqual(Guid.Empty);
                line.RuleFor(value => value.RaiseLimit)
                    .Must((value, raise) => raise is null || value.PlanId is not null || value.BucketId is not null).WithErrorCode(RaiseOnPlanOrBucket);
                line.When(value => value.RaiseLimit is not null, () =>
                {
                    line.RuleFor(value => value.RaiseLimit!.Id).NotEmpty();
                    line.RuleFor(value => value.RaiseLimit!.Limit).NotNull();
                });
            });
        RuleForEach(command => command.Lines).Custom((line, context) =>
        {
            if (line is not null && RaisedBefore(context.InstanceToValidate, line))
            {
                context.AddFailure(new ValidationFailure($"{context.PropertyPath}.RaiseLimit", "A bucket has one raise.") { ErrorCode = OneRaisePerBucket });
            }
        });
        RuleFor(command => command.Note).EntryNote();
        RuleFor(command => command.Tags).EntryTags();
        RuleForEach(command => command.Tags).EntryTag();
    }

    // The group's, the lines' and the raises' IDs: all different.
    private static bool DistinctIds(AllocatePayment command)
    {
        List<Guid> ids = [command.GroupId, .. command.EntryIds()];
        return ids.Distinct().Count() == ids.Count;
    }

    // A bucket line with a raise whose bucket an earlier bucket line with a raise names too (plan lines are the rules': their bucket
    // needs the state).
    private static bool RaisedBefore(AllocatePayment command, AllocationLine line) =>
        line.RaiseLimit is not null && line.BucketId is { } bucket
        && command.Lines.TakeWhile(other => !ReferenceEquals(other, line)).Any(other => other?.RaiseLimit is not null && other.BucketId == bucket);
}

/// <summary>Builds the entries of <see cref="AllocatePayment"/> and writes them through <see cref="JournalWriter"/> with the shared rules.</summary>
public sealed class AllocatePaymentHandler(JournalWriter writer) : ICommandHandler<AllocatePayment, Result>
{
    /// <inheritdoc />
    public ValueTask<Result> Handle(AllocatePayment command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var request = new AllocationRequest(
            command.Amount,
            command.FromBucketId,
            command.FromUnallocated,
            [.. command.Lines.Select(line => new AllocationRequestLine(line.PlanId, line.LoanId, line.BucketId, line.Unallocated, line.Amount, line.RaiseLimit))]);
        return writer.WriteAsync(
            command.EntryIds(),
            command.GroupId,
            context =>
            {
                var rules = AllocationRules.Check(request, context.State, context.Balances, requireExactSum: true).ToResult();

                // The entries are built from the request alone wherever they can be, so a repeat is recognised after its plan, loan or
                // bucket changed. Building fails only for a bucket or plan the owner never had, which no stored command can name: the
                // rules have failed then, and their first failure is the answer.
                return Build(command, context) is { } entries
                    ? Result.Ok(new JournalDraft(entries, rules))
                    : rules.IsFailed
                        ? rules.ToResult<JournalDraft>()
                        : throw new InvalidOperationException("An allocation that passed the rules could not be built.");
            },
            cancellationToken);
    }

    // The entries in the order of EntryIds, or null when a named bucket or plan was never the owner's.
    private static List<Result<JournalEntry>>? Build(AllocatePayment command, JournalWriteContext context)
    {
        Bucket? source = null;
        if (command.FromBucketId is not null || command.FromUnallocated is not null)
        {
            var resolved = context.ResolveTarget(command.FromBucketId, command.FromUnallocated);
            if (resolved.IsFailed)
            {
                return null;
            }

            source = resolved.Value;
        }

        var info = new EntryInfo(command.Note, command.Tags, EntrySource.Manual, context.GroupId);
        var ids = context.EntryIds;
        var next = 0;
        var entries = new List<Result<JournalEntry>>(ids.Count);
        foreach (var line in command.Lines)
        {
            var id = ids[next++];
            if (line.LoanId is { } loanId)
            {
                entries.Add(Repayment.Create(id, context.Owner, LoanId.From(loanId), line.Amount, source?.BucketId, command.OccurredOn, context.Today, info, context.Now)
                    .Map(entry => (JournalEntry)entry));
                continue;
            }

            var receiving = Receiving(line, context);
            if (receiving is null)
            {
                return null;
            }

            PlanId? plan = line.PlanId is { } planId ? PlanId.From(planId) : null;
            entries.Add(source is null
                ? Deposit.Create(id, context.Owner, receiving.BucketId, line.Amount, command.OccurredOn, context.Today, info, context.Now, plan)
                    .Map(entry => (JournalEntry)entry)
                : Transfer.Create(id, context.Owner, source.BucketId, receiving.BucketId, line.Amount, line.Amount, null, command.OccurredOn, context.Today, info, context.Now, plan)
                    .Map(entry => (JournalEntry)entry));

            if (line.RaiseLimit is { } raise)
            {
                entries.Add(raise.Draft(context, ids[next++], receiving, command.OccurredOn).Entry);
            }
        }

        return entries;
    }

    // The bucket a plan, bucket or Unallocated line pays into: the bucket of the plan's creation (reversed or not, so a repeat is
    // recognised), the named bucket, or Unallocated of the currency (created when missing); null when the owner never had it.
    private static Bucket? Receiving(AllocationLine line, JournalWriteContext context)
    {
        if (line.PlanId is { } planId)
        {
            return context.State.FindEntry(planId) is PlanCreated created ? context.State.FindBucket(created.BucketId.Value) : null;
        }

        var resolved = context.ResolveTarget(line.BucketId, line.Unallocated);
        return resolved.IsSuccess ? resolved.Value : null;
    }
}
