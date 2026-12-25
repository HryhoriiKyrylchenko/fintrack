using System.Globalization;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Buckets;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Allocations;

/// <summary>One line of what will be sent: its entry ID, its target and its amount; the last one may be the remainder's.</summary>
/// <param name="Id">The line's entry ID (the form line's, or the form's remainder ID).</param>
/// <param name="Target">What it pays.</param>
/// <param name="Amount">What is sent, in the payment's currency.</param>
/// <param name="IsRemainder">Whether this is the line that carries the remainder.</param>
/// <param name="PartOf">For the share of a line to all loans of a bucket, that line's target; otherwise <c>null</c>.</param>
/// <param name="Preselected">The preselected part of the remainder that <paramref name="Amount"/> includes, or <c>null</c>.</param>
public sealed record FinalLine(
    Guid Id, AllocationTarget Target, Money Amount, bool IsRemainder, AllocationTarget? PartOf = null, Money? Preselected = null);

/// <summary>The confirmed raise of a limit that goes with the remainder's line (plan 1b B12): the new limit and its ID, made once per form.</summary>
/// <param name="Id">The ID of the limit change.</param>
/// <param name="Limit">The limit the bucket is raised to.</param>
public sealed record AllocationRaise(Guid Id, Money Limit);

/// <summary>
/// Exactly what is sent once the owner has confirmed the preview (plan 1b step 18, B16): the lines at their proposed amounts (those proposed
/// at zero are left out), the preselected part of the remainder when the owner took it, and what is left of the remainder as one more
/// line, or, from a bucket, an amount without it when the owner leaves it there. Built from the Api's own figures; nothing is edited,
/// and only the preselected part is ever added to a line.
/// </summary>
public sealed class FinalAllocation
{
    private FinalAllocation(
        AllocationDraft draft, AllocationPreview preview, AllocationRemainderChoice? choice, IReadOnlyList<FinalLine> lines, Money amount, Money leftOver)
    {
        LeftOver = leftOver;
        Draft = draft;
        Preview = preview;
        Choice = choice;
        Lines = lines;
        Amount = amount;
    }

    /// <summary>The allocation as the owner asked it.</summary>
    public AllocationDraft Draft { get; }

    /// <summary>The proposal the owner confirmed.</summary>
    public AllocationPreview Preview { get; }

    /// <summary>What the owner chose for the remainder; <c>null</c> when there is none.</summary>
    public AllocationRemainderChoice? Choice { get; }

    /// <summary>The lines to send, in order; the remainder's line (if any) is last.</summary>
    public IReadOnlyList<FinalLine> Lines { get; }

    /// <summary>The payment to send: the whole amount, or without the remainder when it stays in the source.</summary>
    public Money Amount { get; }

    /// <summary>The line that carries the remainder, or <c>null</c>.</summary>
    public FinalLine? RemainderLine => Lines.Count > 0 && Lines[^1].IsRemainder ? Lines[^1] : null;

    /// <summary>Whether the remainder stays in the source bucket.</summary>
    public bool StaysInSource => LeftOver.Amount > 0m && Choice is { IsLeave: true };

    /// <summary>What was left of the remainder after the preselected part, the owner's to place.</summary>
    public Money LeftOver { get; }

    /// <summary>The code of the Web check of the number of lines to send.</summary>
    public const string LinesTooManyCode = "input.lines_too_many";

    /// <summary>
    /// <c>input.lines_too_many</c> with the count and the limit when more than <see cref="PreviewAllocation.MaxLines"/> lines would be sent
    /// (a line to all loans of a bucket sends one per share); <c>null</c> when it fits. Checked before the final check.
    /// </summary>
    public ErrorInfo? TooManyLines => TooManyLinesFor(Lines.Count);

