using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using FluentValidation;
using Mediator;
using ContractPauseMode = FinTrack.Budget.Contracts.V1.Plans.PauseMode;

namespace FinTrack.Budget.Application.Plans;

/// <summary>
/// New values for several pauses at once (<c>POST /api/v1/plans/pauses/changes</c>, plan 2 C12): one <c>PlanPauseChanged</c> per line,
/// in the order of the lines, all under <paramref name="GroupId"/> in one commit through <see cref="JournalWriter"/>; each entry's ID is
/// its line's <c>Id</c>. A line does exactly what <see cref="ChangePlanPause"/> does (resuming is a change that sets <c>To</c>); the
/// months and the mode are per line. All or nothing, with the first refused plan named by the <c>planId</c> parameter. In the writer's
/// order: a repeat of the whole group (nothing written; the same IDs with other content, a part of a stored group and new lines under a
/// stored group are <see cref="BudgetErrorCodes.EntryIdReused"/>); for each line in order the rules of <see cref="ChangePlanPause"/>
/// (<see cref="BudgetErrorCodes.PlanNotFound"/>, <see cref="BudgetErrorCodes.PlanPauseNotFound"/> 404; <see cref="BudgetErrorCodes.BucketArchived"/>,
/// <see cref="BudgetErrorCodes.PlanPauseOverlaps"/> 422, a pause held against the plan's other pauses with the request's other lines
/// applied), each with <c>planId</c>; the entries' own rules, line by line (<see cref="BudgetErrorCodes.PlanMonthsInvalid"/> with
/// <c>planId</c>, <see cref="BudgetErrorCodes.EntryDateInFuture"/> shared and without); and invariant 6
/// (<see cref="BudgetErrorCodes.PlanPastPeriodChanged"/> with <c>month</c> and the <c>planId</c> of the first change that alone changes
/// a past month, or of the first line when only all together do).
/// </summary>
/// <param name="GroupId">The group of every entry, a version 7 UUID from the client.</param>
/// <param name="OccurredOn">The day the owner made the changes.</param>
/// <param name="Lines">The pauses and their new values, in order.</param>
/// <param name="Note">An optional note, copied to every entry.</param>
/// <param name="Tags">Tags, possibly none, copied to every entry.</param>
public sealed record ChangePlanPauses(
    Guid GroupId,
    DateOnly OccurredOn,
    IReadOnlyList<ChangePlanPausesLine> Lines,
    string? Note,
    IReadOnlyList<string> Tags) : ICommand<Result>, ILedgerCommand;

/// <summary>One pause's new values in <see cref="ChangePlanPauses"/>.</summary>
/// <param name="Id">The entry's ID, a version 7 UUID from the client.</param>
/// <param name="PlanId">The plan the pause belongs to.</param>
/// <param name="PauseId">The pause: its <c>PlanPaused</c> entry's ID.</param>
/// <param name="From">The first paused month.</param>
/// <param name="Mode">Shift or skip.</param>
/// <param name="To">The last paused month, or <c>null</c> until changed.</param>
public sealed record ChangePlanPausesLine(Guid Id, Guid PlanId, Guid PauseId, YearMonth From, ContractPauseMode Mode, YearMonth? To);

/// <summary>
/// Shape checks: a group ID; 1 to 50 lines (rule <see cref="PreviewAllocationValidator.TooManyLines"/>); every ID of the command
/// different, the group's included (rule <see cref="RaiseLimit.DistinctIds"/> at <c>lines</c>); each pause once (rule
/// <see cref="DistinctPauses"/> at <c>lines</c>: which change wins would depend on the order; two pauses of one plan are allowed); each
/// line with an entry, a plan and a pause ID and a defined mode; note and tags.
/// </summary>
public sealed class ChangePlanPausesValidator : AbstractValidator<ChangePlanPauses>
{
    /// <summary>The <c>rule</c> of one pause named on two lines, at <c>lines</c>.</summary>
    public const string DistinctPauses = "DistinctPauses";

