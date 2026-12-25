using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Resources;

namespace FinTrack.Web.Allocations;

/// <summary>One tied target of an <see cref="AllocationAsk"/>: the Api's figure of what it still wants.</summary>
/// <param name="Target">A plan or a loan.</param>
/// <param name="Wanted">What it wants at the tied stage.</param>
public sealed record AllocationAskTarget(AllocationTarget Target, Money Wanted);

/// <summary>
/// A tie in a proposal by priority (plan 2 C15): targets of one priority that want more than what is left. The owner orders them.
/// </summary>
/// <param name="Priority">The priority they share.</param>
/// <param name="Stage">The stage they tie at.</param>
/// <param name="Targets">The tied targets, in the Api's order.</param>
public sealed record AllocationAsk(int Priority, AllocationStage Stage, IReadOnlyList<AllocationAskTarget> Targets)
{
    /// <summary>
    /// Reads the Api's <c>ask</c>: two targets or more, each a plan (or, at the loan stage, a loan) named once, above zero in the
    /// payment's currency, none of them a line of the owner's, and something left to share.
    /// </summary>
    internal static PreviewReadOutcome Read(
        AllocationDraft draft,
        AllocationAskDto dto,
        Money remainder,
        IReadOnlyDictionary<string, AllocationTarget> loaded,
        IReadOnlySet<string> fixedKeys,
        out AllocationAsk? ask)
    {
        ask = null;
        if (dto.Targets.Count < 2 || remainder.Amount <= 0m)
        {
            return PreviewReadOutcome.Unexpected;
        }

        var targets = new List<AllocationAskTarget>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var changed = false;
        foreach (var wanted in dto.Targets)
        {
            var isLoan = dto.Stage == AllocationStage.Loan;
            if ((wanted.PlanId is null) == (wanted.LoanId is null)
                || isLoan != (wanted.LoanId is not null)
                || wanted.Amount.Currency != draft.Amount.Currency
                || wanted.Amount.Amount <= 0m)
            {
                return PreviewReadOutcome.Unexpected;
            }

            var key = AllocationTarget.KeyOf(wanted.PlanId, wanted.LoanId, null, null);
            if (!seen.Add(key) || fixedKeys.Contains(key))
            {
                return PreviewReadOutcome.Unexpected;
            }

            if (!loaded.TryGetValue(key, out var target))
            {
                changed = true;
                continue;
            }

            if (target.ConflictKeys.Overlaps(fixedKeys))
            {
                return PreviewReadOutcome.Unexpected;
            }

            targets.Add(new AllocationAskTarget(target, wanted.Amount));
        }

        if (changed)
        {
            return PreviewReadOutcome.FiguresChanged;
        }

        ask = new AllocationAsk(dto.Priority, dto.Stage, targets);
        return PreviewReadOutcome.Read;
    }
}

/// <summary>The ask step: the tied targets of a preview in the order the owner puts them, starting with the Api's.</summary>
public sealed class AllocationAskOrder
{
    private readonly AllocationPreview preview;
    private readonly List<AllocationAskTarget> targets;

    private AllocationAskOrder(AllocationPreview preview, AllocationAsk ask)
    {
        this.preview = preview;
        Priority = ask.Priority;
        Stage = ask.Stage;
        targets = [.. ask.Targets];
    }

    /// <summary>The order step for <paramref name="preview"/>, or <c>null</c> when it asks nothing.</summary>
    public static AllocationAskOrder? For(AllocationPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return preview.Ask is { } ask ? new AllocationAskOrder(preview, ask) : null;
    }

    /// <summary>The priority the targets share.</summary>
    public int Priority { get; }

    /// <summary>The stage they tie at.</summary>
    public AllocationStage Stage { get; }

    /// <summary>What they share, the preview's remainder.</summary>
    public Money Remainder => preview.Remainder;