    /// <summary>
    /// <see cref="TooManyLines"/> for what the preview <paramref name="preview"/> would send with the remainder choice <paramref name="choice"/>
    /// as it is now (no choice yet: the lines without the remainder's), so a change of choice changes the answer.
    /// </summary>
    public static ErrorInfo? TooManyLinesOf(AllocationPreview preview, AllocationRemainderChoice? choice, bool usePreselected = false)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var count = LinesOf(preview, usePreselected).Count + (preview.LeftAfter(usePreselected).Amount > 0m && choice?.Target is not null ? 1 : 0);
        return TooManyLinesFor(count);
    }

    internal static ErrorInfo? TooManyLinesFor(int count) => count > PreviewAllocation.MaxLines
        ? new ErrorInfo(
            LinesTooManyCode,
            new Dictionary<string, string>
            {
                ["count"] = count.ToString(CultureInfo.InvariantCulture),
                ["max"] = PreviewAllocation.MaxLines.ToString(CultureInfo.InvariantCulture),
            })
        : null;

    /// <summary>Whether nothing would be sent (every line proposed at zero and the remainder left where it is).</summary>
    public bool IsEmpty => Lines.Count == 0;

    /// <summary>
    /// What will be sent, or <c>null</c> while a tie is open, or when something is left to place and no choice was made for it
    /// (<c>input.remainder_required</c>).
    /// </summary>
    /// <param name="draft">The allocation as asked.</param>
    /// <param name="preview">The Api's proposal.</param>
    /// <param name="choice">What to do with what is left of the remainder.</param>
    /// <param name="remainderId">The ID for the remainder's line, made once per form.</param>
    /// <param name="usePreselected">Whether the preview's preselected part is taken.</param>
    public static FinalAllocation? Build(
        AllocationDraft draft, AllocationPreview preview, AllocationRemainderChoice? choice, Guid remainderId, bool usePreselected = false)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(preview);

        var leftOver = preview.LeftAfter(usePreselected);
        var needsChoice = leftOver.Amount > 0m;
        if (preview.Ask is not null || (needsChoice && choice is null))
        {
            return null;
        }

        var lines = LinesOf(preview, usePreselected);

        var amount = preview.Amount;
        if (needsChoice)
        {
            if (choice!.Target is { } target)
            {
                // The list never offers a target that is already sent; a choice made before the tick is no choice.
                if (lines.Any(line => line.Target.Key == target.Key))
                {
                    return null;
                }

                lines.Add(new FinalLine(remainderId, target, leftOver, true));
            }
            else
            {
                amount = preview.Amount - leftOver;
            }
        }

        return new FinalAllocation(draft, preview, needsChoice ? choice : null, lines, amount, leftOver);
    }

    // The lines without the remainder's. The preselected part is added to the line of its target, never as a second one; a target
    // without a sent line gets one at the end, with the ID of its row or share when it has one proposed at zero.
    private static List<FinalLine> LinesOf(AllocationPreview preview, bool usePreselected)
    {
        var lines = preview.Rows.SelectMany(SentLines).ToList();
        if (!usePreselected || preview.Preselected is not { } ticked)
        {
            return lines;
        }

        var key = ticked.Target.Key;
        var index = lines.FindIndex(line => line.Target.Key == key);
        if (index >= 0)
        {
            lines[index] = lines[index] with { Amount = lines[index].Amount + ticked.Amount, Preselected = ticked.Amount };
            return lines;
        }

        if (preview.Rows.FirstOrDefault(row => row.Target.Key == key) is { } zero)
        {
            lines.Add(new FinalLine(zero.LineId, ticked.Target, ticked.Amount, false, null, ticked.Amount));
            return lines;
        }

        var lender = preview.Rows.FirstOrDefault(row => row.Shares?.Any(share => share.Loan.Loan.Id == ticked.Target.LoanId) == true);
        lines.Add(lender is null
            ? new FinalLine(preview.Draft.PlannedIds.For(key), ticked.Target, ticked.Amount, false, null, ticked.Amount)
            : new FinalLine(lender.ShareIds!.For(ticked.Target.LoanId!.Value), ticked.Target, ticked.Amount, false, lender.Target, ticked.Amount));
        return lines;
    }

    // A line to all loans of a bucket becomes one ordinary loan line per share above zero, in the Api's order; zero shares are left out.
    internal static IEnumerable<FinalLine> SentLines(AllocationPreviewRow row)
    {
        if (row.Shares is { } shares)
        {
            return shares
                .Where(share => !share.IsNotSent)
                .Select(share => new FinalLine(row.ShareIds!.For(share.Loan.Loan.Id), AllocationTarget.ForLoan(share.Loan), share.Proposed, false, row.Target));
        }

        return row.IsNotSent ? [] : [new FinalLine(row.LineId, row.Target, row.Proposed, false)];
    }

    /// <summary>The preview request of exactly what will be sent: the final check asks the Api whether it would be taken as it is.</summary>
    public PreviewAllocation ToPreviewRequest() =>
        AllocationRequests.Preview(Amount, Draft.Source, [.. Lines.Select(line => (line.Target, line.Amount))]);

    /// <summary>The command that writes it; <paramref name="raise"/> goes on the remainder's line (the owner agreed to raise its bucket's limit).</summary>
    public AllocatePaymentRequest ToCommand(AllocationRaise? raise)
    {
        var remainderId = RemainderLine?.Id;
        return new AllocatePaymentRequest(
            Draft.GroupId,
            Amount,
            Draft.OccurredOn,
            [
                .. Lines.Select(line => new AllocatePaymentLineRequest(
                    line.Id,
                    line.Amount,
                    line.Target.PlanId,
                    line.Target.LoanId,
                    line.Target.BucketId,
                    line.Target.UnallocatedCurrency,
                    raise is not null && line.Id == remainderId ? new RaiseLimitRequest(raise.Id, raise.Limit) : null)),
            ],
            AllocationRequests.FromBucketId(Draft.Source),
            AllocationRequests.FromUnallocated(Draft.Source),
            Draft.Note,
            Draft.Tags);
    }
}