    /// <summary>Creates the rules.</summary>
    public ChangePlanPausesValidator()
    {
        RuleFor(command => command.GroupId).NotEmpty();
        RuleFor(command => command.Lines).NotEmpty()
            .Must(lines => lines is null || lines.Count <= Contracts.V1.Plans.ChangePlanPausesRequest.MaxLines).WithErrorCode(PreviewAllocationValidator.TooManyLines)
            .Must((command, lines) => lines is null || lines.Any(line => line is null) || DistinctIds(command)).WithErrorCode(RaiseLimit.DistinctIds)
            .Must(lines => lines is null || lines.Any(line => line is null) || lines.Select(line => line.PauseId).Distinct().Count() == lines.Count)
            .WithErrorCode(DistinctPauses);
        RuleForEach(command => command.Lines).NotNull().ChildRules(line =>
        {
            line.RuleFor(value => value.Id).NotEmpty();
            line.RuleFor(value => value.PlanId).NotEmpty();
            line.RuleFor(value => value.PauseId).NotEmpty();
            line.RuleFor(value => value.Mode).IsInEnum();
        });
        RuleFor(command => command.Note).EntryNote();
        RuleFor(command => command.Tags).EntryTags();
        RuleForEach(command => command.Tags).EntryTag();
    }

    // The group's and the entries' IDs: all different.
    private static bool DistinctIds(ChangePlanPauses command)
    {
        List<Guid> ids = [command.GroupId, .. command.Lines.Select(line => line.Id)];
        return ids.Distinct().Count() == ids.Count;
    }
}

/// <summary>Builds one <see cref="PlanPauseChanged"/> per line and writes them through <see cref="JournalWriter"/>, whose replay holds them to invariant 6.</summary>
public sealed class ChangePlanPausesHandler(JournalWriter writer) : ICommandHandler<ChangePlanPauses, Result>
{
    /// <inheritdoc />
    public ValueTask<Result> Handle(ChangePlanPauses command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return writer.WriteAsync(
            [.. command.Lines.Select(line => line.Id)],
            command.GroupId,
            context =>
            {
                // Built from the request alone, so a repeat is recognised after a plan changed (invariant 13); the plans and pauses are
                // checked among the rules.
                var info = new EntryInfo(command.Note, command.Tags, EntrySource.Manual, context.GroupId);
                var entries = new List<Result<JournalEntry>>(command.Lines.Count);
                var parameters = new List<IReadOnlyList<(string Name, object Value)>?>(command.Lines.Count);
                var rules = Result.Ok();
                for (var index = 0; index < command.Lines.Count; index++)
                {
                    var line = command.Lines[index];
                    var created = PlanPauseChanged.Create(
                            context.EntryIds[index], context.Owner, PauseId.From(line.PauseId), line.From, line.To, PlanContractMapping.ToDomain(line.Mode),
                            command.OccurredOn, context.Today, info, context.Now)
                        .Map(changed => (JournalEntry)changed);

                    // The line's own months are the line's; a date in the future is shared and names no plan.
                    entries.Add(created.IsSuccess
                        ? created
                        : Result.Fail<JournalEntry>(created.Errors.Select(error =>
                            error is AppError { Code: BudgetErrorCodes.PlanMonthsInvalid } ? PlanRules.WithPlan(error, line.PlanId) : error)));
                    parameters.Add([PlanRules.PlanParameter(line.PlanId)]);

                    if (rules.IsSuccess)
                    {
                        rules = PlanRules.WithPlan(CheckLine(command, line, context), line.PlanId);
                    }
                }

                return Result.Ok(new JournalDraft(entries, rules, parameters));
            },
            cancellationToken);
    }

    // The plan and its bucket, the pause of that plan, and the new months against the plan's other pauses, each as the request leaves it
    // (a pause named by another line of the request has that line's values).
    private static Result CheckLine(ChangePlanPauses command, ChangePlanPausesLine line, JournalWriteContext context)
    {
        var found = PlanRules.FindChangeable(PlanId.From(line.PlanId), context.State, context.Balances);
        if (found.IsFailed)
        {
            return found.ToResult();
        }

        var pauseId = PauseId.From(line.PauseId);
        if (found.Value.Pauses.All(pause => pause.PauseId != pauseId))
        {
            return Result.Fail(AppError.NotFound(BudgetErrorCodes.PlanPauseNotFound));
        }

        var changed = Applied(line);
        var others = found.Value.Pauses
            .Where(pause => pause.PauseId != pauseId)
            .Select(pause => command.Lines.FirstOrDefault(other => other.PlanId == line.PlanId && other.PauseId == pause.PauseId.Value) is { } replacing
                ? Applied(replacing)
                : pause);
        return others.Any(other => other.Overlaps(changed))
            ? Result.Fail(AppError.BusinessRule(BudgetErrorCodes.PlanPauseOverlaps))
            : Result.Ok();
    }

    private static PlanPause Applied(ChangePlanPausesLine line) =>
        new(PauseId.From(line.PauseId), line.From, line.To, PlanContractMapping.ToDomain(line.Mode));
}
