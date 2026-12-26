using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Journal;

namespace FinTrack.Budget.Application.Tests.Journal;

/// <summary>
/// The journal reads of <see cref="IBudgetStore"/> in memory, over the whole journal: the filters and the paging of the <c>GetJournal</c>
/// handler of phase 1b, kept as it was, with the types rule of plan 2 step 30 added. The in-memory stores of the tests answer with it, and
/// the property test of <c>Budget.Infrastructure.IntegrationTests</c> (which links this file) compares the MongoDB queries with it.
/// </summary>
internal static class InMemoryJournal
{
    public static IReadOnlyList<JournalEntry> Page(IReadOnlyCollection<JournalEntry> journal, JournalFilter filter, ReplayPosition? after, int limit)
    {
        var byId = journal.ToDictionary(entry => entry.Id);
        return
        [
            .. journal
                .Where(entry => filter.From is null || entry.OccurredOn >= filter.From)
                .Where(entry => filter.To is null || entry.OccurredOn <= filter.To)
                .Where(entry => filter.BucketId is null || Touches(entry, BucketId.From(filter.BucketId.Value), byId))
                .Where(entry => filter.LoanId is null || BelongsTo(entry, filter.LoanId.Value, byId))
                .Where(entry => filter.PlanId is null || BelongsToPlan(entry, PlanId.From(filter.PlanId.Value), byId))
                .Where(entry => filter.Types is null || IsOfType(entry, filter.Types, byId))
                .Where(entry => after is null || ReplayPosition.Of(entry) < after.Value)
                .OrderDescending<JournalEntry>(ReplayOrder.Instance)
                .Take(limit),
        ];
    }

    public static IReadOnlyList<JournalEntry> Entries(IEnumerable<JournalEntry> journal, IReadOnlyCollection<Guid> ids) =>
        [.. journal.Where(entry => ids.Contains(entry.Id))];

    public static IReadOnlyList<Reversal> ReversalsOf(IEnumerable<JournalEntry> journal, IReadOnlyCollection<Guid> entryIds) =>
        [.. journal.OfType<Reversal>().Where(reversal => entryIds.Contains(reversal.ReversedEntryId.Value))];

    // Whether an entry is of one of the types, or cancels one that is; naming Reversal takes every reversal (plan 2 step 30).
    private static bool IsOfType(JournalEntry entry, IReadOnlySet<Type> types, IReadOnlyDictionary<Guid, JournalEntry> byId) =>
        types.Contains(entry.GetType())
        || (entry is Reversal reversal && byId.TryGetValue(reversal.ReversedEntryId.Value, out var reversed) && types.Contains(reversed.GetType()));

    // Whether an entry is part of the loan's history: its borrow, its repayments, its repayment-plan versions, and reversals of any of them.
    private static bool BelongsTo(JournalEntry entry, Guid loanId, IReadOnlyDictionary<Guid, JournalEntry> byId) => entry switch
    {
        Borrow borrow => borrow.Id == loanId,
        Repayment repayment => repayment.LoanId.Value == loanId,
        RepaymentPlanChanged changed => changed.LoanId.Value == loanId,
        Reversal reversal => byId.TryGetValue(reversal.ReversedEntryId.Value, out var reversed) && BelongsTo(reversed, loanId, byId),
        _ => false,
    };

    // Whether an entry is part of the plan's history: its creation, its amount and end changes, its pauses and their changes, its
    // waivers, the deposits and transfers linked to it, and reversals of any of them.
    private static bool BelongsToPlan(JournalEntry entry, PlanId planId, IReadOnlyDictionary<Guid, JournalEntry> byId) => entry switch
    {
        PlanCreated created => created.PlanId == planId,
        PlanAmountChanged changed => changed.PlanId == planId,
        PlanEndChanged ended => ended.PlanId == planId,
        PlanPaused paused => paused.PlanId == planId,
        PlanPauseChanged changed => PlanOf(changed.PauseId, byId) == planId,
        ShortfallWaived waived => waived.PlanId == planId,
        Deposit deposit => deposit.PlanId == planId,
        Transfer transfer => transfer.PlanId == planId,
        Reversal reversal => byId.TryGetValue(reversal.ReversedEntryId.Value, out var reversed) && BelongsToPlan(reversed, planId, byId),
        _ => false,
    };

    // Whether an entry moves money of the bucket, or defines one of its plans or its limit, or the repayment plan of a loan it lent; a
    // reversal touches what the entry it cancels touches.
    private static bool Touches(JournalEntry entry, BucketId bucketId, IReadOnlyDictionary<Guid, JournalEntry> byId) => entry switch
    {
        SingleBucketEntry single => single.BucketId == bucketId,
        Transfer transfer => transfer.FromBucketId == bucketId || transfer.ToBucketId == bucketId,
        Borrow borrow => borrow.LenderBucketId == bucketId || borrow.ToBucketId == bucketId,
        Repayment repayment => repayment.FromBucketId == bucketId || LenderOf(repayment, byId) == bucketId,
        PlanCreated created => created.BucketId == bucketId,
        PlanAmountChanged changed => BucketOf(changed.PlanId, byId) == bucketId,
        PlanEndChanged ended => BucketOf(ended.PlanId, byId) == bucketId,
        PlanPaused paused => BucketOf(paused.PlanId, byId) == bucketId,
        PlanPauseChanged changed => BucketOf(PlanOf(changed.PauseId, byId), byId) == bucketId,
        ShortfallWaived waived => BucketOf(waived.PlanId, byId) == bucketId,
        LimitChanged changed => changed.BucketId == bucketId,
        RepaymentPlanChanged changed => LenderOf(changed.LoanId, byId) == bucketId,
        Reversal reversal => byId.TryGetValue(reversal.ReversedEntryId.Value, out var reversed) && Touches(reversed, bucketId, byId),
        _ => throw new ArgumentOutOfRangeException(nameof(entry), entry?.GetType().Name, "Unknown journal entry type."),
    };

    private static BucketId LenderOf(Repayment repayment, IReadOnlyDictionary<Guid, JournalEntry> byId) => LenderOf(repayment.LoanId, byId);

    private static BucketId LenderOf(LoanId loanId, IReadOnlyDictionary<Guid, JournalEntry> byId) => ((Borrow)byId[loanId.Value]).LenderBucketId;

    private static BucketId BucketOf(PlanId planId, IReadOnlyDictionary<Guid, JournalEntry> byId) => ((PlanCreated)byId[planId.Value]).BucketId;

    private static PlanId PlanOf(PauseId pauseId, IReadOnlyDictionary<Guid, JournalEntry> byId) => ((PlanPaused)byId[pauseId.Value]).PlanId;
}