/// <summary>What the final check found.</summary>
public enum FinalCheckOutcome
{
    /// <summary>Every line comes through as it is: confirm.</summary>
    Confirm,

    /// <summary>A plan line with left-over money is above what the plan asks now: it is a prepayment, which the command allows at its full amount.</summary>
    Prepayment,

    /// <summary>The remainder's line would go over its bucket's limit: the raise may be offered.</summary>
    RaiseLimit,

    /// <summary>The remainder was sent to a loan that does not owe that much: it cannot be confirmed as it is.</summary>
    LoanCannotTakeRemainder,

    /// <summary>The figures changed since the preview: it must be asked again.</summary>
    Stale,
}

/// <summary>The decision on the Api's answer to the final check.</summary>
/// <param name="Outcome">What to do.</param>
/// <param name="Prepayments">
/// By line ID, what the plan of each prepaying line asks now (the Api's proposal for it); <c>null</c> when none prepays. The remainder's
/// line and the line with the preselected part can both be one.
/// </param>
public sealed record FinalCheck(FinalCheckOutcome Outcome, IReadOnlyDictionary<Guid, Money>? Prepayments = null)
{
    /// <summary>What the plan of the line <paramref name="lineId"/> asks now when that line is a prepayment, otherwise <c>null</c>.</summary>
    public Money? DueNowOf(Guid lineId) => Prepayments is not null && Prepayments.TryGetValue(lineId, out var due) ? due : null;

    /// <summary>
    /// Decides on <paramref name="answer"/>, the Api's preview of exactly what <paramref name="final"/> sends. Expected: every line proposed as
    /// asked and nothing left over. The allowed exceptions are the remainder's line (capped by what a plan asks now it is a prepayment,
    /// capped by the limit's room the raise is offered, capped by what a loan owes it cannot be confirmed) and the line with the
    /// preselected part (capped by what a plan asks now, a prepayment). What the caps cut is exactly what the answer leaves over.
    /// Anything else (another line capped, something else left over, a different shape) means the figures changed since the preview.
    /// </summary>
    public static FinalCheck Decide(FinalAllocation final, AllocationPreviewDto answer)
    {
        ArgumentNullException.ThrowIfNull(final);
        ArgumentNullException.ThrowIfNull(answer);

        var stale = new FinalCheck(FinalCheckOutcome.Stale);
        if (answer.Lines.Count != final.Lines.Count)
        {
            return stale;
        }

        var prepayments = new Dictionary<Guid, Money>();
        var cut = Money.Zero(final.Amount.Currency);
        for (var index = 0; index < final.Lines.Count; index++)
        {
            var sent = final.Lines[index];
            var line = answer.Lines[index];
            if (AllocationTarget.KeyOf(line) != sent.Target.Key || line.Requested != sent.Amount)
            {
                return stale;
            }

            cut += line.Requested - line.Proposed;
            if (line.CappedBy is null && line.Proposed == line.Requested)
            {
                continue;
            }

            if (line.CappedBy == AllocationCap.PlanDue && (sent.IsRemainder || sent.Preselected is not null))
            {
                prepayments[sent.Id] = line.Proposed;
            }
            else if (!sent.IsRemainder || line.CappedBy is not (AllocationCap.LimitRoom or AllocationCap.LoanOutstanding))
            {
                return stale;
            }
        }

        if (answer.Remainder != cut)
        {
            return stale;
        }

        var due = prepayments.Count == 0 ? null : prepayments;
        return (final.RemainderLine is null ? null : answer.Lines[^1].CappedBy) switch
        {
            AllocationCap.LimitRoom => new FinalCheck(FinalCheckOutcome.RaiseLimit, due),
            AllocationCap.LoanOutstanding => new FinalCheck(FinalCheckOutcome.LoanCannotTakeRemainder, due),
            _ => new FinalCheck(due is null ? FinalCheckOutcome.Confirm : FinalCheckOutcome.Prepayment, due),
        };
    }
}

