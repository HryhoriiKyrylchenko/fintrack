using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Entries;
using MudBlazor;

namespace FinTrack.Web.Allocations;

/// <summary>The text and icon of every reason the Api caps a line (plan 1b step 18); the owner always sees both, never a colour alone.</summary>
public static class AllocationCapLabels
{
    /// <summary>The resource key of the reason for <paramref name="cap"/>.</summary>
    public static string Key(AllocationCap cap) => cap switch
    {
        AllocationCap.PlanDue => "Allocation.Cap.PlanDue",
        AllocationCap.LoanOutstanding => "Allocation.Cap.LoanOutstanding",
        AllocationCap.LimitRoom => "Allocation.Cap.LimitRoom",
        AllocationCap.PaymentUsedUp => "Allocation.Cap.PaymentUsedUp",
        _ => throw new ArgumentOutOfRangeException(nameof(cap), cap, "Unknown allocation cap."),
    };

    /// <summary>The icon of <paramref name="cap"/>.</summary>
    public static string Icon(AllocationCap cap) => cap switch
    {
        AllocationCap.PlanDue => Icons.Material.Outlined.EventAvailable,
        AllocationCap.LoanOutstanding => Icons.Material.Outlined.AccountBalance,
        AllocationCap.LimitRoom => Icons.Material.Outlined.Flag,
        AllocationCap.PaymentUsedUp => Icons.Material.Outlined.MoneyOff,
        _ => throw new ArgumentOutOfRangeException(nameof(cap), cap, "Unknown allocation cap."),
    };
}

/// <summary>One line of a preview: what it asked, what the Api proposes and why it was capped. Every figure is the Api's.</summary>
/// <param name="LineId">The form line's ID.</param>
/// <param name="Target">What the line pays.</param>
/// <param name="Requested">What the line asked.</param>
/// <param name="Proposed">What is proposed.</param>
/// <param name="CappedBy">Why the proposal is below the request, or <c>null</c>.</param>
public sealed record AllocationPreviewRow(Guid LineId, AllocationTarget Target, Money Requested, Money Proposed, AllocationCap? CappedBy)
{
    /// <summary>Whether nothing is proposed: the line is left out of what is sent (the Api needs amounts above zero).</summary>
    public bool IsNotSent => Proposed.Amount == 0m;

    /// <summary>Whether the proposal is below the request.</summary>
    public bool IsCapped => CappedBy is not null;
}

/// <summary>
/// The Api's proposal for an allocation (plan 1b step 18): one row per line in the order asked, and the remainder the owner must place.
/// </summary>
public sealed class AllocationPreview
{
    private AllocationPreview(AllocationPreviewDto dto, IReadOnlyList<AllocationPreviewRow> rows)
    {
        Amount = dto.Amount;
        Remainder = dto.Remainder;
        Rows = rows;
    }

    /// <summary>The payment, as the Api read it.</summary>
    public Money Amount { get; }

    /// <summary>What is left of the payment after the proposed lines; the owner chooses where it goes.</summary>
    public Money Remainder { get; }

    /// <summary>One row per line, in the order asked.</summary>
    public IReadOnlyList<AllocationPreviewRow> Rows { get; }

    /// <summary>Whether something is left to place (only then a choice is asked for).</summary>
    public bool HasRemainder => Remainder.Amount > 0m;

    /// <summary>
    /// The preview of <paramref name="draft"/> from the Api's answer; <c>null</c> when the answer does not match the lines asked (a bug or a
    /// foreign answer: the caller shows the general "unexpected answer" error).
    /// </summary>
    public static AllocationPreview? From(AllocationDraft draft, AllocationPreviewDto dto)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.Lines.Count != draft.Lines.Count)
        {
            return null;
        }

        var rows = new List<AllocationPreviewRow>();
        for (var index = 0; index < draft.Lines.Count; index++)
        {
            var asked = draft.Lines[index];
            var line = dto.Lines[index];
            if (AllocationTarget.KeyOf(line) != asked.Target.Key)
            {
                return null;
            }

            rows.Add(new AllocationPreviewRow(asked.Id, asked.Target, line.Requested, line.Proposed, line.CappedBy));
        }

        return new AllocationPreview(dto, rows);
    }
}

/// <summary>What to do with the remainder of a preview: send it to a target, or (from a bucket) leave it where it is.</summary>
public sealed class AllocationRemainderChoice
{
    /// <summary>The key of "leave it in the source".</summary>
    public const string LeaveKey = "leave";

    private AllocationRemainderChoice(string key, AllocationTarget? target, EntryTarget? source)
    {
        Key = key;
        Target = target;
        Source = source;
    }

    /// <summary>A key for a choice list: the target's key, or <see cref="LeaveKey"/>.</summary>
    public string Key { get; }

    /// <summary>Where the remainder goes; <c>null</c> when it stays in the source.</summary>
    public AllocationTarget? Target { get; }

    /// <summary>The source the remainder stays in; set for "leave it there".</summary>
    public EntryTarget? Source { get; }

    /// <summary>Whether the remainder stays in the source bucket.</summary>
    public bool IsLeave => Target is null;

    /// <summary>The choice to send the remainder to <paramref name="target"/>.</summary>
    public static AllocationRemainderChoice To(AllocationTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new AllocationRemainderChoice(target.Key, target, null);
    }

    /// <summary>The choice to leave the remainder in <paramref name="source"/>.</summary>
    public static AllocationRemainderChoice Leave(EntryTarget source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new AllocationRemainderChoice(LeaveKey, null, source);
    }
}
