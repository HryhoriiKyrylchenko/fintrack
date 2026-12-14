using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using FluentValidation;
using Mediator;
using ContractPauseMode = FinTrack.Budget.Contracts.V1.Plans.PauseMode;

namespace FinTrack.Budget.Application.Plans;

/// <summary>
/// The same pause of several plans at once (<c>POST /api/v1/plans/pauses</c>, plan 2 C12): one <c>PlanPaused</c> per line, in the order
/// of the lines, all under <paramref name="GroupId"/> in one commit through <see cref="JournalWriter"/>; each pause's ID is its line's
/// <c>PauseId</c>. All or nothing, with the first refused plan named by the <c>planId</c> parameter. In the writer's order: a repeat of
/// the whole group (nothing written; the same IDs with other content, a part of a stored group, new lines under a stored group and a
/// pause ID already used are <see cref="BudgetErrorCodes.EntryIdReused"/>); for each line in order the rules of <see cref="PausePlan"/>
/// (<see cref="BudgetErrorCodes.PlanNotFound"/> 404; <see cref="BudgetErrorCodes.BucketArchived"/>, <see cref="BudgetErrorCodes.PlanEnded"/>,
/// <see cref="BudgetErrorCodes.PlanPauseOverlaps"/> 422), each with <c>planId</c>; the entries' own rules, shared by every line and
/// without <c>planId</c> (<see cref="BudgetErrorCodes.PlanMonthsInvalid"/>, <see cref="BudgetErrorCodes.EntryDateInFuture"/>); and
/// invariant 6 (<see cref="BudgetErrorCodes.PlanPastPeriodChanged"/> with <c>month</c> and the <c>planId</c> of the first pause that alone
/// changes a past month, or of the first line when only all together do).
/// </summary>
/// <param name="GroupId">The group of every entry, a version 7 UUID from the client.</param>
/// <param name="From">The first paused month, the same for every line.</param>
/// <param name="To">The last paused month, or <c>null</c> until changed.</param>
/// <param name="Mode">Shift or skip.</param>
/// <param name="OccurredOn">The day the owner made the pauses.</param>
/// <param name="Lines">The confirmed plans and the IDs of their pauses, in order.</param>
/// <param name="Note">An optional note, copied to every entry.</param>
/// <param name="Tags">Tags, possibly none, copied to every entry.</param>
public sealed record PausePlans(
    Guid GroupId,
    YearMonth From,
    YearMonth? To,
    ContractPauseMode Mode,
    DateOnly OccurredOn,
    IReadOnlyList<PausePlansLine> Lines,
    string? Note,
    IReadOnlyList<string> Tags) : ICommand<Result>, ILedgerCommand;

/// <summary>One plan's pause in <see cref="PausePlans"/>.</summary>
/// <param name="PlanId">The plan.</param>
/// <param name="PauseId">The pause's ID: the ID of its <c>PlanPaused</c> entry, a version 7 UUID from the client.</param>
public sealed record PausePlansLine(Guid PlanId, Guid PauseId);

/// <summary>
/// Shape checks: a group ID; 1 to 50 lines (rules <see cref="PreviewAllocationValidator.TooManyLines"/>); every ID of the command
/// different, the group's included (rule <see cref="RaiseLimit.DistinctIds"/> at <c>lines</c>); each plan once (rule
/// <see cref="DistinctPlans"/> at <c>lines</c>: with shared months a second line of a plan always overlaps the first); each line with a
/// plan and a pause ID; a defined mode; note and tags.
/// </summary>
public sealed class PausePlansValidator : AbstractValidator<PausePlans>
{
    /// <summary>The <c>rule</c> of one plan named on two lines, at <c>lines</c>.</summary>
    public const string DistinctPlans = "DistinctPlans";

    /// <summary>Creates the rules.</summary>
    public PausePlansValidator()
    {
        RuleFor(command => command.GroupId).NotEmpty();
        RuleFor(command => command.Mode).IsInEnum();
        RuleFor(command => command.Lines).NotEmpty()
            .Must(lines => lines is null || lines.Count <= Contracts.V1.Plans.PausePlansRequest.MaxLines).WithErrorCode(PreviewAllocationValidator.TooManyLines)
            .Must((command, lines) => lines is null || lines.Any(line => line is null) || DistinctIds(command)).WithErrorCode(RaiseLimit.DistinctIds)
            .Must(lines => lines is null || lines.Any(line => line is null) || lines.Select(line => line.PlanId).Distinct().Count() == lines.Count)
            .WithErrorCode(DistinctPlans);
        RuleForEach(command => command.Lines).NotNull().ChildRules(line =>
        {
            line.RuleFor(value => value.PlanId).NotEmpty();
            line.RuleFor(value => value.PauseId).NotEmpty();
        });
        RuleFor(command => command.Note).EntryNote();
        RuleFor(command => command.Tags).EntryTags();
        RuleForEach(command => command.Tags).EntryTag();
    }

    // The group's and the pauses' IDs: all different.
    private static bool DistinctIds(PausePlans command)
    {
        List<Guid> ids = [command.GroupId, .. command.Lines.Select(line => line.PauseId)];
        return ids.Distinct().Count() == ids.Count;
    }
}

/// <summary>Builds one <see cref="PlanPaused"/> per line and writes them through <see cref="JournalWriter"/>, whose replay holds them to invariant 6.</summary>
public sealed class PausePlansHandler(JournalWriter writer) : ICommandHandler<PausePlans, Result>
{
    /// <inheritdoc />
    public ValueTask<Result> Handle(PausePlans command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return writer.WriteAsync(
            [.. command.Lines.Select(line => line.PauseId)],
            command.GroupId,
            context =>
            {
                // Built from the request alone, so a repeat is recognised after a plan changed or ended (invariant 13); the plans are
                // checked among the rules.
                var mode = PlanContractMapping.ToDomain(command.Mode);
                var info = new EntryInfo(command.Note, command.Tags, EntrySource.Manual, context.GroupId);
                var entries = new List<Result<JournalEntry>>(command.Lines.Count);
                var parameters = new List<IReadOnlyList<(string Name, object Value)>?>(command.Lines.Count);
                var rules = Result.Ok();
                for (var index = 0; index < command.Lines.Count; index++)
                {
                    var line = command.Lines[index];
                    var planId = PlanId.From(line.PlanId);
                    entries.Add(PlanPaused.Create(
                            context.EntryIds[index], context.Owner, planId, command.From, command.To, mode, command.OccurredOn, context.Today, info, context.Now)
                        .Map(paused => (JournalEntry)paused));
                    parameters.Add([PlanRules.PlanParameter(line.PlanId)]);

                    // The first refused line is the answer; a plan once only (the validator), so no pause of the request meets another.
                    if (rules.IsSuccess)
                    {
                        var pause = new PlanPause(PauseId.From(line.PauseId), command.From, command.To, mode);
                        rules = PlanRules.WithPlan(PlanRules.CheckNewPause(planId, context.State, context.Balances, pause), line.PlanId);
                    }
                }

                return Result.Ok(new JournalDraft(entries, rules, parameters));
            },
            cancellationToken);
    }
}