/// <summary>
/// "Raise the limit to X?" for an allocation (plan 1b step 18, B12): the remainder's line may take its bucket over the limit; X is the
/// bucket's <c>NetContributed</c> plus everything the final lines send to that bucket (the Api's figure and amounts the owner confirmed).
/// </summary>
/// <param name="Limit">The limit in force today.</param>
/// <param name="RaiseTo">The limit to raise to.</param>
public sealed record AllocationRaiseOffer(Money Limit, Money RaiseTo)
{
    /// <summary>
    /// The offer for the bucket the remainder's line pays (a bucket line's bucket, or a plan line's plan's bucket), or <c>null</c> for none: no
    /// remainder line, no bucket behind it, no summary of that bucket, no limit in force, or a sum that is not above the limit.
    /// </summary>
    public static AllocationRaiseOffer? For(FinalAllocation final, BucketSummaryDto? bucket)
    {
        ArgumentNullException.ThrowIfNull(final);

        if (final.RemainderLine?.Target.ReceivingBucketId is not { } bucketId
            || bucket is not { Limit: { } limit }
            || bucket.Id != bucketId
            || limit.Currency != bucket.NetContributed.Currency
            || limit.Currency != final.Amount.Currency)
        {
            return null;
        }

        var raiseTo = final.Lines
            .Where(line => line.Target.ReceivingBucketId == bucketId)
            .Aggregate(bucket.NetContributed, (sum, line) => sum + line.Amount);
        return raiseTo > limit ? new AllocationRaiseOffer(limit, raiseTo) : null;
    }
}

/// <summary>What the page does with a refusal of the Api (plan 1b step 18).</summary>
public static class AllocationRefusal
{
    private const string LimitExceeded = "bucket.limit_exceeded";

    /// <summary>Whether the refusal means a plan or loan is gone or closed: plans and loans are read again and targets no longer offered are cleared.</summary>
    public static bool ReadsPlansAndLoansAgain(string code) => code is "plan.not_found" or "loan.not_found" or "loan.closed";

    /// <summary>Whether it is worth reading the overview to look for an offer: <c>bucket.limit_exceeded</c> and no raise sent with this attempt.</summary>
    public static bool MayOfferRaise(string code, bool raiseWasSent) => code == LimitExceeded && !raiseWasSent;

    /// <summary>
    /// Whether a refusal with <paramref name="code"/> opens "Raise the limit to X?": only <c>bucket.limit_exceeded</c>, only when a raise was not
    /// already sent with this attempt, and only when there is an offer for the remainder's bucket (otherwise the limit that was exceeded is not
    /// the one the owner can raise here, and the figures changed).
    /// </summary>
    public static bool OffersRaise(string code, bool raiseWasSent, bool offerAvailable) =>
        MayOfferRaise(code, raiseWasSent) && offerAvailable;
}

/// <summary>How a row of the summary reads.</summary>
public enum SummaryRowKind
{
    /// <summary>A line sent as the preview proposed it.</summary>
    Line,

    /// <summary>The line that carries the remainder.</summary>
    Remainder,

    /// <summary>A line the Api proposed at zero: left out.</summary>
    NotSent,
}