    /// <summary>The targets in the owner's order.</summary>
    public IReadOnlyList<AllocationAskTarget> Targets => targets;

    /// <summary>Whether the target at <paramref name="index"/> can go up.</summary>
    public bool CanMoveUp(int index) => index > 0 && index < targets.Count;

    /// <summary>Whether the target at <paramref name="index"/> can go down.</summary>
    public bool CanMoveDown(int index) => index >= 0 && index < targets.Count - 1;

    /// <summary>Moves the target at <paramref name="index"/> one place up; nothing for the first.</summary>
    public void MoveUp(int index)
    {
        if (CanMoveUp(index))
        {
            (targets[index - 1], targets[index]) = (targets[index], targets[index - 1]);
        }
    }

    /// <summary>Moves the target at <paramref name="index"/> one place down; nothing for the last.</summary>
    public void MoveDown(int index)
    {
        if (CanMoveDown(index))
        {
            (targets[index], targets[index + 1]) = (targets[index + 1], targets[index]);
        }
    }

    /// <summary>
    /// The owner's order applied by the contract's rule: every row stays as proposed, and only the remainder is shared, each target
    /// taking the least of what it wants and what is left, added to its row when it has one, otherwise as a new planned line. A target
    /// that gets nothing has no line.
    /// </summary>
    public AllocationAnswer Answer()
    {
        var rows = preview.Rows.ToList();
        var left = preview.Remainder;
        foreach (var (target, wanted) in targets)
        {
            var share = wanted < left ? wanted : left;
            if (share.Amount <= 0m)
            {
                continue;
            }

            left -= share;
            var index = rows.FindIndex(row => row.Target.Key == target.Key);
            if (index < 0)
            {
                rows.Add(new AllocationPreviewRow(preview.Draft.PlannedIds.For(target.Key), target, share, share, null, IsPlanned: true));
            }
            else
            {
                var proposed = rows[index].Proposed + share;
                rows[index] = rows[index] with { Requested = proposed, Proposed = proposed };
            }
        }

        return new AllocationAnswer(preview.Answered(rows, left));
    }
}

/// <summary>
/// An answered tie, to be confirmed by previewing exactly the lines that would be written: it must come back unchanged.
/// </summary>
public sealed class AllocationAnswer
{
    private readonly IReadOnlyList<FinalLine> lines;

    internal AllocationAnswer(AllocationPreview preview)
    {
        Preview = preview;
        lines = [.. preview.Rows.SelectMany(FinalAllocation.SentLines)];
    }

    /// <summary>The proposal to show once <see cref="IsConfirmedBy"/> accepted the Api's answer.</summary>
    public AllocationPreview Preview { get; }

    /// <summary><c>input.lines_too_many</c> when the lines are more than a payment may have (the Api would refuse them), otherwise <c>null</c>.</summary>
    public ErrorInfo? TooManyLines => FinalAllocation.TooManyLinesFor(lines.Count);

    /// <summary>The preview request of the lines that would be written, in <c>Automatic</c>.</summary>
    public PreviewAllocation ToPreviewRequest() =>
        AllocationRequests.Preview(Preview.Amount, Preview.Draft.Source, [.. lines.Select(line => (line.Target, line.Amount))], AllocationMode.Automatic);

    /// <summary>
    /// Whether the Api gives the lines back as sent: each unchanged and uncapped, no extra line, no tie and the same remainder.
    /// Otherwise the figures changed, and the payment is previewed again.
    /// </summary>
    public bool IsConfirmedBy(AllocationPreviewDto answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return answer.Ask is null
            && answer.Remainder == Preview.Remainder
            && answer.Lines.Count == lines.Count
            && answer.Lines.Zip(lines).All(pair =>
                AllocationTarget.KeyOf(pair.First) == pair.Second.Target.Key
                && pair.First.Requested == pair.Second.Amount
                && pair.First.Proposed == pair.Second.Amount
                && pair.First.CappedBy is null);
    }
}