/// <summary>One row of the summary before the allocation is written.</summary>
/// <param name="Target">What it pays.</param>
/// <param name="Amount">What is sent (for a line "not sent": what it asked).</param>
/// <param name="Kind">How the row reads.</param>
/// <param name="DueNow">For a prepayment, what the plan asks now.</param>
/// <param name="RaiseTo">For a line with a raise, the limit it raises to.</param>
/// <param name="PartOf">For the share of a line to all loans of a bucket, that line's target.</param>
/// <param name="LeftOver">The preselected part of the remainder that <paramref name="Amount"/> includes, or <c>null</c>.</param>
public sealed record AllocationSummaryRow(
    AllocationTarget Target, Money Amount, SummaryRowKind Kind, Money? DueNow, Money? RaiseTo, AllocationTarget? PartOf = null, Money? LeftOver = null)
{
    /// <summary>The notes under the row: "Not sent", the lender, the left-over part, the prepayment and the raise.</summary>
    public IReadOnlyList<string> Notes(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        var notes = new List<string>();
        if (Kind == SummaryRowKind.NotSent)
        {
            notes.Add(localizer["Allocation.NotSent"]);
        }

        if (PartOf is { Lender: { } lender })
        {
            notes.Add(localizer["Allocation.Share.PartOf", BucketNames.Display(lender, localizer)]);
        }

        if (LeftOver is { } leftOver)
        {
            notes.Add(localizer["Allocation.Summary.IncludesLeftOver", MoneyFormatter.Format(leftOver, culture)]);
        }

        if (DueNow is { } due)
        {
            notes.Add(localizer["Allocation.Summary.Prepayment", MoneyFormatter.Format(due, culture)]);
        }

        if (RaiseTo is { } raise)
        {
            notes.Add(localizer["Allocation.Summary.Raise", MoneyFormatter.Format(raise, culture)]);
        }

        return notes;
    }
}

/// <summary>What the owner reads before confirming (DESIGN 1.6): every line with its amount, the remainder, the lines not sent, the amount taken.</summary>
public sealed class AllocationSummary
{
    private AllocationSummary(IReadOnlyList<AllocationSummaryRow> rows, Money amountTaken, Money? staysInSource, EntryTarget? source)
    {
        Rows = rows;
        AmountTaken = amountTaken;
        StaysInSource = staysInSource;
        Source = source;
    }

    /// <summary>The lines sent in order (the remainder last), then the lines not sent.</summary>
    public IReadOnlyList<AllocationSummaryRow> Rows { get; }

    /// <summary>What leaves the source: the payment less what stays.</summary>
    public Money AmountTaken { get; }

    /// <summary>What stays in the source bucket (the remainder left there), or <c>null</c>.</summary>
    public Money? StaysInSource { get; }

    /// <summary>The source bucket, or <c>null</c> for new money from outside.</summary>
    public EntryTarget? Source { get; }

    /// <summary>The summary of <paramref name="final"/> after the final check <paramref name="check"/>, with the raise the owner agreed to, if any.</summary>
    public static AllocationSummary From(FinalAllocation final, FinalCheck check, AllocationRaise? raise)
    {
        ArgumentNullException.ThrowIfNull(final);
        ArgumentNullException.ThrowIfNull(check);

        var rows = final.Lines
            .Select(line => new AllocationSummaryRow(
                line.Target,
                line.Amount,
                line.IsRemainder ? SummaryRowKind.Remainder : SummaryRowKind.Line,
                check.DueNowOf(line.Id),
                line.IsRemainder ? raise?.Limit : null,
                line.PartOf,
                line.Preselected))
            // A target proposed at zero that got the left-over part is sent after all.
            .Concat(final.Preview.Rows.SelectMany(NotSentRows).Where(row => final.Lines.All(line => line.Target.Key != row.Target.Key)))
            .ToList();

        return new AllocationSummary(rows, final.Amount, final.StaysInSource ? final.LeftOver : null, final.Draft.Source);
    }

    // A line proposed at zero is shown as not sent; for a line to all loans of a bucket each share of zero is, as a loan line.
    private static IEnumerable<AllocationSummaryRow> NotSentRows(AllocationPreviewRow row)
    {
        if (row.Shares is { Count: > 0 } shares)
        {
            return shares
                .Where(share => share.IsNotSent)
                .Select(share => new AllocationSummaryRow(AllocationTarget.ForLoan(share.Loan), share.Proposed, SummaryRowKind.NotSent, null, null, row.Target));
        }

        return row.IsNotSent ? [new AllocationSummaryRow(row.Target, row.Requested, SummaryRowKind.NotSent, null, null)] : [];
    }
}
